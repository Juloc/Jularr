using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jularr.Integrations.Data.Common;
using Jularr.Integrations.Data.MusicBrainz;
using Jularr.Integrations.Logic.Common;

namespace Jularr.Integrations.Logic.MusicBrainz
{
    // MusicBrainz: keyless album metadata; the service allows one request per second per application.
    internal sealed partial class MusicBrainzClient(HttpClient http, RequestPace<MusicBrainzClient>? pace = null)
    {
        public static readonly TimeSpan DefaultSpacing = TimeSpan.FromMilliseconds(1100);
        private readonly RequestPace<MusicBrainzClient> _pace = pace ?? new(DefaultSpacing);

        [GeneratedRegex("^Q[1-9][0-9]{0,11}$")]
        private static partial Regex WikidataEntity();

        [GeneratedRegex("^[0-9]{4}(-[0-9]{2}){0,2}$")]
        private static partial Regex ReleaseDate();

        [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
        private static partial Regex Mbid();

        // Search words are plain words, never query syntax.
        [GeneratedRegex(@"[+\-&|!(){}\[\]^""~*?:\\/]")]
        private static partial Regex LuceneSpecial();

        public static string CoverUrl(string releaseGroupId) => "https://coverartarchive.org/release-group/" + releaseGroupId + "/front-500";

        public async Task<IReadOnlyList<MusicBrainzAlbum>> SearchAsync(string query, CancellationToken ct)
        {
            using var document = await GetAsync("release-group?fmt=json&limit=20&query=" + Uri.EscapeDataString(LuceneSpecial().Replace(query, @"\$0")), ct);
            return document.RootElement.TryGetProperty("release-groups", out var groups) && groups.ValueKind == JsonValueKind.Array
                ? [.. groups.EnumerateArray().Select(ReadAlbum).OfType<MusicBrainzAlbum>()]
                : [];
        }

        // A page of albums carrying every one of the tags, first released within the years; MusicBrainz orders them by how well they match.
        public async Task<IReadOnlyList<MusicBrainzAlbum>> DiscoverAsync(IReadOnlyList<string> tags, int? yearFrom, int? yearTo, int page, CancellationToken ct, IReadOnlyList<string>? excludedTags = null)
        {
            static string Tag(string tag) => "tag:\"" + LuceneSpecial().Replace(tag, @"\$0") + "\"";
            var terms = new List<string> { "primarytype:album" };
            terms.AddRange(tags.Select(Tag));
            terms.AddRange((excludedTags ?? []).Select(tag => "NOT " + Tag(tag)));
            if (yearFrom is not null || yearTo is not null)
            {
                var from = yearFrom is { } low ? Math.Clamp(low, 1800, 2200).ToString(CultureInfo.InvariantCulture) : "*";
                var to = yearTo is { } high ? Math.Clamp(high, 1800, 2200).ToString(CultureInfo.InvariantCulture) + "-12-31" : "*";
                terms.Add("firstreleasedate:[" + from + " TO " + to + "]");
            }

            var offset = (Math.Max(1, page) - 1) * PageSize;
            using var document = await GetAsync("release-group?fmt=json&limit=" + PageSize.ToString(CultureInfo.InvariantCulture) + "&offset=" + offset.ToString(CultureInfo.InvariantCulture)
                + "&query=" + Uri.EscapeDataString(string.Join(" AND ", terms)), ct);
            return document.RootElement.TryGetProperty("release-groups", out var groups) && groups.ValueKind == JsonValueKind.Array
                ? [.. groups.EnumerateArray().Select(ReadAlbum).OfType<MusicBrainzAlbum>()]
                : [];
        }

        public const int PageSize = 20;

        // Albums first released between the two days, a page at a time.
        public async Task<IReadOnlyList<MusicBrainzAlbum>> ReadNewAlbumsAsync(DateOnly from, DateOnly to, int page, CancellationToken ct)
        {
            var query = "primarytype:album AND status:official AND firstreleasedate:[" + from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " TO "
                + to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "]";
            var offset = (Math.Max(1, page) - 1) * PageSize;
            using var document = await GetAsync("release-group?fmt=json&limit=" + PageSize.ToString(CultureInfo.InvariantCulture) + "&offset=" + offset.ToString(CultureInfo.InvariantCulture)
                + "&query=" + Uri.EscapeDataString(query), ct);
            return document.RootElement.TryGetProperty("release-groups", out var groups) && groups.ValueKind == JsonValueKind.Array
                ? [.. groups.EnumerateArray().Select(ReadAlbum).OfType<MusicBrainzAlbum>()]
                : [];
        }

        // The albums ListenBrainz's listeners played most this month, a page at a time; ListenBrainz shares MusicBrainz's ids.
        public async Task<IReadOnlyList<MusicBrainzAlbum>> ReadPopularAlbumsAsync(int page, CancellationToken ct)
        {
            var offset = (Math.Max(1, page) - 1) * PageSize;
            using var document = await GetAsync(new Uri("https://api.listenbrainz.org/1/stats/sitewide/release-groups?range=month&count=" + PageSize.ToString(CultureInfo.InvariantCulture)
                + "&offset=" + offset.ToString(CultureInfo.InvariantCulture)), ct);
            if (!document.RootElement.TryGetProperty("payload", out var payload) || !payload.TryGetProperty("release_groups", out var groups) || groups.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return [.. groups.EnumerateArray().Select(group => Text(group, "release_group_mbid") is { } id && Mbid().IsMatch(id) && Text(group, "release_group_name") is { } title
                ? new MusicBrainzAlbum(id, Limit(title, 500), Limit(Text(group, "artist_name") ?? "", 500), null, "Album")
                : null).OfType<MusicBrainzAlbum>()];
        }

        public async Task<MusicBrainzArtist> ReadArtistAsync(string artistId, CancellationToken ct)
        {
            using var artist = await GetAsync("artist/" + Valid(artistId) + "?fmt=json&inc=url-rels", ct);
            var wikidata = artist.RootElement.TryGetProperty("relations", out var relations) && relations.ValueKind == JsonValueKind.Array
                ? relations.EnumerateArray()
                    .Where(relation => Text(relation, "type") == "wikidata" && relation.TryGetProperty("url", out _))
                    .Select(relation => Text(relation.GetProperty("url"), "resource")?.Split('/')[^1])
                    .FirstOrDefault(id => id is not null && WikidataEntity().IsMatch(id))
                : null;
            return new MusicBrainzArtist(Text(artist.RootElement, "type"), wikidata);
        }

        // Every release group of an artist, a page of a hundred at a time, at most ten pages; groups that only hold bootlegs are left out.
        public async Task<IReadOnlyList<MusicBrainzAlbum>> ReadDiscographyAsync(string artistId, CancellationToken ct)
        {
            var albums = new List<MusicBrainzAlbum>();
            var offset = 0;
            for (var page = 0; page < DiscographyPages; page++)
            {
                using var document = await GetAsync("release-group?fmt=json&limit=100&release-group-status=website-default&artist=" + Valid(artistId)
                    + "&offset=" + offset.ToString(CultureInfo.InvariantCulture), ct);
                if (!document.RootElement.TryGetProperty("release-groups", out var groups) || groups.ValueKind != JsonValueKind.Array || groups.GetArrayLength() == 0)
                {
                    break;
                }

                albums.AddRange(groups.EnumerateArray().Select(ReadAlbum).OfType<MusicBrainzAlbum>());
                offset += groups.GetArrayLength();
                if (document.RootElement.TryGetProperty("release-group-count", out var count) && count.TryGetInt32(out var total) && offset >= total)
                {
                    break;
                }
            }

            return albums;
        }

        private const int DiscographyPages = 10;

        private const string SeriesType = "Release group series";
        private const int SeriesMatches = 25;
        private const int SeriesEntries = 5000;

        // Series of release groups whose name matches, as MusicBrainz orders them. Several carry nearly the same name, so the disambiguation is kept.
        public async Task<IReadOnlyList<MusicBrainzSeriesMatch>> SearchSeriesAsync(string query, CancellationToken ct)
        {
            var words = "(" + LuceneSpecial().Replace(query, @"\$0") + ") AND type:\"" + SeriesType + "\"";
            using var document = await GetAsync("series?fmt=json&limit=" + SeriesMatches.ToString(CultureInfo.InvariantCulture) + "&query=" + Uri.EscapeDataString(words), ct);
            return document.RootElement.TryGetProperty("series", out var list) && list.ValueKind == JsonValueKind.Array
                ? [.. list.EnumerateArray()
                    .Where(series => Text(series, "type") == SeriesType)
                    .Select(series => Text(series, "id") is { } id && Mbid().IsMatch(id) && Text(series, "name") is { } name
                        ? new MusicBrainzSeriesMatch(id, Limit(name, 500), Text(series, "disambiguation") is { } about ? Limit(about, 500) : null)
                        : null)
                    .OfType<MusicBrainzSeriesMatch>()
                    .Take(SeriesMatches)]
                : [];
        }

        // One series with its release groups. Anything else that carries this id (a series of works, a tour) is not found.
        public async Task<MusicBrainzSeries> ReadSeriesAsync(string seriesId, CancellationToken ct)
        {
            using var document = await GetAsync("series/" + Valid(seriesId) + "?fmt=json&inc=release-group-rels", ct);
            var root = document.RootElement;
            if (Text(root, "type") != SeriesType)
            {
                throw new MusicBrainzException(MusicBrainzFailure.NotFound, "This is no series of release groups.");
            }

            if (Text(root, "name") is not { } name || !root.TryGetProperty("relations", out var relations) || relations.ValueKind != JsonValueKind.Array)
            {
                throw new MusicBrainzException(MusicBrainzFailure.InvalidResponse, "MusicBrainz returned a series without a name or entries.");
            }

            return new MusicBrainzSeries(seriesId, Limit(name, 500), [.. relations.EnumerateArray().Select(ReadSeriesEntry).OfType<MusicBrainzSeriesEntry>()
                .DistinctBy(entry => entry.ReleaseGroupId).Take(SeriesEntries)]);
        }

        private static MusicBrainzSeriesEntry? ReadSeriesEntry(JsonElement relation)
        {
            if (relation.ValueKind != JsonValueKind.Object || !relation.TryGetProperty("release_group", out var group) || ReadAlbum(group) is not { } album)
            {
                return null;
            }

            var number = relation.TryGetProperty("attribute-values", out var values) ? Text(values, "number") : null;
            return new MusicBrainzSeriesEntry(album.Id, number is null ? null : Limit(number, 50), album.Title, album.FirstReleaseDate, album.SecondaryTypes ?? []);
        }

        private static string Valid(string id) => Mbid().IsMatch(id) ? id : throw new MusicBrainzException(MusicBrainzFailure.NotFound, "Invalid MusicBrainz id.");

        public async Task<MusicBrainzAlbumDetails> ReadAsync(string releaseGroupId, CancellationToken ct, string? releaseId = null)
        {
            if (!Mbid().IsMatch(releaseGroupId))
            {
                throw new MusicBrainzException(MusicBrainzFailure.NotFound, "Invalid MusicBrainz id.");
            }

            using var group = await GetAsync("release-group/" + releaseGroupId + "?fmt=json&inc=artist-credits+genres", ct);
            var album = ReadAlbum(group.RootElement) ?? throw new MusicBrainzException(MusicBrainzFailure.InvalidResponse, "MusicBrainz returned an album without a title.");

            // The edition asked for names the tracks, else the earliest official one; equal dates fall back to the id.
            var editionId = releaseId is null ? null : Valid(releaseId);
            if (editionId is null)
            {
                using var releases = await GetAsync("release?fmt=json&limit=100&status=official&release-group=" + releaseGroupId, ct);
                editionId = releases.RootElement.TryGetProperty("releases", out var list) && list.ValueKind == JsonValueKind.Array
                    ? list.EnumerateArray().Where(release => Text(release, "id") is { } id && Mbid().IsMatch(id))
                        .OrderBy(release => Text(release, "date") ?? "9999", StringComparer.Ordinal).ThenBy(release => Text(release, "id"), StringComparer.Ordinal)
                        .Select(release => Text(release, "id")).FirstOrDefault()
                    : null;
            }

            if (editionId is null)
            {
                return new MusicBrainzAlbumDetails(album, []);
            }

            using var edition = await GetAsync("release/" + editionId + "?fmt=json&inc=recordings+media+artist-credits+release-groups", ct);
            var tracks = ReadTracks(edition.RootElement, album.People);

            return new MusicBrainzAlbumDetails(album, tracks)
            {
                ReleaseId = editionId,
                ReleaseGroupId = edition.RootElement.TryGetProperty("release-group", out var owner) ? Text(owner, "id") : null
            };
        }

        // Every official release of the group with its songs, a page at a time; MusicBrainz shortens a page whose releases hold many songs.
        public async Task<IReadOnlyList<MusicBrainzEdition>> ReadEditionsAsync(string releaseGroupId, CancellationToken ct)
        {
            var editions = new List<MusicBrainzEdition>();
            var offset = 0;
            for (var page = 0; page < EditionPages; page++)
            {
                using var document = await GetAsync("release?fmt=json&limit=100&status=official&inc=recordings+media&release-group=" + Valid(releaseGroupId)
                    + "&offset=" + offset.ToString(CultureInfo.InvariantCulture), ct);
                if (!document.RootElement.TryGetProperty("releases", out var list) || list.ValueKind != JsonValueKind.Array)
                {
                    throw new MusicBrainzException(MusicBrainzFailure.InvalidResponse, "MusicBrainz returned no list of releases.");
                }

                foreach (var release in list.EnumerateArray())
                {
                    if (Text(release, "id") is not { } id || !Mbid().IsMatch(id))
                    {
                        continue;
                    }

                    var date = Text(release, "date");
                    editions.Add(new MusicBrainzEdition(id, Limit(Text(release, "title") ?? "", 500), Text(release, "disambiguation"), Format(release), Text(release, "country"),
                        date is not null && ReleaseDate().IsMatch(date) ? date : null, ReadTracks(release, [])));
                }

                offset += list.GetArrayLength();
                if (list.GetArrayLength() == 0 || !document.RootElement.TryGetProperty("release-count", out var count) || !count.TryGetInt32(out var total) || offset >= total)
                {
                    break;
                }
            }

            return editions;
        }

        private const int EditionPages = 20;

        private static string? Format(JsonElement release)
        {
            if (!release.TryGetProperty("media", out var media) || media.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var formats = media.EnumerateArray().Select(medium => Text(medium, "format")).OfType<string>().GroupBy(format => format)
                .Select(group => group.Count() > 1 ? group.Count().ToString(CultureInfo.InvariantCulture) + "x " + group.Key : group.Key);
            return string.Join(" + ", formats) is { Length: > 0 } text ? text : null;
        }

        // The songs of a release, numbered through its discs; a track's own artists where they differ from the album's.
        private static List<MusicBrainzTrack> ReadTracks(JsonElement release, IReadOnlyList<ProviderPerson> albumPeople)
        {
            var tracks = new List<MusicBrainzTrack>();
            if (!release.TryGetProperty("media", out var media) || media.ValueKind != JsonValueKind.Array)
            {
                return tracks;
            }

            var disc = 0;
            foreach (var medium in media.EnumerateArray().OrderBy(medium => medium.TryGetProperty("position", out var position) && position.TryGetInt32(out var value) ? value : 0))
            {
                disc++;
                if (!medium.TryGetProperty("tracks", out var entries) || entries.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var track in entries.EnumerateArray().Take(500 - tracks.Count))
                {
                    var artists = Artists(track);
                    var recording = track.TryGetProperty("recording", out var entry) && entry.ValueKind == JsonValueKind.Object ? entry : default;
                    tracks.Add(new MusicBrainzTrack(tracks.Count + 1, Limit(Text(track, "title") ?? "Track " + (tracks.Count + 1).ToString(CultureInfo.InvariantCulture), 500))
                    {
                        Disc = disc,
                        RecordingId = Text(recording, "id") is { } recordingId && Mbid().IsMatch(recordingId) ? recordingId : null,
                        DurationMs = Milliseconds(track) ?? Milliseconds(recording),
                        People = artists.Select(artist => artist.Id).SequenceEqual(albumPeople.Select(artist => artist.Id)) ? [] : artists
                    });
                }
            }

            return tracks;
        }

        private static MusicBrainzAlbum? ReadAlbum(JsonElement group)
        {
            if (group.ValueKind != JsonValueKind.Object || Text(group, "id") is not { } id || !Mbid().IsMatch(id) || Text(group, "title") is not { } title)
            {
                return null;
            }

            // The first credited artist names the album; featured artists rarely appear in release names.
            var artists = Artists(group);
            var artist = artists.FirstOrDefault()?.Name ?? "";
            var date = Text(group, "first-release-date");
            var year = date is { Length: >= 4 } && int.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : (int?)null;
            var secondary = group.TryGetProperty("secondary-types", out var types) && types.ValueKind == JsonValueKind.Array
                ? types.EnumerateArray().Where(type => type.ValueKind == JsonValueKind.String).Select(type => type.GetString()!).ToArray()
                : null;
            return new MusicBrainzAlbum(id, Limit(title, 500), Limit(artist.Trim(), 500), year, Text(group, "primary-type")) { FirstReleaseDate = date is not null && ReleaseDate().IsMatch(date) ? date : null, People = artists, SecondaryTypes = secondary, Genres = Genres(group) };
        }

        private static string[] Genres(JsonElement group) =>
            group.TryGetProperty("genres", out var genres) && genres.ValueKind == JsonValueKind.Array
                ? [.. genres.EnumerateArray()
                    .Select(genre => (Name: Text(genre, "name"), Votes: genre.ValueKind == JsonValueKind.Object && genre.TryGetProperty("count", out var count) && count.TryGetInt32(out var votes) ? votes : 0))
                    .Where(genre => genre.Name is not null)
                    .OrderByDescending(genre => genre.Votes).ThenBy(genre => genre.Name, StringComparer.Ordinal)
                    .Take(5).Select(genre => Limit(genre.Name!, 100))]
                : [];

        private static long? Milliseconds(JsonElement entry) =>
            entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("length", out var length) && length.ValueKind == JsonValueKind.Number && length.TryGetInt64(out var value) && value > 0
                ? value
                : null;

        // Credited artists with their MusicBrainz ids, as credited.
        private static ProviderPerson[] Artists(JsonElement entry) =>
            entry.TryGetProperty("artist-credit", out var credits) && credits.ValueKind == JsonValueKind.Array
                ? [.. credits.EnumerateArray().Select(credit => Text(credit, "name") is { } name
                    ? new ProviderPerson(credit.TryGetProperty("artist", out var artist) && Text(artist, "id") is { } id && Mbid().IsMatch(id) ? id : null, Limit(name.Trim(), 300),
                        ProviderPerson.Artist)
                    : null).OfType<ProviderPerson>().Take(10)]
                : [];

        private Task<JsonDocument> GetAsync(string path, CancellationToken ct) => GetAsync(new Uri(path, UriKind.Relative), ct);

        private async Task<JsonDocument> GetAsync(Uri address, CancellationToken ct)
        {
            // One request at a time with the service's spacing.
            await _pace.Gate.WaitAsync(ct);
            HttpResponseMessage response;
            try
            {
                await _pace.WaitForTurnAsync(ct);
                response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, ct);
            }
            catch (Exception exception) when (exception is HttpRequestException || exception is TaskCanceledException && !ct.IsCancellationRequested)
            {
                throw new MusicBrainzException(MusicBrainzFailure.Unavailable, "MusicBrainz could not be reached.", exception);
            }
            finally
            {
                // The spacing counts from the end of the request.
                _pace.MarkNow();
                _pace.Gate.Release();
            }

            using (response)
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    throw new MusicBrainzException(MusicBrainzFailure.NotFound, "MusicBrainz does not know this album.");
                }

                if (response.StatusCode == HttpStatusCode.BadRequest)
                {
                    throw new MusicBrainzException(MusicBrainzFailure.InvalidResponse, "MusicBrainz could not read the query.");
                }

                if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
                {
                    throw new MusicBrainzException(MusicBrainzFailure.RateLimited, "MusicBrainz limits requests.");
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new MusicBrainzException(MusicBrainzFailure.Unavailable, "MusicBrainz failed.");
                }

                try
                {
                    await using var stream = await response.Content.ReadAsStreamAsync(ct);
                    return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                }
                catch (JsonException exception)
                {
                    throw new MusicBrainzException(MusicBrainzFailure.InvalidResponse, "MusicBrainz returned invalid JSON.", exception);
                }
                catch (Exception exception) when (exception is HttpRequestException or IOException || exception is TaskCanceledException && !ct.IsCancellationRequested)
                {
                    throw new MusicBrainzException(MusicBrainzFailure.Unavailable, "MusicBrainz stopped answering.", exception);
                }
            }
        }

        private static string? Text(JsonElement element, string property) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String && value.GetString()!.Trim() is { Length: > 0 } text
                ? text
                : null;

        private static string Limit(string value, int length) => value.Length <= length ? value : value[..length];
    }
}
