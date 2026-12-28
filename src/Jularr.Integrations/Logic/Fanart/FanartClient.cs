using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Jularr.Integrations.Logic.Fanart
{
    // An artist picture at fanart.tv and the artist's page there; fanart.tv's answer names no author or licence.
    internal sealed record FanartPicture(string Url, string PageUrl);

    // A refused key is the owner's to fix; anything else is asked again later.
    internal enum FanartFailure
    {
        KeyRefused,
        Unavailable
    }

    internal sealed class FanartException(FanartFailure failure, Exception? innerException = null) : Exception("fanart.tv could not be read.", innerException)
    {
        public FanartFailure Failure { get; } = failure;
    }

    // The artist thumbnail fanart.tv (API v3.2) holds for a MusicBrainz artist. The key travels in a header and never in the address, which gets logged.
    internal sealed class FanartClient(HttpClient http)
    {
        // Null when fanart.tv has no picture of the artist that can be used.
        public async Task<FanartPicture?> ReadArtistPictureAsync(string key, string artistId, CancellationToken ct)
        {
            try
            {
                var id = Uri.EscapeDataString(artistId);
                using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("music/" + id, UriKind.Relative));
                request.Headers.Add("api-key", key);
                using var response = await http.SendAsync(request, ct);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return null;
                }

                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    throw new FanartException(FanartFailure.KeyRefused);
                }

                if (response.StatusCode != HttpStatusCode.OK)
                {
                    throw new FanartException(FanartFailure.Unavailable);
                }

                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                return Best(document.RootElement) is { } url ? new FanartPicture(url, "https://fanart.tv/artist/" + id + "/") : null;
            }
            catch (FormatException exception)
            {
                // A key that no header can carry.
                throw new FanartException(FanartFailure.KeyRefused, exception);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException || exception is TaskCanceledException && !ct.IsCancellationRequested)
            {
                throw new FanartException(FanartFailure.Unavailable, exception);
            }
        }

        // Pictures without a language come first (no lettering in a foreign language), then the most liked.
        private static string? Best(JsonElement root) =>
            root.ValueKind == JsonValueKind.Object && root.TryGetProperty("artistthumb", out var images) && images.ValueKind == JsonValueKind.Array
                ? images.EnumerateArray()
                    .Where(image => IsPictureAddress(Address(image)))
                    .OrderByDescending(image => Text(image, "lang") is null or "00")
                    .ThenByDescending(Likes)
                    .Select(Address)
                    .FirstOrDefault()
                : null;

        // fanart.tv writes the number as text; a number is read as well.
        private static int Likes(JsonElement image) =>
            image.TryGetProperty("likes", out var likes) && likes.ValueKind == JsonValueKind.Number
                ? likes.TryGetInt32(out var number) ? number : 0
                : int.TryParse(Text(image, "likes"), NumberStyles.None, CultureInfo.InvariantCulture, out var written) ? written : 0;

        // An address written without TLS is asked for with it.
        private static string? Address(JsonElement image) =>
            Text(image, "url") is { } url && url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "https://" + url["http://".Length..] : Text(image, "url");

        private static bool IsPictureAddress(string? url) =>
            url is { Length: <= 500 } && Uri.TryCreate(url, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps && address.UserInfo.Length == 0
            && address.Host == "assets.fanart.tv";

        private static string? Text(JsonElement element, string property) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String && value.GetString()!.Trim() is { Length: > 0 } text
                ? text
                : null;
    }
}
