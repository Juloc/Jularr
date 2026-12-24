using System.Globalization;
using System.Net;
using System.Text.Json;
using Jularr.Integrations.Data.Apple;
using Jularr.Integrations.Logic.Common;

namespace Jularr.Integrations.Logic.Apple
{
    // Apple's public search (itunes.apple.com): keyless. Only names, dates and the description are taken: covers, samples and links Apple allows only to promote its shop.
    internal sealed class AppleBooksClient(HttpClient http, RequestPace<AppleBooksClient>? pace = null)
    {
        // Apple allows about twenty requests a minute.
        public static readonly TimeSpan DefaultSpacing = TimeSpan.FromSeconds(4);
        public static readonly Uri Address = new("https://itunes.apple.com/");
        private const int Limit = 200;
        private const int MaximumBytes = 8 * 1024 * 1024;
        private static readonly string[] Stores = ["DE", "US"];
        private readonly RequestPace<AppleBooksClient> _pace = pace ?? new(DefaultSpacing);

        // The audiobooks the German and the American store list for this author's name; a title can come from both.
        public async Task<AppleAudiobooksRead> ReadAuthorAsync(string author, CancellationToken ct)
        {
            var found = new List<AppleAudiobook>();
            var isTruncated = false;
            foreach (var store in Stores)
            {
                var (audiobooks, count) = await GetAsync(author, store, ct);
                found.AddRange(audiobooks);
                isTruncated |= count >= Limit;
            }

            return new AppleAudiobooksRead(found, isTruncated);
        }

        private async Task<(IReadOnlyList<AppleAudiobook> Audiobooks, int Count)> GetAsync(string author, string store, CancellationToken ct)
        {
            var address = new Uri(http.BaseAddress ?? Address, "search?term=" + Uri.EscapeDataString(author) + "&media=audiobook&attribute=authorTerm&limit="
                + Limit.ToString(CultureInfo.InvariantCulture) + "&country=" + store);
            if (address.Scheme != Uri.UriSchemeHttps || address.Host != Address.Host)
            {
                throw new AppleBooksException(AppleBooksFailure.Unavailable, "Only Apple's own https address is asked.");
            }

            // One request at a time, the spacing after the last one ended.
            await _pace.Gate.WaitAsync(ct);
            try
            {
                await _pace.WaitForTurnAsync(ct);
                using var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!response.IsSuccessStatusCode)
                {
                    // A request Apple cannot answer is this author's; everything else (limit, refusal, outage) is Apple's.
                    throw new AppleBooksException(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound
                        ? AppleBooksFailure.InvalidResponse : AppleBooksFailure.Unavailable, "Apple's search failed.");
                }

                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var bytes = new MemoryStream();
                var buffer = new byte[81920];
                int read;
                while ((read = await stream.ReadAsync(buffer, ct)) > 0)
                {
                    if (bytes.Length + read > MaximumBytes)
                    {
                        throw new AppleBooksException(AppleBooksFailure.InvalidResponse, "Apple's answer is too large.");
                    }

                    bytes.Write(buffer, 0, read);
                }

                bytes.Position = 0;
                using var document = JsonDocument.Parse(bytes);
                if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
                {
                    throw new AppleBooksException(AppleBooksFailure.InvalidResponse, "Apple returned no result.");
                }

                var audiobooks = new List<AppleAudiobook>();
                foreach (var item in results.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object))
                {
                    if (Id(item) is { } id && Text(item, "collectionName") is { } title && Text(item, "artistName") is { } artist)
                    {
                        audiobooks.Add(new AppleAudiobook(id, title, artist, Text(item, "releaseDate"), Text(item, "description")));
                    }
                }

                return (audiobooks, results.GetArrayLength());
            }
            catch (JsonException exception)
            {
                throw new AppleBooksException(AppleBooksFailure.InvalidResponse, "Apple returned invalid JSON.", exception);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException || exception is TaskCanceledException && !ct.IsCancellationRequested)
            {
                throw new AppleBooksException(AppleBooksFailure.Unavailable, "Apple could not be reached.", exception);
            }
            finally
            {
                _pace.MarkNow();
                _pace.Gate.Release();
            }
        }

        private static long? Id(JsonElement item) =>
            !item.TryGetProperty("collectionId", out var value) ? null
            : value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number
            : value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed
            : null;

        private static string? Text(JsonElement item, string name) =>
            item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString() : null;
    }
}
