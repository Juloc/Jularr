using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jularr.Integrations.Logic.Wikimedia
{
    // A free picture as Wikimedia Commons names it, with what a page has to show beside it.
    internal sealed record WikimediaPicture(string Url, string? PageUrl, string? Author, string? License, string? LicenseUrl);

    internal sealed class WikimediaException(string message, Exception? innerException = null) : Exception(message, innerException);

    // The image of a Wikidata entry (property P18), from Wikimedia Commons.
    internal sealed partial class WikimediaClient(HttpClient http)
    {
        // Wide enough for every width the pages ask for.
        private const int Width = 1280;

        [GeneratedRegex("<[^>]*>")]
        private static partial Regex Markup();

        [GeneratedRegex(@"\s+")]
        private static partial Regex Space();

        // Null when the entry names no image that can be used.
        public async Task<WikimediaPicture?> ReadPictureAsync(string entityId, CancellationToken ct)
        {
            string? file;
            using (var claims = await GetAsync("https://www.wikidata.org/w/api.php?action=wbgetclaims&format=json&property=P18&entity=" + Uri.EscapeDataString(entityId), ct))
            {
                file = claims.RootElement.TryGetProperty("claims", out var all) && all.ValueKind == JsonValueKind.Object && all.TryGetProperty("P18", out var images)
                    && images.ValueKind == JsonValueKind.Array
                    ? images.EnumerateArray().Where(claim => Text(claim, "rank") != "deprecated").OrderByDescending(claim => Text(claim, "rank") == "preferred")
                        .Select(claim => claim.TryGetProperty("mainsnak", out var snak) && snak.TryGetProperty("datavalue", out var value) ? Text(value, "value") : null)
                        .FirstOrDefault(name => name is not null)
                    : null;
            }

            if (file is null)
            {
                return null;
            }

            using var info = await GetAsync("https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2&prop=imageinfo&iiprop=url%7Cextmetadata&iiurlwidth="
                + Width + "&titles=" + Uri.EscapeDataString("File:" + file), ct);
            if (!info.RootElement.TryGetProperty("query", out var query) || !query.TryGetProperty("pages", out var pages) || pages.ValueKind != JsonValueKind.Array
                || pages.GetArrayLength() == 0 || !pages[0].TryGetProperty("imageinfo", out var entries) || entries.ValueKind != JsonValueKind.Array || entries.GetArrayLength() == 0)
            {
                return null;
            }

            var image = entries[0];
            // Commons adds tracking words behind the address; they are cut off.
            var url = (Text(image, "thumburl") ?? Text(image, "url"))?.Split('?')[0];
            if (url is not { Length: <= 500 } || !Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps
                || address.Host is not ("upload.wikimedia.org" or "thumb.wikimedia.org"))
            {
                return null;
            }

            var metadata = image.TryGetProperty("extmetadata", out var extra) && extra.ValueKind == JsonValueKind.Object ? extra : default;
            var page = Address(Text(image, "descriptionurl"));
            return new WikimediaPicture(url, page?.StartsWith("https://", StringComparison.Ordinal) == true ? page : null, Plain(metadata, "Artist", 300), Plain(metadata, "LicenseShortName", 100),
                Address(Plain(metadata, "LicenseUrl", 500)));
        }

        private static string? Address(string? value) =>
            value is { Length: <= 500 } && (value.StartsWith("https://", StringComparison.Ordinal) || value.StartsWith("http://", StringComparison.Ordinal)) ? value : null;

        // Commons writes its credits as HTML.
        private static string? Plain(JsonElement metadata, string name, int length)
        {
            if (metadata.ValueKind != JsonValueKind.Object || !metadata.TryGetProperty(name, out var entry) || Text(entry, "value") is not { } value)
            {
                return null;
            }

            var text = Space().Replace(WebUtility.HtmlDecode(Markup().Replace(value, " ")), " ").Trim();
            return text.Length == 0 ? null : text.Length <= length ? text : text[..length];
        }

        private async Task<JsonDocument> GetAsync(string address, CancellationToken ct)
        {
            try
            {
                using var response = await http.GetAsync(new Uri(address), ct);
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException || exception is TaskCanceledException && !ct.IsCancellationRequested)
            {
                throw new WikimediaException("Wikimedia could not be read.", exception);
            }
        }

        private static string? Text(JsonElement element, string property) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String && value.GetString()!.Trim() is { Length: > 0 } text
                ? text
                : null;
    }
}
