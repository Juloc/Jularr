using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.AnnasArchive;
using Jularr.Integrations.Data.Common;
using Jularr.Integrations.Data.Gutenberg;
using Jularr.Integrations.Data.Narou;
using Jularr.Integrations.Data.Opds;
using Jularr.Integrations.Logic.AnnasArchive;
using Jularr.Integrations.Logic.Browser;
using Jularr.Integrations.Logic.Gutenberg;
using Jularr.Integrations.Logic.Narou;
using Jularr.Integrations.Logic.Opds;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Backend.Service.Admin.Wanted.V1
{
    // Sources that search and serve files themselves: Gutenberg, OPDS catalogs, Anna's Archive and Narō's web novels.
    internal sealed class DirectSources
    {
        // The ways one work is looked for; more would only load the source for nothing.
        private const int MaximumTitles = 3;
        private const int MaximumIsbns = 2;

        private readonly GutenbergClient _gutenberg;
        private readonly OpdsClient _opds;
        private readonly AnnasArchiveClient _annas;
        private readonly NarouClient _narou;
        private readonly RoutedClients _routes;
        private readonly SourceBrowser _vpnBrowser;
        private readonly DirectRouteWatch? _watch;
        private readonly IDataProtector _protector;

        public DirectSources(GutenbergClient gutenberg, OpdsClient opds, AnnasArchiveClient annas, NarouClient narou, RoutedClients routes, IDataProtectionProvider protection,
            [FromKeyedServices(BrowserRoutes.VpnBrowserKey)] SourceBrowser vpnBrowser, DirectRouteWatch? watch = null)
        {
            _watch = watch;
            _vpnBrowser = vpnBrowser;
            _routes = routes;
            _gutenberg = gutenberg;
            _opds = opds;
            _annas = annas;
            _narou = narou;
            _protector = protection.CreateProtector(AcquisitionConnectionInput.ProtectorPurpose);
        }

        // The download waits for a person to pass the source's own check and paste the file link.
        public const string ManualLinkKey = "source_manual_link";

        // The source sent a web page in place of the file; the release is not taken again.
        public const string NotAFileKey = DownloadLogic.NotAFileReasonKey;

        public static bool IsDirect(AcquisitionConnectionType type) => type is AcquisitionConnectionType.Gutenberg or AcquisitionConnectionType.Opds or AcquisitionConnectionType.AnnasArchive
            or AcquisitionConnectionType.Narou;

        // Offer ids are "<source>:<key>:<format>"; the format names the stored file.
        public static bool IsDirectOffer(string? guid) => guid is not null && (guid.StartsWith("gutenberg:", StringComparison.Ordinal) || guid.StartsWith("opds:", StringComparison.Ordinal)
            || guid.StartsWith("annas:", StringComparison.Ordinal) || guid.StartsWith("narou:", StringComparison.Ordinal));

        public static string Format(string externalId) => externalId.Split(':').Last() is { Length: > 0 and <= 5 } format && format.All(char.IsAsciiLetterOrDigit) ? format : "epub";

        public async Task<IReadOnlyList<ReleaseOffer>?> SearchAsync(RouteScope scope, AcquisitionConnectionData source, WantedTargetData target, CancellationToken ct,
            Func<IReadOnlyList<ReleaseOffer>, bool>? enough = null, AnnasArchiveSearchContext? annaSearch = null)
        {
            // Named like book releases so the shared judge decides; an edition in the requested language is asked for by its title, Anna's Archive by its ISBN.
            var query = string.Join(' ', new[] { target.EditionTitles.FirstOrDefault() ?? target.CanonicalTitle, BookReleaseJudge.Authors(target.Author).FirstOrDefault() }
                .Where(part => !string.IsNullOrWhiteSpace(part)));
            try
            {
                // A source that chose VPN is asked through its tunnel only; the clients below are the routed ones, and without a tunnel nothing is sent.
                using var clients = await OpenAsync(scope, source, ct);
                switch (source.AcquisitionConnectionTypeId)
                {
                    case AcquisitionConnectionType.Gutenberg:
                        return [.. (await clients.Gutenberg.SearchAsync(Catalog(source), query, ct)).Select(book => Offer(source, "gutenberg:" + Text(book.Id) + ":epub", book.Authors, book.Title,
                            string.Join(", ", book.Languages), "epub", GutenbergClient.EpubUri(book.Id), null))];
                    case AcquisitionConnectionType.Opds:
                        return [.. (await clients.Opds.SearchAsync(Opds(source), query, ct)).SelectMany(book => book.Links.Select(link =>
                            Offer(source, "opds:" + Hash(book.Id) + ":" + link.Format, book.Authors, book.Title, book.Language, link.Format, link.Uri, null)))];
                    case AcquisitionConnectionType.Narou:
                    {
                        // Only the Work that is the web novel takes it; a published edition never gets Narō's text through its title.
                        if (target.MediaSubtypeId != MediaSubtype.LightNovel || WebNovelCode(target) is not { } ncode || await clients.Narou.ReadAsync(ncode, ct) is not { } novel)
                        {
                            return [];
                        }

                        string[] writer = novel.Writer.Length > 0 ? [novel.Writer] : [];
                        return [Offer(source, "narou:" + novel.Ncode + ":epub", writer, target.CanonicalTitle, "ja", "epub", NarouClient.NovelUri(novel.Ncode), null, stage: "id")];
                    }
                    case AcquisitionConnectionType.AnnasArchive:
                    {
                        var site = Catalog(source);
                        var ownsSearch = annaSearch is null;
                        annaSearch ??= new AnnasArchiveSearchContext();
                        using var searchLifetime = ownsSearch ? annaSearch : null;
                        // Every way to find the work is asked in turn; the choice says when one way was enough.
                        var found = new List<ReleaseOffer>();
                        foreach (var way in AnnaWays(target))
                        {
                            var records = await clients.Annas.SearchAsync(site, way, ct, annaSearch);
                            found.AddRange(records.Select(record => Offer(source, "annas:" + record.Md5 + ":" + record.Extension,
                                record.Author is null ? [] : [record.Author], record.Title, record.Language, record.Extension, AnnasArchiveClient.RecordUri(record.Site, record.Md5), record.SizeBytes, record.IsPart)));
                            if (enough is not null && enough(found))
                            {
                                break;
                            }
                        }

                        return found;
                    }
                    default:
                        return [];
                }
            }
            catch (Exception exception) when (RoutedClients.TunnelLost(exception) is { } lost)
            {
                // The source's tunnel is not up: the source fails with that reason, it is never asked directly.
                throw new DirectSourceException(lost.ReasonKey);
            }
            catch (AnnasArchiveException exception)
            {
                throw new DirectSourceException(SearchErrorKey(exception.Failure));
            }
            catch (Exception exception) when (exception is GutenbergException or OpdsException or NarouException)
            {
                return null;
            }
        }

        // The ncode of a Work that is a Narō web novel.
        private static string? WebNovelCode(WantedTargetData target) => target.ExternalIdentities.Select(identity => identity.Split(':', 2))
            .Where(pair => pair is [WorkMetadataLogic.WebNovelNamespace, _] && NarouClient.IsNcode(pair[1])).Select(pair => pair[1]).FirstOrDefault();

        public async Task<string?> TestAsync(RouteScope scope, AcquisitionConnectionData source, CancellationToken ct)
        {
            // A search that answers proves the source; null means healthy.
            if (source.AcquisitionConnectionTypeId == AcquisitionConnectionType.Narou)
            {
                try
                {
                    using var clients = await OpenAsync(scope, source, ct);
                    await clients.Narou.SearchAsync("小説", ct);
                    return null;
                }
                catch (Exception exception) when (RoutedClients.TunnelLost(exception) is { } lost)
                {
                    return lost.ReasonKey;
                }
                catch (NarouException exception)
                {
                    return exception.Failure == NarouFailure.InvalidResponse ? "source_markup_changed" : "acquisition_unavailable";
                }
            }

            var probe = new WantedTargetData(0, 0, Data.Enums.Media.MediaType.Book, null, "Austen", null, [], null, null, null, [], false, false, false, 0, [], [], null, null, null);
            try
            {
                return await SearchAsync(scope, source, probe, ct) is null ? "acquisition_unavailable" : null;
            }
            catch (Exception exception) when (RoutedClients.TunnelLost(exception) is { } lost)
            {
                return lost.ReasonKey;
            }
            catch (DirectSourceException exception)
            {
                return exception.ErrorKey;
            }
        }

        private static string SearchErrorKey(AnnasArchiveFailure failure) => failure switch
        {
            AnnasArchiveFailure.Gate => "source_gate",
            AnnasArchiveFailure.Refused => "acquisition_authentication_failed",
            AnnasArchiveFailure.InvalidResponse => "source_markup_changed",
            AnnasArchiveFailure.UntrustedOrigin => "source_untrusted_origin",
            AnnasArchiveFailure.RateLimited => "acquisition_rate_limited",
            AnnasArchiveFailure.TimedOut => "source_timeout",
            _ => "acquisition_unavailable"
        };

        // Null when the file is written; a source that downloads in passes (Narō) says how far this pass got.
        public async Task<DirectDownloadPass?> DownloadAsync(LogicContext context, AcquisitionConnectionData source, DownloadData download, string destination, DownloadStoragePaths paths, CancellationToken callerToken, Func<long, long?, Task>? report = null)
        {
            // A download that runs direct is watched: a switch of this source to VPN ends it (the file is fetched again through the tunnel, or the job waits), never goes on direct.
            using var watch = source.UseVpn ? null : _watch?.Begin(source.Id, callerToken);
            var ct = watch?.Token ?? callerToken;
            var directory = Path.GetDirectoryName(destination)!;
            IDisposable Reserve(long bytes) => paths.ReserveWrite(download.OperationId, directory, bytes);
            if (!Uri.TryCreate(download.SourceUrl, UriKind.Absolute, out var address))
            {
                throw new DirectSourceException("acquisition_grab_failed");
            }

            try
            {
                // The file comes through the tunnel of a source that chose VPN; without one the job waits (TunnelUnavailableException reaches the job).
                using var clients = await OpenAsync(await _routes.ReadScopeAsync(context, source.UseVpn, ct), source, ct);
                switch (source.AcquisitionConnectionTypeId)
                {
                    case AcquisitionConnectionType.Gutenberg:
                        var id = download.ExternalId?.Split(':') is [_, var key, ..] && int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var bookId)
                            ? bookId
                            : throw new DirectSourceException("acquisition_grab_failed");
                        await clients.Gutenberg.DownloadAsync(id, destination, ct, paths.Settings.MaxJobBytes, Reserve, report);
                        break;
                    case AcquisitionConnectionType.Opds:
                        await clients.Opds.DownloadAsync(Opds(source), address, destination, ct, paths.Settings.MaxJobBytes, Reserve, report);
                        break;
                    case AcquisitionConnectionType.Narou:
                    {
                        // Chapters kept by earlier passes stay; a pass that ends early continues with the next job.
                        var ncode = download.ExternalId?.Split(':') is ["narou", var code, ..] && NarouClient.IsNcode(code) && address == NarouClient.NovelUri(code)
                            ? code
                            : throw new DirectSourceException("acquisition_grab_failed");
                        var progress = await clients.Narou.DownloadAsync(ncode, destination, paths.Settings.MaxJobBytes, Reserve, ct);
                        if (progress.RetryAfter is { } wait)
                        {
                            throw new DirectSourceWaitException(wait);
                        }

                        return progress.IsComplete ? null : new DirectDownloadPass(progress.Done, progress.Total);
                    }
                    case AcquisitionConnectionType.AnnasArchive:
                        var site = new Uri(address.GetLeftPart(UriPartial.Authority) + "/");
                        var configured = Catalog(source);
                        if (!AnnasArchiveClient.IsTrustedSource(configured, site))
                        {
                            throw new DirectSourceException("acquisition_grab_failed");
                        }

                        var md5 = AnnasArchiveClient.ReadMd5(address) ?? throw new DirectSourceException("acquisition_grab_failed");
                        if (source.ProtectedApiKey is { } memberKey)
                        {
                            try
                            {
                                await clients.Annas.DownloadAsync(configured, AcquisitionConnectionInput.Unprotect(_protector, memberKey), md5, destination, ct, paths.Settings.MaxJobBytes, Reserve, report);
                                break;
                            }
                            catch (AnnasArchiveException exception) when (exception.Failure == AnnasArchiveFailure.Unavailable
                                && !string.Equals(configured.Host, site.Host, StringComparison.OrdinalIgnoreCase))
                            {
                                // The configured member API is down. Retry via the public slow path of the responding mirror, never send the key there.
                            }
                        }

                        // Without a key: the person's file link, else the slow download; a check or a dead link goes to a person.
                        try
                        {
                            if (download.SourceLinkUrl is { } link)
                            {
                                await clients.Annas.DownloadFileAsync(new Uri(link), destination, ct, paths.Settings.MaxJobBytes, Reserve, report);
                            }
                            else
                            {
                                // The mirror that offered the file is the one that serves it.
                                var mirror = new Uri($"{address.Scheme}://{address.Host}/");
                                var page = await clients.Annas.ReadSlowPageAsync(mirror, md5, ct);

                                // The page's own countdown is served once per attempt; a repeated rendering does not restart it.
                                if (page.Wait > TimeSpan.Zero && download.DownloadWaitUntil is null)
                                {
                                    throw new DirectSourceWaitException(page.Wait);
                                }

                                // The page counted down but names no file yet; the next attempt reads it again.
                                if (page.File is null)
                                {
                                    throw new DirectSourceException("acquisition_grab_failed");
                                }

                                await clients.Annas.DownloadFileAsync(page.File, destination, ct, paths.Settings.MaxJobBytes, Reserve, report);
                            }
                        }
                        catch (AnnasArchiveException exception) when (download.SourceLinkUrl is not null || exception.Failure is AnnasArchiveFailure.Gate)
                        {
                            throw new DirectSourceException(ManualLinkKey, AnnasArchiveClient.SlowPageUri(site, md5));
                        }

                        break;
                    default:
                        throw new DirectSourceException("acquisition_grab_failed");
                }
            }
            catch (Exception exception) when (RoutedClients.TunnelLost(exception) is not null)
            {
                // No tunnel: the job rests and asks again; nothing is fetched directly.
                throw new DirectSourceWaitException(TimeSpan.FromMinutes(2), "vpn_unavailable");
            }
            catch (OperationCanceledException) when (watch?.Switched == true && !callerToken.IsCancellationRequested)
            {
                // The source was switched to VPN while the file came directly: the next try goes through the tunnel or waits for one.
                throw new DirectSourceWaitException(TimeSpan.FromSeconds(5), "vpn_unavailable");
            }
            catch (DirectDownloadException exception)
            {
                if (exception.Failure == DirectDownloadFailure.TooLarge) throw new ServiceUnavailableException("download_size_limit");
                throw new DirectSourceException(exception.Failure switch
                {
                    DirectDownloadFailure.Gate => "source_gate",
                    DirectDownloadFailure.Unauthorized => "acquisition_authentication_failed",
                    DirectDownloadFailure.NotAFile => NotAFileKey,
                    _ => "acquisition_unavailable"
                });
            }
            catch (AnnasArchiveException exception)
            {
                throw new DirectSourceException(exception.Failure switch
                {
                    AnnasArchiveFailure.Gate => "source_gate",
                    AnnasArchiveFailure.Refused => "acquisition_authentication_failed",
                    AnnasArchiveFailure.NotAFile => NotAFileKey,
                    _ => "acquisition_unavailable"
                });
            }
            catch (NarouException exception)
            {
                if (exception.Failure == NarouFailure.TooLarge) throw new ServiceUnavailableException("download_size_limit");
                throw new DirectSourceException(exception.Failure switch
                {
                    NarouFailure.InvalidResponse => "source_markup_changed",
                    NarouFailure.Missing => "acquisition_grab_failed",
                    _ => "acquisition_unavailable"
                });
            }
            catch (Exception exception) when (exception is GutenbergException or OpdsException)
            {
                throw new DirectSourceException("acquisition_unavailable");
            }

            return null;
        }

        // Every way to find the work at Anna's Archive: the ISBNs name the edition exactly, then the title with
        // the author, the title alone and the titles of the editions in the other languages.
        internal static IReadOnlyList<string> AnnaWays(WantedTargetData target)
        {
            var ways = new List<string>();
            void Add(string? value)
            {
                var way = value?.Trim();
                if (!string.IsNullOrWhiteSpace(way) && !ways.Contains(way, StringComparer.OrdinalIgnoreCase))
                {
                    ways.Add(way);
                }
            }

            foreach (var isbn in target.Isbns.Take(MaximumIsbns))
            {
                Add(isbn);
            }

            Add(string.Join(' ', new[] { target.CanonicalTitle, BookReleaseJudge.Authors(target.Author).FirstOrDefault() }
                .Where(part => !string.IsNullOrWhiteSpace(part))));
            Add(target.CanonicalTitle);
            foreach (var title in target.EditionTitles.Take(MaximumTitles))
            {
                Add(title);
            }

            return ways;
        }

        // Only documented ISO 639 codes from the source become language evidence. An unknown
        // catalog field must not be disguised as a real language or guessed from the title.
        // A file in several languages ("de, en") names each of them.
        internal static IReadOnlyList<string> TrustedLanguageCodes(string? language) =>
            [.. (language ?? "").Split([',', ';', '/', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(code => LanguageCodes.ToTwoLetter(code)?.ToUpperInvariant()).OfType<string>().Distinct(StringComparer.Ordinal)];

        private static ReleaseOffer Offer(AcquisitionConnectionData source, string guid, string[] authors, string title, string? language, string format, Uri download, long? sizeBytes, bool isPart = false,
            string stage = "title")
        {
            var name = (authors.Length > 0 ? string.Join(", ", authors) + " - " : "") + title
                + string.Concat(TrustedLanguageCodes(language).Select(code => " (" + code + ")")) + " (" + format + ")";
            return new ReleaseOffer(name.Length <= 1000 ? name : name[..1000], source.Id, source.Name, source.Priority, guid, download, download.ToString(), sizeBytes, null, [stage]) { IsPart = isPart };
        }

        // The clients of one call: the registered ones, and for the source's own kind the client over its tunnel when it chose VPN. Anna's Archive then gets the
        // second browser, whose every connection goes through a tunnel too (no tunnel: the page fails with vpn_unavailable, never directly).
        private async Task<SourceClients> OpenAsync(RouteScope scope, AcquisitionConnectionData source, CancellationToken ct)
        {
            if (!source.UseVpn) return new SourceClients(_gutenberg, _opds, _annas, _narou, null);
            switch (source.AcquisitionConnectionTypeId)
            {
                case AcquisitionConnectionType.Gutenberg:
                {
                    var routed = await _routes.OpenAsync(scope, true, _gutenberg, ct);
                    return new SourceClients(routed.Client, _opds, _annas, _narou, routed);
                }
                case AcquisitionConnectionType.Opds:
                {
                    var routed = await _routes.OpenAsync(scope, true, _opds, ct);
                    return new SourceClients(_gutenberg, routed.Client, _annas, _narou, routed);
                }
                case AcquisitionConnectionType.Narou:
                {
                    var routed = await _routes.OpenAsync(scope, true, _narou, ct);
                    return new SourceClients(_gutenberg, _opds, _annas, routed.Client, routed);
                }
                case AcquisitionConnectionType.AnnasArchive:
                {
                    var routed = await _routes.OpenAsync(scope, true, _annas, ct, _vpnBrowser);
                    return new SourceClients(_gutenberg, _opds, routed.Client, _narou, routed);
                }
                default:
                    throw new DirectSourceException("acquisition_grab_failed");
            }
        }

        private sealed class SourceClients(GutenbergClient gutenberg, OpdsClient opds, AnnasArchiveClient annas, NarouClient narou, IDisposable? owner) : IDisposable
        {
            public GutenbergClient Gutenberg { get; } = gutenberg;
            public OpdsClient Opds { get; } = opds;
            public AnnasArchiveClient Annas { get; } = annas;
            public NarouClient Narou { get; } = narou;

            public void Dispose() => owner?.Dispose();
        }

        private OpdsConnection Opds(AcquisitionConnectionData source) =>
            new(new Uri(source.HttpAddress), source.Username, source.ProtectedApiKey is null ? null : AcquisitionConnectionInput.Unprotect(_protector, source.ProtectedApiKey));

        private static Uri Catalog(AcquisitionConnectionData source) => new(source.HttpAddress.TrimEnd('/') + "/");

        private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..32];
    }

    // A pass of a download that continues with the next job: the parts kept so far and all of them.
    internal sealed record DirectDownloadPass(int Done, int Total);

    internal sealed class DirectSourceException(string errorKey, Uri? manualUrl = null) : Exception("The direct source failed.")
    {
        public string ErrorKey { get; } = errorKey;

        // The page a person opens to pass the source's check.
        public Uri? ManualUrl { get; } = manualUrl;
    }

    // A source states its own countdown; the job returns and the monitor resumes it when the wait ends.
    internal sealed class DirectSourceWaitException(TimeSpan wait, string? reasonKey = null) : Exception("The direct source asks to wait.")
    {
        public TimeSpan Wait { get; } = wait;

        // Why it waits when the source's own countdown is not the reason (the tunnel of a source behind a VPN is not up).
        public string? ReasonKey { get; } = reasonKey;
    }
}
