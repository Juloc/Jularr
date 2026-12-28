using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Logic.Media;
using Jularr.Integrations.Logic.Media;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Jularr.Backend.Service.Core
{
    // An image answered for a Work: a file, or its bytes when it was made for this one request.
    internal sealed record CoverFile(string? Path, byte[]? Bytes, string ContentType, DateTimeOffset LastModified);

    // An image answered from the cache of titles that are not Works: a file, or its bytes when nothing is kept. An interim one is the provider's own file, answered while the width is still being made.
    internal sealed record ExternalCoverFile(string? Path, byte[]? Bytes, string ContentType, DateTimeOffset LastModified, string ETag, bool IsInterim = false);

    // Provider images kept under the data folder like Sonarr's MediaCover: fetched once, kept as downloaded with a few widths beside them, each in the one format the Owner chose (JPEG XL by cjxl, else WebP), served only by Jularr.
    // A browser that does not take the stored format is answered with a copy, made once and kept in the cache of external images, which the Owner's days and size bound.
    internal sealed partial class CoverStore(IOptions<MediaOptions> options, CoverClient client, MediaTranscoder transcoder, JxlEncoder jxl, ILogger<CoverStore> logger)
    {
        // A few conversions for browsers that do not take the stored format run beside each other, not a page's worth.
        private static readonly SemaphoreSlim DeriveGate = new(2, 2);

        // Widths made behind an answer, one after the other; the stems that wait or run.
        private static readonly SemaphoreSlim LaterGate = new(1, 1);
        private static readonly ConcurrentDictionary<string, byte> Later = new(StringComparer.Ordinal);

        // A provider's file up to this size is answered itself while its width is being made: TMDB's w500 poster weighs 30 to 120 KB.
        private const long InterimBytes = 400 * 1024;

        // Without a folder nothing is kept and the providers' own addresses stay in use.
        public bool IsEnabled => options.Value.CoversPath.Length > 0;

        // Widths can be made at all; without ffmpeg only the downloads are kept.
        public bool CanScale => transcoder.IsAvailable;

        // The format widths are really kept in: the chosen one, JPEG XL only where cjxl runs.
        public CoverFormat EffectiveFormat(CoverFormat chosen) => chosen == CoverFormat.Jxl && !jxl.IsAvailable ? CoverFormat.WebP : chosen;

        public string Folder(long workId) => Path.Combine(options.Value.CoversPath, workId.ToString(CultureInfo.InvariantCulture));

        // After a Work's metadata was saved: its poster and backdrop are fetched when the provider's address is new.
        public async Task StoreAsync(LogicContext context, long workId, CancellationToken ct)
        {
            if (!IsEnabled)
            {
                return;
            }

            try
            {
                var targets = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadPendingCoversAsync(new WorkCoverQueryData(workId, 4), token), ct);
                await StoreAsync(context, targets, ct, targets.Count);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // A cover never fails the import it belongs to; the sweep tries again.
                logger.LogWarning(exception, "The covers of Work {WorkId} could not be stored.", workId);
            }
        }

        // Fetches each target, keeps it and records it; one that cannot be fetched waits a day. A pass fetches and keeps that many targets together, then records them one after
        // the other: the poster and backdrop of one Work are fetched together, a sweep one by one.
        public async Task<int> StoreAsync(LogicContext context, IReadOnlyList<WorkCoverTargetData> targets, CancellationToken ct, int parallelism = 1)
        {
            var stored = 0;
            if (targets.Count == 0)
            {
                return stored;
            }

            // The Owner's format, read once for the pass.
            var format = EffectiveFormat((await context.ExecuteBatchAsync((ctx, token) => ctx.ReadCoverCacheSettingsAsync(token), ct)).FormatId);
            foreach (var together in targets.Chunk(Math.Max(parallelism, 1)))
            {
                var fetched = await Task.WhenAll(together.Select(target => FetchAsync(target, format, ct)));
                foreach (var (target, data, tunnelDown) in fetched)
                {
                    // A provider that chose VPN has no tunnel: the cover stays as it is and is asked again, it does not wait a day.
                    if (tunnelDown)
                    {
                        continue;
                    }

                    if (data is not null)
                    {
                        await context.ExecuteBatchAsync(async (ctx, token) =>
                        {
                            await ctx.SaveWorkCoverAsync(data, token);
                            return true;
                        }, ct);
                        stored++;
                        continue;
                    }

                    await context.ExecuteBatchAsync(async (ctx, token) =>
                    {
                        await ctx.SaveWorkCoverFailureAsync(target, token);
                        return true;
                    }, ct);
                }
            }

            return stored;
        }

        // The marker a poster carries until it is kept: it came from the book's own file, not from a provider.
        public const string FileSource = "jularr:book-file";

        // A cover the book file itself carried: kept like a downloaded one and shown as the Work's poster, where no provider names one. The provider that later names a poster
        // of its own replaces it; a Work that cannot be given one is not asked again for a week.
        public async Task<bool> StoreFileAsync(LogicContext context, long workId, byte[] bytes, string contentType, CancellationToken ct)
        {
            var target = new WorkCoverTargetData(workId, CoverKind.Poster, null, FileSource);
            if (!IsEnabled || bytes.Length == 0)
            {
                await context.ExecuteBatchAsync(async (ctx, token) =>
                {
                    await ctx.SaveWorkCoverFailureAsync(target, token);
                    return true;
                }, ct);
                return false;
            }

            var format = EffectiveFormat((await context.ExecuteBatchAsync((ctx, token) => ctx.ReadCoverCacheSettingsAsync(token), ct)).FormatId);
            var version = Convert.ToHexStringLower(SHA256.HashData(bytes))[..12];
            await WriteAsync(target, bytes, contentType, format, ct);
            var data = new WorkCoverStoredData(target, contentType, version, CoverPaths.Url(workId, CoverKind.Poster, null, version), format);
            return await context.ExecuteBatchAsync(async (ctx, token) =>
            {
                await ctx.SavePosterFromFileAsync(target, token);
                await ctx.SaveWorkCoverAsync(data, token);
                return true;
            }, ct);
        }

        // The target downloaded and kept; no result when it cannot be fetched.
        private async Task<(WorkCoverTargetData Target, WorkCoverStoredData? Data, bool TunnelDown)> FetchAsync(WorkCoverTargetData target, CoverFormat format, CancellationToken ct)
        {
            try
            {
                var (bytes, contentType) = await client.DownloadAsync(target.SourceUrl, ct);
                var version = Convert.ToHexStringLower(SHA256.HashData(bytes))[..12];
                await WriteAsync(target, bytes, contentType, format, ct);
                return (target, new WorkCoverStoredData(target, contentType, version, CoverPaths.Url(target.WorkId, target.CoverKindId, target.WorkUnitId, version), format), false);
            }
            catch (HttpRequestException exception) when (RoutedClients.TunnelLost(exception) is not null)
            {
                logger.LogInformation("A cover of Work {WorkId} waits for the VPN tunnel.", target.WorkId);
                return (target, null, true);
            }
            catch (Exception exception) when (exception is HttpRequestException or InvalidDataException or IOException or UnauthorizedAccessException
                || exception is OperationCanceledException && !ct.IsCancellationRequested)
            {
                logger.LogInformation("A cover of Work {WorkId} could not be fetched: {Reason}", target.WorkId, exception.Message);
                return (target, null, false);
            }
        }

        // The original as downloaded, then each width in the one format; a width the tools cannot make in it is made in the next one. Once every width is made the
        // original leaves (the owner's choice: only the sizes the pages show are kept); without the tools it stays and answers.
        private async Task WriteAsync(WorkCoverTargetData target, byte[] bytes, string contentType, CoverFormat format, CancellationToken ct)
        {
            var folder = Folder(target.WorkId);
            Directory.CreateDirectory(folder);
            var name = CoverPaths.Name(target.CoverKindId, target.WorkUnitId);
            var temporary = Path.Combine(folder, name + "." + Guid.NewGuid().ToString("N") + ".partial");
            try
            {
                await File.WriteAllBytesAsync(temporary, bytes, ct);
                foreach (var old in Directory.EnumerateFiles(folder, name + ".*").Concat(Directory.EnumerateFiles(folder, name + "-*.*")).Where(path => !path.Contains(".partial", StringComparison.Ordinal)))
                {
                    File.Delete(old);
                }

                var original = Path.Combine(folder, name + "." + CoverClient.Extension(contentType));
                File.Move(temporary, original, overwrite: true);
                var made = true;
                foreach (var width in CoverPaths.Widths(target.CoverKindId))
                {
                    made &= await ScaleAsync(original, Path.Combine(folder, name + "-" + width.ToString(CultureInfo.InvariantCulture)), width, format, ct) is not null;
                }

                if (made)
                {
                    File.Delete(original);
                }
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        // One width in one file: written aside, its first bytes checked and moved in whole; only then do the files of the other formats of that width leave. Returns the extension made, none when no tool could.
        private async Task<string?> ScaleAsync(string original, string stem, int width, CoverFormat format, CancellationToken ct)
        {
            foreach (var extension in CoverPaths.Extensions(format))
            {
                if (extension == "jxl" && !jxl.IsAvailable)
                {
                    continue;
                }

                var scaled = stem + "." + Guid.NewGuid().ToString("N") + ".partial." + extension;
                try
                {
                    var made = extension == "jxl" ? await ScaleJxlAsync(original, scaled, width, ct) : await transcoder.ScaleImageAsync(original, scaled, width, ct);
                    if (made && IsFormat(scaled, extension))
                    {
                        File.Move(scaled, stem + "." + extension, overwrite: true);
                        RemoveOtherFormats(stem, extension);
                        return extension;
                    }
                }
                finally
                {
                    File.Delete(scaled);
                }
            }

            return null;
        }

        // JPEG XL is encoded from a lossless scaled copy, not from the JPEG, so the picture is compressed lossy only once.
        private async Task<bool> ScaleJxlAsync(string original, string output, int width, CancellationToken ct)
        {
            var lossless = output + ".lossless.png";
            try
            {
                return await transcoder.ScaleImageAsync(original, lossless, width, ct) && await jxl.EncodeAsync(lossless, output, ct);
            }
            finally
            {
                File.Delete(lossless);
            }
        }

        private static bool IsFormat(string path, string extension)
        {
            using var stream = File.OpenRead(path);
            var header = new byte[12];
            return CoverPaths.IsFormat(header.AsSpan(0, stream.ReadAtLeast(header, header.Length, false)), extension);
        }

        private void RemoveOtherFormats(string stem, string keep)
        {
            foreach (var format in CoverPaths.WidthFormats.Where(format => format.Extension != keep))
            {
                try
                {
                    File.Delete(stem + "." + format.Extension);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning(exception, "A cover width in another format could not be removed.");
                }
            }
        }

        // The file that answers for a name and width: the stored width in the best format the client takes, a copy made for it when it takes none, else the original.
        public async Task<CoverFile?> FindAsync(long workId, CoverKind kind, long? workUnitId, int? width, string originalContentType, CoverFormats accepts, CancellationToken ct)
        {
            var folder = Folder(workId);
            var name = CoverPaths.Name(kind, workUnitId);
            var original = Path.Combine(folder, name + "." + CoverClient.Extension(originalContentType));
            if (width is { } wanted && await ChooseAsync(Path.Combine(folder, name + "-" + wanted.ToString(CultureInfo.InvariantCulture)), original, wanted, accepts, ct) is { } chosen)
            {
                return chosen;
            }

            if (File.Exists(original))
            {
                return new CoverFile(original, null, originalContentType, Written(original));
            }

            // The original is not kept: the largest width answers for it.
            var largest = CoverPaths.Widths(kind).Max();
            return width == largest ? null : await ChooseAsync(Path.Combine(folder, name + "-" + largest.ToString(CultureInfo.InvariantCulture)), original, largest, accepts, ct);
        }

        // The stored width the client takes; when the only stored format is one it does not name, its WebP or JPEG copy, made with the first such answer.
        private async Task<CoverFile?> ChooseAsync(string stem, string original, int width, CoverFormats accepts, CancellationToken ct)
        {
            var present = CoverPaths.WidthFormats.Where(format => File.Exists(stem + "." + format.Extension)).ToList();
            if (present.Count == 0)
            {
                return null;
            }

            var served = CoverPaths.Serve(present.Select(format => format.Extension), accepts);
            if (served is not null)
            {
                return new CoverFile(stem + "." + served, null, WidthContentType(served), Written(stem + "." + served));
            }

            var extension = CoverPaths.Derive(accepts);
            var stored = stem + "." + present[0].Extension;
            var copy = CopyPath(stored, extension);
            if (!File.Exists(copy))
            {
                await DeriveGate.WaitAsync(ct);
                try
                {
                    var source = File.Exists(original) ? original : stored;
                    if (!File.Exists(copy) && !await WithReadableAsync(source, path => DeriveAsync(path, copy, width, extension, ct), ct))
                    {
                        return null;
                    }
                }
                finally
                {
                    DeriveGate.Release();
                }
            }

            Use(copy);
            return new CoverFile(copy, null, WidthContentType(extension), Written(stored));
        }

        // The copy of a stored width for browsers that do not take its format. It is named by the width's file, its length and its last bytes, so a replaced cover gets a new one, and lies
        // beside the cached external images like one of them: TrimExternal removes it when nobody asked for it for the Owner's days.
        private string CopyPath(string stored, string extension)
        {
            using var file = File.OpenRead(stored);
            var name = Encoding.UTF8.GetBytes(Path.GetRelativePath(options.Value.CoversPath, stored) + "|" + file.Length.ToString(CultureInfo.InvariantCulture) + "|");
            var bytes = new byte[name.Length + 1024];
            name.CopyTo(bytes, 0);
            file.Seek(-Math.Min(1024, file.Length), SeekOrigin.End);
            var read = file.ReadAtLeast(bytes.AsSpan(name.Length), 1024, false);
            var key = Convert.ToHexStringLower(SHA256.HashData(bytes.AsSpan(0, name.Length + read)))[..32];
            return Path.Combine(options.Value.CoversPath, "external", key[..2], key + "." + extension);
        }

        // Use keeps an image: the time is renewed at most every ten minutes.
        private static void Use(string path)
        {
            if (File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddMinutes(-10))
            {
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            }
        }

        // Runs the work on a file ffmpeg can read: the file itself, or a JPEG XL width decoded to PNG for it alone. False when it cannot be decoded or made.
        private async Task<bool> WithReadableAsync(string path, Func<string, Task<bool>> work, CancellationToken ct)
        {
            if (!path.EndsWith(".jxl", StringComparison.Ordinal))
            {
                return await work(path);
            }

            var decoded = Path.Combine(Path.GetTempPath(), "jularr-cover-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                return await jxl.DecodeAsync(path, decoded, ct) && await work(decoded);
            }
            finally
            {
                File.Delete(decoded);
            }
        }

        // Written aside and moved in whole.
        private async Task<bool> DeriveAsync(string original, string copy, int width, string extension, CancellationToken ct)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            var temporary = copy + "." + Guid.NewGuid().ToString("N") + ".partial." + extension;
            try
            {
                if (!await transcoder.ScaleImageAsync(original, temporary, width, ct) || !IsFormat(temporary, extension))
                {
                    return false;
                }

                File.Move(temporary, copy, overwrite: true);
                return true;
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        private static string WidthContentType(string extension) => CoverPaths.WidthFormats.First(format => format.Extension == extension).ContentType;

        private static DateTimeOffset Written(string path) => new(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);

        // The widths of one stored cover in this format, made again from its download, or where that is not kept from the width's own file; a width already in it only
        // loses the files of other formats. False when nothing is left to make it from or no tool could make a width.
        public async Task<bool> ConvertAsync(WorkCoverConvertData cover, CoverFormat format, CancellationToken ct)
        {
            var folder = Folder(cover.WorkId);
            var name = CoverPaths.Name(cover.CoverKindId, cover.WorkUnitId);
            var original = Path.Combine(folder, name + "." + CoverClient.Extension(cover.ContentType));
            var converted = true;
            foreach (var width in CoverPaths.Widths(cover.CoverKindId))
            {
                var stem = Path.Combine(folder, name + "-" + width.ToString(CultureInfo.InvariantCulture));
                var target = CoverPaths.Extensions(format)[0];
                if (File.Exists(stem + "." + target))
                {
                    RemoveOtherFormats(stem, target);
                }
                else if (File.Exists(original))
                {
                    converted &= await ScaleAsync(original, stem, width, format, ct) is not null;
                }
                else if (CoverPaths.WidthFormats.FirstOrDefault(stored => File.Exists(stem + "." + stored.Extension)) is { Extension: { } extension })
                {
                    converted &= await WithReadableAsync(stem + "." + extension, async path => await ScaleAsync(path, stem, width, format, ct) is not null, ct);
                }
                else
                {
                    converted = false;
                }
            }

            return converted;
        }

        // The cache of titles that are not Works: widths in another format than this one are made again from the cached download, this many at most; images nobody has the download of stay as they are.
        public async Task<int> ConvertExternalAsync(CoverFormat format, int limit, CancellationToken ct)
        {
            var root = Path.Combine(options.Value.CoversPath, "external");
            if (!IsEnabled || !Directory.Exists(root))
            {
                return 0;
            }

            var target = CoverPaths.Extensions(format)[0];
            var stale = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Select(path => (Path: path, Match: ExternalWidth().Match(Path.GetFileName(path))))
                .Where(item => item.Match.Success && item.Match.Groups[3].Value != target)
                .GroupBy(item => (Folder: Path.GetDirectoryName(item.Path)!, Key: item.Match.Groups[1].Value, Width: int.Parse(item.Match.Groups[2].ValueSpan, CultureInfo.InvariantCulture)));
            var converted = 0;
            foreach (var width in stale)
            {
                var gate = ExternalGates[Convert.ToInt32(width.Key.Key[..2], 16)];
                await gate.WaitAsync(ct);
                try
                {
                    var stem = Path.Combine(width.Key.Folder, width.Key.Key + "-" + width.Key.Width.ToString(CultureInfo.InvariantCulture));
                    var original = Directory.EnumerateFiles(width.Key.Folder, width.Key.Key + ".*").FirstOrDefault(path => !path.EndsWith(".partial", StringComparison.Ordinal));
                    if (File.Exists(stem + "." + target))
                    {
                        RemoveOtherFormats(stem, target);
                    }
                    else if (original is null || await ScaleAsync(original, stem, width.Key.Width, format, ct) is null)
                    {
                        continue;
                    }
                }
                finally
                {
                    gate.Release();
                }

                if (++converted >= limit)
                {
                    break;
                }
            }

            return converted;
        }

        private const string NoImage = ".none";

        // The cache for titles that are not Works: the provider's image is fetched when nobody asked for it yet, kept by its address, and every serve counts as use.
        private static readonly SemaphoreSlim[] ExternalGates = [.. Enumerable.Range(0, 256).Select(_ => new SemaphoreSlim(1, 1))];

        // With remembersMissing an address the provider has no image at is not asked for again while the cache keeps the note.
        public async Task<ExternalCoverFile> ReadExternalAsync(string url, int? width, CoverFormats accepts, CoverFormat format, bool keeps, CancellationToken ct,
            bool remembersMissing = false)
        {
            if (!CoverClient.IsProviderAddress(url) || width is { } wanted && !CoverPaths.ExternalWidths.Contains(wanted))
            {
                throw new KeyNotFoundException("The image is not available.");
            }

            var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..32];
            var found = await ReadCachedAsync(key, async token =>
            {
                try
                {
                    return await client.DownloadAsync(url, token);
                }
                catch (HttpRequestException exception) when (remembersMissing && exception.StatusCode == HttpStatusCode.NotFound)
                {
                    return null;
                }
                catch (Exception exception) when (exception is HttpRequestException or InvalidDataException || exception is OperationCanceledException && !token.IsCancellationRequested)
                {
                    logger.LogInformation("A provider image could not be fetched: {Reason}", exception.Message);
                    throw new KeyNotFoundException("The image is not available.", exception);
                }
            }, width, accepts, format, keeps, ct, mayStandIn: true);
            return found ?? throw new KeyNotFoundException("The image is not available.");
        }

        // An image of the cache by its key, made by the caller when it is not there. A caller that finds none says so once: the key is remembered as without an image
        // until it leaves the cache. With mayStandIn the image itself answers for a width that is not made yet, which is then made behind the answer.
        public async Task<ExternalCoverFile?> ReadCachedAsync(string key, Func<CancellationToken, Task<(byte[] Bytes, string ContentType)?>> fetch, int? width, CoverFormats accepts,
            CoverFormat format, bool keeps, CancellationToken ct, bool mayStandIn = false)
        {
            var folder = Path.Combine(options.Value.CoversPath, "external", key[..2]);
            var stem = Path.Combine(folder, key + (width is { } wide ? "-" + wide.ToString(CultureInfo.InvariantCulture) : ""));

            // A width that is there in a format the client takes is answered at once, also while another image of this gate is being fetched.
            if (width is not null && CoverPaths.Serve(CoverPaths.WidthFormats.Select(stored => stored.Extension).Where(extension => File.Exists(stem + "." + extension)), accepts) is { } ready)
            {
                Use(stem + "." + ready);
                return External(key, width, new CoverFile(stem + "." + ready, null, WidthContentType(ready), Created(stem + "." + ready)));
            }

            var gate = ExternalGates[Convert.ToInt32(key[..2], 16)];
            await gate.WaitAsync(ct);
            try
            {
                var original = Directory.Exists(folder) ? Directory.EnumerateFiles(folder, key + ".*").FirstOrDefault(path => !path.EndsWith(".partial", StringComparison.Ordinal)) : null;
                if (original?.EndsWith(NoImage, StringComparison.Ordinal) == true)
                {
                    File.SetLastWriteTimeUtc(original, DateTime.UtcNow);
                    return null;
                }

                if (original is null)
                {
                    if (await fetch(ct) is not var (bytes, contentType))
                    {
                        if (IsEnabled)
                        {
                            Directory.CreateDirectory(folder);
                            await File.WriteAllBytesAsync(Path.Combine(folder, key + NoImage), [], ct);
                        }

                        return null;
                    }

                    // With nothing to keep, or no folder, the image is passed on as it comes.
                    if (!keeps || !IsEnabled)
                    {
                        return new ExternalCoverFile(null, bytes, contentType, DateTimeOffset.UtcNow, "\"" + key + "\"");
                    }

                    Directory.CreateDirectory(folder);
                    original = Path.Combine(folder, key + "." + CoverClient.Extension(contentType));
                    var temporary = original + "." + Guid.NewGuid().ToString("N") + ".partial";
                    await File.WriteAllBytesAsync(temporary, bytes, ct);
                    File.Move(temporary, original, overwrite: true);
                }

                Use(original);
                var isInterim = false;
                if (width is { } size)
                {
                    // A width nobody asked for yet is made in the Owner's format; one kept in another is converted by the backfill job. The person does not wait for it when the provider's file is small.
                    if (!CoverPaths.WidthFormats.Any(stored => File.Exists(stem + "." + stored.Extension)))
                    {
                        if (mayStandIn && CanScale && IsPlain(original) && new FileInfo(original).Length <= InterimBytes)
                        {
                            isInterim = true;
                            ScaleLater(original, stem, size, EffectiveFormat(format));
                        }
                        else
                        {
                            await ScaleAsync(original, stem, size, EffectiveFormat(format), ct);
                        }
                    }

                    if (!isInterim && await ChooseAsync(stem, original, size, accepts, ct) is { } chosen)
                    {
                        return External(key, size, chosen with { LastModified = Created(original) });
                    }
                }

                return new ExternalCoverFile(original, null, CoverClient.ContentType(Path.GetExtension(original)), Created(original), "\"" + key + "o\"", isInterim);
            }
            finally
            {
                gate.Release();
            }
        }

        private static ExternalCoverFile External(string key, int? width, CoverFile file) =>
            new(file.Path, file.Bytes, file.ContentType, file.LastModified, "\"" + key + width?.ToString(CultureInfo.InvariantCulture) + CoverPaths.ETagSuffix(file.ContentType) + "\"");

        private static DateTimeOffset Created(string path) => new(File.GetCreationTimeUtc(path), TimeSpan.Zero);

        // A format every browser takes, so the file itself can stand in for a width.
        private static bool IsPlain(string path) => Path.GetExtension(path) is ".jpg" or ".jpeg" or ".png";

        // One width made behind the answer; the next request finds it. Nobody waits for it, so a failure is only logged and the next request tries again.
        private void ScaleLater(string original, string stem, int width, CoverFormat format)
        {
            if (!Later.TryAdd(stem, 0))
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                await LaterGate.WaitAsync();
                try
                {
                    await ScaleAsync(original, stem, width, format, CancellationToken.None);
                }
                catch (Exception exception)
                {
                    logger.LogInformation("A cached image could not be made smaller: {Reason}", exception.Message);
                }
                finally
                {
                    LaterGate.Release();
                    Later.TryRemove(stem, out _);
                }
            }, CancellationToken.None);
        }

        // An image made ready before anybody asks: fetched, its width in the Owner's format, and the WebP copy for browsers that do not take that. True when something was made; an
        // image that is ready only counts as used (once a day), so the ones on the lists stay in the cache.
        public async Task<bool> PrepareExternalAsync(string url, int width, CoverFormat format, CancellationToken ct)
        {
            var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..32];
            var stem = Path.Combine(options.Value.CoversPath, "external", key[..2], key + "-" + width.ToString(CultureInfo.InvariantCulture));
            var stored = CoverPaths.WidthFormats.Select(kept => stem + "." + kept.Extension).FirstOrDefault(File.Exists);
            if (stored is not null && (!stored.EndsWith(".jxl", StringComparison.Ordinal) || File.Exists(CopyPath(stored, "webp"))))
            {
                foreach (var path in stored.EndsWith(".jxl", StringComparison.Ordinal) ? [stored, CopyPath(stored, "webp")] : (string[])[stored])
                {
                    if (File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddDays(-1)) Use(path);
                }

                return false;
            }

            if (stored is null)
            {
                var found = await ReadExternalAsync(url, null, CoverFormats.None, format, true, ct);
                if (found.Path is null || await ScaleAsync(found.Path, stem, width, EffectiveFormat(format), ct) is null)
                {
                    throw new KeyNotFoundException("The image cannot be made ready.");
                }
            }

            await ReadExternalAsync(url, width, CoverFormats.WebP, format, true, ct);
            return true;
        }

        // Images nobody looked at for the days, then the least recently used above the size, leave; nothing at all is kept with a size of zero.
        public int TrimExternal(int keepDays, long maximumBytes)
        {
            var root = Path.Combine(options.Value.CoversPath, "external");
            if (!IsEnabled || !Directory.Exists(root))
            {
                return 0;
            }

            // One image is its original and the widths made from it, all named by the key.
            var entries = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .GroupBy(path => Path.GetFileName(path).Split('.', '-')[0], StringComparer.Ordinal)
                .Select(group => (Files: group.ToList(), Used: group.Max(File.GetLastWriteTimeUtc), Size: group.Sum(path => new FileInfo(path).Length)))
                .OrderBy(entry => entry.Used).ToList();
            var total = entries.Sum(entry => entry.Size);
            var removed = 0;
            foreach (var entry in entries)
            {
                if (entry.Used >= DateTime.UtcNow.AddDays(-keepDays) && total <= maximumBytes)
                {
                    continue;
                }

                foreach (var path in entry.Files)
                {
                    try
                    {
                        File.Delete(path);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        logger.LogWarning(exception, "A cached image could not be removed.");
                    }
                }

                total -= entry.Size;
                removed++;
            }

            return removed;
        }

        // A deleted Work takes its covers along.
        public void Delete(long workId)
        {
            try
            {
                if (IsEnabled && Directory.Exists(Folder(workId)))
                {
                    Directory.Delete(Folder(workId), true);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(exception, "The covers of Work {WorkId} could not be removed.", workId);
            }
        }

        // Files no stored cover refers to: those of deleted Works, of replaced images and of interrupted writes. An original whose widths are all made leaves too, so
        // covers kept before originals were given up shrink with the next sweep.
        public async Task<int> SweepAsync(LogicContext context, CancellationToken ct)
        {
            if (!IsEnabled || !Directory.Exists(options.Value.CoversPath))
            {
                return 0;
            }

            var removed = 0;
            var folders = Directory.EnumerateDirectories(options.Value.CoversPath)
                .Select(path => (Path: path, Id: long.TryParse(global::System.IO.Path.GetFileName(path), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : (long?)null))
                .Where(folder => folder.Id is not null).ToList();
            foreach (var chunk in folders.Chunk(200))
            {
                var known = (await context.ExecuteBatchAsync((ctx, token) => ctx.ReadStoredCoversAsync(new WorkCoverWorkIdsData([.. chunk.Select(folder => folder.Id!.Value)]), token), ct))
                    .GroupBy(cover => cover.WorkId).ToDictionary(group => group.Key, group => group.Select(cover => CoverPaths.Name(cover.CoverKindId, cover.WorkUnitId)).ToHashSet(StringComparer.Ordinal));
                foreach (var folder in chunk)
                {
                    known.TryGetValue(folder.Id!.Value, out var names);
                    foreach (var file in Directory.EnumerateFiles(folder.Path))
                    {
                        var match = StoredFile().Match(global::System.IO.Path.GetFileName(file));
                        // A file just written may not be recorded yet.
                        var stale = !match.Success || names is null || !names.Contains(match.Groups[1].Value)
                            || match.Groups[2].Length == 0 && WidthsMade(folder.Path, match.Groups[1].Value);
                        if (stale && File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddHours(-1))
                        {
                            File.Delete(file);
                            removed++;
                        }
                    }

                    if (!Directory.EnumerateFileSystemEntries(folder.Path).Any())
                    {
                        Directory.Delete(folder.Path);
                    }
                }
            }

            return removed;
        }

        // Every width of this cover is stored in one of the width formats.
        private static bool WidthsMade(string folder, string name)
        {
            var kind = name switch { "poster" => CoverKind.Poster, "backdrop" => CoverKind.Backdrop, _ => CoverKind.UnitImage };
            return CoverPaths.Widths(kind).All(width => CoverPaths.WidthFormats.Any(format =>
                File.Exists(Path.Combine(folder, name + "-" + width.ToString(CultureInfo.InvariantCulture) + "." + format.Extension))));
        }

        [GeneratedRegex("^(poster|backdrop|unit-[0-9]+)(-[0-9]+)?\\.(?:jpg|png|gif|webp|avif|jxl)$", RegexOptions.CultureInvariant)]
        private static partial Regex StoredFile();

        [GeneratedRegex("^([0-9a-f]{32})-([0-9]{3,4})\\.(jxl|webp|jpg)$", RegexOptions.CultureInvariant)]
        private static partial Regex ExternalWidth();
    }
}
