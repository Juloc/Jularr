using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Jularr.Integrations.Data.MyDubList;

namespace Jularr.Integrations.Logic.MyDubList
{
    // MyDubList's German dub list (Joelis57/MyDubList, data CC BY 4.0): conditional downloads of the list of MyAnimeList ids with a German dub that at
    // least two sources (or MyDubList's curation) confirm, and of MyDubList's MyAnimeList-to-AniList mapping. Only the AniList side is kept.
    internal sealed class MyDubListClient(HttpClient http)
    {
        internal const string ListFile = "confidence/normal/dubbed_german.json";
        internal const string MappingFile = "mappings/mappings_anilist.jsonl";
        private const int MaximumBytes = 32 * 1024 * 1024;

        // Null while both files still have these ETags.
        public async Task<MyDubListRelease?> ReadAsync(string? listETag, string? mappingETag, CancellationToken ct)
        {
            var list = await DownloadAsync(ListFile, listETag, ct);
            var mapping = await DownloadAsync(MappingFile, mappingETag, ct);
            if (list.Body is null && mapping.Body is null)
            {
                return null;
            }

            // One file changed: the other one is needed whole as well.
            list = list.Body is null ? await DownloadAsync(ListFile, null, ct) : list;
            mapping = mapping.Body is null ? await DownloadAsync(MappingFile, null, ct) : mapping;
            return new MyDubListRelease(list.ETag, mapping.ETag, Parse(list.Body!, mapping.Body!));
        }

        // The AniList entries whose MyAnimeList id the list names; a list or mapping that names none is refused.
        internal static IReadOnlyList<int> Parse(byte[] list, byte[] mapping)
        {
            using var document = JsonDocument.Parse(list, new JsonDocumentOptions { MaxDepth = 4 });
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("dubbed", out var dubbed) || dubbed.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("The dub list has an unknown format.");
            }

            var malIds = dubbed.EnumerateArray().Where(id => id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var value) && value > 0).Select(id => id.GetInt32()).ToHashSet();
            var aniListIds = new HashSet<int>();
            foreach (var line in Encoding.UTF8.GetString(mapping).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                using var row = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 2 });
                if (row.RootElement.ValueKind == JsonValueKind.Object && Id(row.RootElement, "mal_id") is { } mal && malIds.Contains(mal) && Id(row.RootElement, "anilist_id") is { } aniList)
                {
                    aniListIds.Add(aniList);
                }
            }

            return aniListIds.Count > 0 ? [.. aniListIds.Order()] : throw new InvalidDataException("The dub list names no AniList entry.");
        }

        private static int? Id(JsonElement row, string name) =>
            row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var id) && id > 0 ? id : null;

        // The file and its ETag; no body while it still has the given ETag.
        private async Task<(byte[]? Body, string? ETag)> DownloadAsync(string file, string? etag, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, file);
            if (etag is not null && EntityTagHeaderValue.TryParse(etag, out var tag))
            {
                request.Headers.IfNoneMatch.Add(tag);
            }

            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                return (null, etag);
            }

            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaximumBytes)
            {
                throw new InvalidDataException("The dub list is too large.");
            }

            await using var input = await response.Content.ReadAsStreamAsync(ct);
            using var buffered = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await input.ReadAsync(buffer, ct)) > 0)
            {
                if (buffered.Length + read > MaximumBytes)
                {
                    throw new InvalidDataException("The dub list is too large.");
                }

                buffered.Write(buffer, 0, read);
            }

            return (buffered.ToArray(), response.Headers.ETag?.ToString());
        }
    }
}
