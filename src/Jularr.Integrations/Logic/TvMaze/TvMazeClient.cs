using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jularr.Integrations.Data.TvMaze;
using Jularr.Integrations.Logic.Common;

namespace Jularr.Integrations.Logic.TvMaze
{
    internal enum TvMazeFailure
    {
        RateLimited,
        Unavailable,
        InvalidResponse
    }

    internal sealed class TvMazeException(TvMazeFailure failure, string message, Exception? inner = null) : Exception(message, inner)
    {
        public TvMazeFailure Failure { get; } = failure;
    }

    // TVmaze's keyless public API (data CC BY-SA 4.0, https://www.tvmaze.com/api): which show a TheTVDB or IMDb id is, and when its episodes are broadcast. Only those ids are sent.
    internal sealed partial class TvMazeClient(HttpClient http, RequestPace<TvMazeClient>? pace = null)
    {
        // TVmaze allows at least 20 calls in 10 seconds.
        public static readonly TimeSpan DefaultSpacing = TimeSpan.FromMilliseconds(600);

        // How long a 429 is waited out when TVmaze names no time, and the longest it is believed.
        private static readonly TimeSpan Pause = TimeSpan.FromSeconds(10);
        private readonly RequestPace<TvMazeClient> _pace = pace ?? new(DefaultSpacing);

        // TVmaze's id of the show with this TheTVDB id, else with this IMDb id; null when it knows neither.
        public async Task<int?> FindShowAsync(int? tvdbId, string? imdbId, CancellationToken ct)
        {
            if (tvdbId is > 0 && await LookupAsync("lookup/shows?thetvdb=" + tvdbId.Value.ToString(CultureInfo.InvariantCulture), ct) is { } show)
            {
                return show;
            }

            return imdbId is not null && ImdbId().IsMatch(imdbId) ? await LookupAsync("lookup/shows?imdb=" + imdbId, ct) : null;
        }

        // The show's regular episodes that have a broadcast moment; null when TVmaze no longer has the show. An episode without an "airtime" has no moment:
        // its "airstamp" is then only a placeholder for the day.
        public async Task<IReadOnlyList<TvMazeAirTime>?> ReadEpisodesAsync(int showId, CancellationToken ct)
        {
            using var response = await SendAsync("shows/" + showId.ToString(CultureInfo.InvariantCulture) + "/episodes", ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            using var document = await ReadAsync(response, ct);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new TvMazeException(TvMazeFailure.InvalidResponse, "TVmaze did not answer with episodes.");
            }

            var times = new List<TvMazeAirTime>();
            foreach (var episode in document.RootElement.EnumerateArray())
            {
                if (episode.ValueKind == JsonValueKind.Object && Number(episode, "season") is { } season && Number(episode, "number") is { } number
                    && Text(episode, "airtime") is not null
                    && DateOnly.TryParseExact(Text(episode, "airdate"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                    && DateTimeOffset.TryParse(Text(episode, "airstamp"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var moment))
                {
                    times.Add(new TvMazeAirTime(season, number, day, moment.ToUniversalTime()));
                }
            }

            return times;
        }

        // A lookup answers with a redirect to the show; only the number in it is used, the address is never followed.
        private async Task<int?> LookupAsync(string path, CancellationToken ct)
        {
            using var response = await SendAsync(path, ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found
                && response.Headers.Location is { } location && ShowPath().Match(location.OriginalString) is { Success: true } match
                && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var redirected) && redirected > 0)
            {
                return redirected;
            }

            using var document = await ReadAsync(response, ct);
            return document.RootElement.ValueKind == JsonValueKind.Object && Number(document.RootElement, "id") is { } id
                ? id
                : throw new TvMazeException(TvMazeFailure.InvalidResponse, "TVmaze did not name a show.");
        }

        // One request at a time, spaced; a 429 is waited out once while every other caller waits too.
        private async Task<HttpResponseMessage> SendAsync(string path, CancellationToken ct)
        {
            await _pace.Gate.WaitAsync(ct);
            try
            {
                for (var attempt = 0; ; attempt++)
                {
                    await _pace.WaitForTurnAsync(ct);
                    var response = await http.GetAsync(path, ct);
                    if (response.StatusCode != HttpStatusCode.TooManyRequests)
                    {
                        return response;
                    }

                    var delay = response.Headers.RetryAfter?.Delta ?? Pause;
                    response.Dispose();
                    if (attempt > 0)
                    {
                        throw new TvMazeException(TvMazeFailure.RateLimited, "TVmaze limits requests.");
                    }

                    await Task.Delay(delay > Pause ? Pause : delay, ct);
                }
            }
            catch (Exception exception) when (exception is HttpRequestException || exception is TaskCanceledException && !ct.IsCancellationRequested)
            {
                throw new TvMazeException(TvMazeFailure.Unavailable, "TVmaze could not be reached.", exception);
            }
            finally
            {
                _pace.Gate.Release();
            }
        }

        private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response, CancellationToken ct)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new TvMazeException(TvMazeFailure.Unavailable, "TVmaze failed.");
            }

            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            }
            catch (JsonException exception)
            {
                throw new TvMazeException(TvMazeFailure.InvalidResponse, "TVmaze returned invalid JSON.", exception);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException || exception is TaskCanceledException && !ct.IsCancellationRequested)
            {
                throw new TvMazeException(TvMazeFailure.Unavailable, "TVmaze stopped answering.", exception);
            }
        }

        private static int? Number(JsonElement element, string property) =>
            element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number > 0 ? number : null;

        private static string? Text(JsonElement element, string property) =>
            element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

        [GeneratedRegex(@"^tt\d{5,10}$")]
        private static partial Regex ImdbId();

        [GeneratedRegex(@"/shows/(\d{1,10})$")]
        private static partial Regex ShowPath();
    }
}
