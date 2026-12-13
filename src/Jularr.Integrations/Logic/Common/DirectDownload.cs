using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Jularr.Integrations.Data.Browser;
using Jularr.Integrations.Data.Common;

using Jularr.Integrations.Logic.Storage;

namespace Jularr.Integrations.Logic.Common
{
    // Bounded HTTPS downloads for direct sources: own-origin credentials, limited redirects, one renewal of expired links.
    internal static class DirectDownload
    {
        private const int MaximumRedirects = 5;
        private const long MaximumPageBytes = 4L * 1024 * 1024;
        private static readonly string[] GateMarkers = ["cf-challenge", "challenge-platform", "ddos-guard", "ddg-captcha", "g-recaptcha", "h-captcha"];

        // A page behind a browser check is read by a real browser; without one the check stands and a person takes over.
        public static async Task<string> ReadPageAsync(HttpClient http, Uri uri, ISourceGateResolver gates, ISourceBrowser browser, CancellationToken ct)
        {
            // A source that refused or limited requests is left alone until its wait is over; its check stands meanwhile.
            if (browser.RetryAt(uri) > DateTimeOffset.UtcNow)
            {
                throw new DirectDownloadException(DirectDownloadFailure.Gate, "The source waits after it refused a request.");
            }

            try
            {
                using var response = await SendAsync(http, uri, null, gates, ct);
                var page = await ReadPageContentAsync(response, ct);
                if (response.Content.Headers.ContentType?.MediaType?.Equals("text/html", StringComparison.OrdinalIgnoreCase) == true
                    && IsGatePage(page))
                {
                    throw new DirectDownloadException(DirectDownloadFailure.Gate, "The source returned a browser check instead of its page.");
                }

                return page;
            }
            catch (DirectDownloadException exception) when (exception.Failure == DirectDownloadFailure.Gate)
            {
                var page = await browser.ReadPageAsync(uri, ct);
                if (page is not null)
                {
                    return page;
                }

                throw;
            }
        }

        // A file behind a browser check is fetched by a real browser; the storage rules stay the caller's.
        public static async Task SaveFileAsync(HttpClient http, Uri uri, string destination, ISourceGateResolver gates, ISourceBrowser browser, long? maximumBytes,
            Func<long, IDisposable>? reserveWrite, CancellationToken ct, Func<long, long?, Task>? progress = null, string? identity = null)
        {
            // A file that was there before and is no part of ours is never removed.
            var foreign = File.Exists(destination) && !CanResume(destination);
            try
            {
                await DownloadAsync(http, uri, null, destination, gates, maximumBytes, reserveWrite, ct, progress, identity);
            }
            catch (DirectDownloadException exception) when (exception.Failure == DirectDownloadFailure.Gate
                || exception.Failure == DirectDownloadFailure.NotAFile && browser.IsAvailable)
            {
                // A page in place of the file may still lead a real browser to it; without one it is no file. The browser starts the file anew.
                if (!foreign) Discard(destination);
                if (progress is not null) await progress(0, null);
                await browser.SaveFileAsync(uri, destination, maximumBytes, reserveWrite, ct, progress);
            }
        }

        // A file that stopped part-way continues where it stopped when the source proves it is still the same file; otherwise it starts over.
        // The identity names the file when its address changes between attempts (a signed link); by default it is the address.
        public static async Task DownloadAsync(HttpClient http, Uri uri, DirectCredentials? credentials, string destination, ISourceGateResolver gates, long? maximumBytes,
            Func<long, IDisposable>? reserveWrite, CancellationToken ct, Func<long, long?, Task>? progress = null, string? identity = null)
        {
            var key = identity ?? uri.AbsoluteUri;
            var resume = ReadResume(destination, key, out var offset);
            using (var response = await SendAsync(http, uri, credentials, gates, ct, resume is null ? null : (offset, resume.Validator)))
            {
                if (resume is null)
                {
                    await SaveAsync(response, destination, maximumBytes, ct, reserveWrite, progress, resumeSource: key);
                    return;
                }

                if (response.StatusCode == HttpStatusCode.PartialContent && Continues(response.Content.Headers.ContentRange, offset, resume.Total))
                {
                    await SaveAsync(response, destination, maximumBytes, ct, reserveWrite, progress, offset, resume.Total);
                    return;
                }

                // The whole file again: it changed, or the source does not continue. The old bytes never stay in front of it.
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    Discard(destination);
                    await SaveAsync(response, destination, maximumBytes, ct, reserveWrite, progress, resumeSource: key);
                    return;
                }
            }

            // A range the source refused or answered wrongly: once more from the start, without one.
            Discard(destination);
            using var whole = await SendAsync(http, uri, credentials, gates, ct);
            await SaveAsync(whole, destination, maximumBytes, ct, reserveWrite, progress, resumeSource: key);
        }

        // The part file and the note beside it that says how it may continue.
        public static void Discard(string destination)
        {
            File.Delete(destination);
            File.Delete(ResumePath(destination));
        }

        // Only a part with its note may stay for the next attempt; any other part is a leftover.
        public static bool CanResume(string destination) => File.Exists(destination) && File.Exists(ResumePath(destination));

        private static string ResumePath(string destination) => destination + ".resume";

        // The bytes already written, when they may continue: the same address, a validator of the source, the file not yet whole.
        internal static DirectResume? ReadResume(string destination, string source, out long offset)
        {
            offset = 0;
            try
            {
                if (CanResume(destination)
                    && JsonSerializer.Deserialize<DirectResume>(File.ReadAllBytes(ResumePath(destination))) is { } resume
                    && resume.Source == source && !string.IsNullOrEmpty(resume.Validator)
                    && new FileInfo(destination).Length is var length && length > 0 && length < resume.Total)
                {
                    offset = length;
                    return resume;
                }
            }
            catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
            {
                // An unreadable note is no promise: the file starts over.
            }

            // A part with a note that does not fit starts over; a file without a note is not ours and stays.
            if (File.Exists(ResumePath(destination))) Discard(destination);
            return null;
        }

        // A file may continue later only when the source names its size and proves its identity (a strong ETag or the time it changed).
        private static void WriteResume(HttpResponseMessage response, string source, string destination)
        {
            var validator = response.Headers.ETag is { IsWeak: false } tag ? tag.Tag
                : response.Content.Headers.LastModified is { } modified ? modified.ToString("R", CultureInfo.InvariantCulture) : null;
            if (validator is null || response.Content.Headers.ContentLength is not > 0 || response.StatusCode != HttpStatusCode.OK
                || response.Headers.AcceptRanges.Contains("none", StringComparer.OrdinalIgnoreCase))
            {
                return;
            }

            File.WriteAllBytes(ResumePath(destination), JsonSerializer.SerializeToUtf8Bytes(new DirectResume(source, validator, response.Content.Headers.ContentLength.Value)));
        }

        // The answer continues exactly at the bytes already kept and ends with the file as it was.
        internal static bool Continues(ContentRangeHeaderValue? range, long offset, long total) =>
            range is { HasRange: true, HasLength: true } && string.Equals(range.Unit, "bytes", StringComparison.OrdinalIgnoreCase)
            && range.From == offset && range.Length == total && range.To == total - 1;

        public static async Task<HttpResponseMessage> SendAsync(HttpClient http, Uri uri, DirectCredentials? credentials, ISourceGateResolver gates, CancellationToken ct,
            (long Offset, string Validator)? range = null)
        {
            // Expired signed links are renewed once from the stable address.
            for (var attempt = 0; ; attempt++)
            {
                var (response, final) = await FollowAsync(http, uri, credentials, gates, ct, range);
                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Gone && final != uri && attempt == 0)
                {
                    response.Dispose();
                    continue;
                }

                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    var retryAfter = Newznab.NewznabGate.ReadRetryAfter(response.Headers);
                    response.Dispose();
                    throw new DirectDownloadException(DirectDownloadFailure.RateLimited, "The source limits requests right now.") { RetryAfter = retryAfter > TimeSpan.Zero ? retryAfter : null };
                }

                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    response.Dispose();
                    throw new DirectDownloadException(DirectDownloadFailure.Unauthorized, "The source refused the request.");
                }

                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    response.Dispose();
                    throw new DirectDownloadException(DirectDownloadFailure.NotFound, "The source does not have the file.");
                }

                // A range the source cannot serve goes back to the caller, which starts the file over.
                if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && range is not null)
                {
                    return response;
                }

                if (!response.IsSuccessStatusCode)
                {
                    response.Dispose();
                    throw new DirectDownloadException(DirectDownloadFailure.Unavailable, "The source answered " + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture) + ".");
                }

                return response;
            }
        }

        public static async Task SaveAsync(HttpResponseMessage response, string destination, long? maximumBytes, CancellationToken ct, Func<long, IDisposable>? reserveWrite = null,
            Func<long, long?, Task>? progress = null, long offset = 0, long? total = null, string? resumeSource = null)
        {
            if (maximumBytes is null && reserveWrite is null)
            {
                throw new InvalidOperationException("An unlimited download requires a storage reservation before every write.");
            }

            if (maximumBytes is { } limit && offset + response.Content.Headers.ContentLength > limit)
            {
                throw new DirectDownloadException(DirectDownloadFailure.TooLarge, "The file is too large.");
            }

            // A web page is never the file: a check page goes to the browser, any other page fails the download.
            if (IsPageType(response.Content.Headers.ContentType?.MediaType))
            {
                var page = await ReadPageContentAsync(response, ct);
                throw IsGatePage(page)
                    ? new DirectDownloadException(DirectDownloadFailure.Gate, "The source returned a browser check instead of the file.")
                    : new DirectDownloadException(DirectDownloadFailure.NotAFile, "The source returned a web page instead of the file.");
            }

            if (offset == 0 && resumeSource is not null)
            {
                WriteResume(response, resumeSource, destination);
            }

            var size = total ?? response.Content.Headers.ContentLength;
            try
            {
                await using var source = await response.Content.ReadAsStreamAsync(ct);
                if (progress is not null) await progress(offset, size);
                var written = await CopyAsync(source, destination, maximumBytes, reserveWrite, ct, progress, response.Content.Headers.ContentLength, offset, size);
                if (size is { } expected && written != expected)
                {
                    throw new DirectDownloadException(DirectDownloadFailure.TimedOut, "The source stopped sending the file.");
                }
            }
            catch (Exception exception) when (exception is TaskCanceledException { InnerException: TimeoutException } or HttpIOException && !ct.IsCancellationRequested)
            {
                // The source stopped sending: the download ends instead of waiting.
                throw new DirectDownloadException(DirectDownloadFailure.TimedOut, "The source stopped sending the file.", exception);
            }

            // The file is whole: nothing is left to continue.
            File.Delete(ResumePath(destination));

            // Bytes under a file's type stay the source's file: the source checks them (Anna's Archive) or the import holds them for a person.
        }

        private static bool IsPageType(string? mediaType) =>
            string.Equals(mediaType, "text/html", StringComparison.OrdinalIgnoreCase) || string.Equals(mediaType, "application/xhtml+xml", StringComparison.OrdinalIgnoreCase);

        // The file is written in pieces; the limit and the reservation are the storage's rules.
        // A continued file is appended to; it must still hold exactly the bytes the source continues after.
        public static async Task<long> CopyAsync(Stream source, string destination, long? maximumBytes, Func<long, IDisposable>? reserveWrite, CancellationToken ct,
            Func<long, long?, Task>? progress = null, long? sizeBytes = null, long offset = 0, long? totalBytes = null)
        {
            await using var target = new FileStream(destination, offset > 0 ? FileMode.Append : FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            if (target.Length != offset)
            {
                throw new DirectDownloadException(DirectDownloadFailure.Unavailable, "The part file changed while the download was stopped.");
            }

            var reported = totalBytes ?? sizeBytes;
            var buffer = new byte[81920];
            using var reservation = new BlockReservation(reserveWrite, sizeBytes);
            var total = offset;
            var sampled = global::System.Diagnostics.Stopwatch.StartNew();
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                if (read > long.MaxValue - total || maximumBytes is { } maximum && read > maximum - total)
                {
                    throw new DirectDownloadException(DirectDownloadFailure.TooLarge, "The file is too large.");
                }

                await reservation.BeforeWriteAsync(read, target.FlushAsync, ct);
                await target.WriteAsync(buffer.AsMemory(0, read), ct);
                total += read;
                if (progress is not null && sampled.Elapsed >= TimeSpan.FromSeconds(1))
                {
                    await progress(total, reported);
                    sampled.Restart();
                }
            }
            await reservation.ReleaseAsync(target.FlushAsync, ct);
            if (progress is not null) await progress(total, reported);
            return total;
        }

        private static async Task<(HttpResponseMessage Response, Uri Final)> FollowAsync(HttpClient http, Uri uri, DirectCredentials? credentials, ISourceGateResolver gates, CancellationToken ct,
            (long Offset, string Validator)? range = null)
        {
            string? cookie = null;
            var resolved = false;
            for (var redirect = 0; ; redirect++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                if (credentials?.Covers(uri) == true)
                {
                    request.Headers.TryAddWithoutValidation("Authorization", credentials.Authorization);
                }

                if (cookie is not null)
                {
                    request.Headers.TryAddWithoutValidation("Cookie", cookie);
                }

                // The rest of the file, but only if it is still the same file; otherwise the source sends all of it.
                if (range is { } continued)
                {
                    request.Headers.Range = new RangeHeaderValue(continued.Offset, null);
                    request.Headers.TryAddWithoutValidation("If-Range", continued.Validator);
                }

                HttpResponseMessage response;
                try
                {
                    response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                }
                catch (Exception exception) when (exception is HttpRequestException || exception is TaskCanceledException && !ct.IsCancellationRequested)
                {
                    throw new DirectDownloadException(exception is TaskCanceledException ? DirectDownloadFailure.TimedOut : DirectDownloadFailure.Unavailable,
                        "The source could not be reached.", exception);
                }

                // Gates go to the resolver once; production resolvers never pass them.
                if (await ReadGateAsync(response, uri, ct) is { } gate)
                {
                    response.Dispose();
                    if (resolved || await gates.ResolveAsync(gate, ct) is not { } granted)
                    {
                        throw new DirectDownloadException(DirectDownloadFailure.Gate, "The source asks for a manual confirmation.");
                    }

                    cookie = granted;
                    resolved = true;
                    continue;
                }

                if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
                {
                    response.Dispose();
                    var next = location.IsAbsoluteUri ? location : new Uri(uri, location);
                    if (redirect >= MaximumRedirects || next.Scheme != Uri.UriSchemeHttps && next.Scheme != uri.Scheme)
                    {
                        throw new DirectDownloadException(DirectDownloadFailure.ForbiddenRedirect, "The source redirected too often or to an insecure address.");
                    }

                    // A cookie never follows to another host.
                    if (!string.Equals(next.Host, uri.Host, StringComparison.OrdinalIgnoreCase))
                    {
                        cookie = null;
                    }

                    uri = next;
                    continue;
                }

                return (response, uri);
            }
        }

        public static async Task<string> ReadPageContentAsync(HttpResponseMessage response, CancellationToken ct)
        {
            if (response.Content.Headers.ContentLength > MaximumPageBytes)
            {
                throw new DirectDownloadException(DirectDownloadFailure.TooLarge, "The source page is too large.");
            }

            try
            {
                await response.Content.LoadIntoBufferAsync(MaximumPageBytes, ct);
            }
            catch (HttpRequestException exception)
            {
                throw new DirectDownloadException(DirectDownloadFailure.TooLarge, "The source page is too large.", exception);
            }

            return await response.Content.ReadAsStringAsync(ct);
        }

        private static bool IsGatePage(string page) =>
            GateMarkers.Any(marker => page.Contains(marker, StringComparison.OrdinalIgnoreCase))
            || page.Contains("<title>Just a moment", StringComparison.OrdinalIgnoreCase)
            || page.Contains("<title>DDoS-Guard", StringComparison.OrdinalIgnoreCase);

        private static async Task<SourceGate?> ReadGateAsync(HttpResponseMessage response, Uri uri, CancellationToken ct)
        {
            // Challenges announce themselves by header or by a recognizable page.
            var status = (int)response.StatusCode;
            if (status is not (401 or 403 or 429 or 503))
            {
                return null;
            }

            var token = response.Headers.TryGetValues("X-Challenge-Token", out var tokens) ? tokens.FirstOrDefault() : null;
            if (response.Headers.TryGetValues("cf-mitigated", out var mitigated) && mitigated.Contains("challenge", StringComparer.OrdinalIgnoreCase) || token is not null)
            {
                return new SourceGate(uri, status, token);
            }

            if (response.Content.Headers.ContentType?.MediaType != "text/html")
            {
                return null;
            }

            var page = await ReadPageContentAsync(response, ct);
            return IsGatePage(page) ? new SourceGate(uri, status, null) : null;
        }
    }

    // The note beside a part file: the address it came from, the validator the source gave and the size of the whole file.
    internal sealed record DirectResume(string Source, string Validator, long Total);

    internal sealed class NoSourceGateResolver : ISourceGateResolver
    {
        public Task<string?> ResolveAsync(SourceGate gate, CancellationToken ct) => Task.FromResult<string?>(null);
    }
}
