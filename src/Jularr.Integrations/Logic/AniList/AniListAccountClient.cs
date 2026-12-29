using System.Globalization;
using System.Text.Json;
using Jularr.Integrations.Data.AniList;

namespace Jularr.Integrations.Logic.AniList
{
    // A person's own AniList account: the sign-in with an authorization code, their list and the progress written back. It shares the pace and the rate limit of the catalog calls.
    internal sealed partial class AniListClient
    {
        private const int ListChunk = 500;
        private const int ListChunkLimit = 20;

        // What is read of a list entry, from the list and as the answer of a write.
        private const string EntrySelection = "id mediaId status progress progressVolumes score(format: POINT_100) updatedAt repeat private notes customLists advancedScores startedAt { year month day } completedAt { year month day } "
            + "media { episodes chapters volumes title { romaji english } format startDate { year } coverImage { large } }";

        // The moment AniList allows requests again after it limited them; null when nothing holds them.
        public static DateTimeOffset? BlockedUntil => new DateTimeOffset(Interlocked.Read(ref _blockedUntilTicks), TimeSpan.Zero) is var until && until > DateTimeOffset.UtcNow ? until : null;

        // The authorization code of the PIN page becomes an access token; the secret travels once and is never kept here.
        public async Task<AniListToken> ExchangeCodeAsync(Uri tokenEndpoint, Uri redirectUri, string clientId, string clientSecret, string code, CancellationToken ct)
        {
            using var document = await PostAsync(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["redirect_uri"] = redirectUri.AbsoluteUri,
                ["code"] = code
            }, tokenEndpoint, null, false, ct);
            var root = document.RootElement;
            if (Text(root, "access_token") is not { } token)
            {
                throw new AniListException(AniListFailure.InvalidResponse, "AniList returned no token.");
            }

            // The lifetime comes in seconds; AniList's tokens last a year.
            DateTimeOffset? expiresAt = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("expires_in", out var lifetime) && lifetime.ValueKind == JsonValueKind.Number && lifetime.TryGetInt64(out var seconds) && seconds > 0
                ? DateTimeOffset.UtcNow.AddSeconds(seconds)
                : null;
            return new AniListToken(token, expiresAt);
        }

        public async Task<AniListViewer> ReadViewerAsync(string token, CancellationToken ct)
        {
            using var document = await PostAsync("query { Viewer { id name } }", new Dictionary<string, object>(), ct, token);
            return Child(Child(document.RootElement, "data"), "Viewer") is { } viewer && viewer.TryGetProperty("id", out var id) && id.TryGetInt32(out var viewerId) && viewerId > 0 && Text(viewer, "name") is { } name
                ? new AniListViewer(viewerId, name)
                : throw new AniListException(AniListFailure.InvalidResponse, "AniList did not name the person.");
        }

        // The whole anime or manga list, chunk by chunk; an entry that sits on several lists counts once.
        public async Task<AniListList> ReadListAsync(string token, int userId, AniListMediaType type, CancellationToken ct)
        {
            var entries = new Dictionary<int, AniListListEntry>();
            AniListOptions? options = null;
            for (var chunk = 1; chunk <= ListChunkLimit; chunk++)
            {
                using var document = await PostAsync("query ($userId: Int, $type: MediaType, $chunk: Int, $perChunk: Int) { MediaListCollection(userId: $userId, type: $type, chunk: $chunk, perChunk: $perChunk) { hasNextChunk "
                    + "user { mediaListOptions { scoreFormat animeList { customLists advancedScoring advancedScoringEnabled } mangaList { customLists advancedScoring advancedScoringEnabled } } } "
                    + "lists { entries { " + EntrySelection + " } } } }",
                    new Dictionary<string, object> { ["userId"] = userId, ["type"] = Name(type), ["chunk"] = chunk, ["perChunk"] = ListChunk }, ct, token);
                if (Child(Child(document.RootElement, "data"), "MediaListCollection") is not { } collection)
                {
                    throw new AniListException(AniListFailure.InvalidResponse, "AniList did not answer with a list.");
                }

                options ??= Options(collection);
                if (collection.TryGetProperty("lists", out var lists) && lists.ValueKind == JsonValueKind.Array)
                {
                    foreach (var entry in lists.EnumerateArray().Where(list => list.ValueKind == JsonValueKind.Object && list.TryGetProperty("entries", out var rows) && rows.ValueKind == JsonValueKind.Array)
                        .SelectMany(list => list.GetProperty("entries").EnumerateArray()).Select(row => ListEntry(row, type == AniListMediaType.Manga)).OfType<AniListListEntry>())
                    {
                        entries.TryAdd(entry.MediaId, entry);
                    }
                }

                if (!(collection.TryGetProperty("hasNextChunk", out var more) && more.ValueKind == JsonValueKind.True))
                {
                    break;
                }
            }

            return new AniListList([.. entries.Values], options);
        }

        // What the person changed of an entry by hand, and nothing else of it; the answer is the entry as AniList has it now.
        public async Task<AniListListEntry> SaveEntryAsync(string token, AniListEntryChange change, CancellationToken ct)
        {
            var variables = new Dictionary<string, object>();
            var declared = new List<string>();
            var written = new List<string>();
            void Write(string field, string type, object? value)
            {
                if (value is null)
                {
                    return;
                }

                variables[field] = value;
                declared.Add("$" + field + ": " + type);
                written.Add(field + ": $" + field);
            }

            Write("id", "Int", change.ListEntryId);
            Write("mediaId", "Int", change.ListEntryId is null ? change.MediaId : null);
            Write("status", "MediaListStatus", change.Status);
            Write(change.IsManga ? "progressVolumes" : "progress", "Int", change.Progress);
            Write("scoreRaw", "Int", change.Score);
            Write("advancedScores", "[Float]", change.Scores);
            Write("startedAt", "FuzzyDateInput", Fuzzy(change.Started));
            Write("completedAt", "FuzzyDateInput", Fuzzy(change.Finished));
            Write("repeat", "Int", change.Repeats);
            Write("notes", "String", change.Notes);
            Write("private", "Boolean", change.IsPrivate);
            Write("customLists", "[String]", change.Lists);
            using var document = await PostAsync($"mutation ({string.Join(", ", declared)}) {{ SaveMediaListEntry({string.Join(", ", written)}) {{ {EntrySelection} }} }}", variables, ct, token);
            return Child(Child(document.RootElement, "data"), "SaveMediaListEntry") is { } saved && ListEntry(saved, change.IsManga) is { } entry
                ? entry
                : throw new AniListException(AniListFailure.InvalidResponse, "AniList did not confirm the entry.");
        }

        // The title leaves the person's list.
        public async Task DeleteEntryAsync(string token, long listEntryId, CancellationToken ct)
        {
            using var document = await PostAsync("mutation ($id: Int) { DeleteMediaListEntry(id: $id) { deleted } }", new Dictionary<string, object> { ["id"] = listEntryId }, ct, token);
            if (!(Child(Child(document.RootElement, "data"), "DeleteMediaListEntry") is { } answer && answer.TryGetProperty("deleted", out var deleted) && deleted.ValueKind == JsonValueKind.True))
            {
                throw new AniListException(AniListFailure.InvalidResponse, "AniList did not confirm the entry.");
            }
        }

        // An ISO day as AniList takes it; an empty one takes the date away, null leaves it.
        private static Dictionary<string, int?>? Fuzzy(string? day) => day is null ? null
            : DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? new() { ["year"] = date.Year, ["month"] = date.Month, ["day"] = date.Day }
            : new() { ["year"] = null, ["month"] = null, ["day"] = null };

        private static AniListOptions? Options(JsonElement collection)
        {
            if (Child(Child(collection, "user"), "mediaListOptions") is not { } options || Text(options, "scoreFormat") is not { } format)
            {
                return null;
            }

            // Scores by category exist in these two scales only, and are kept in the person's own.
            var scored = format is "POINT_100" or "POINT_10_DECIMAL";
            AniListTypeOptions Of(JsonElement? list) => list is not { } type ? new([], [])
                : new(scored && type.TryGetProperty("advancedScoringEnabled", out var enabled) && enabled.ValueKind == JsonValueKind.True ? Names(type, "advancedScoring") : [], Names(type, "customLists"));
            return new AniListOptions(format, Of(Child(options, "animeList")), Of(Child(options, "mangaList")));
        }

        private static string[] Names(JsonElement element, string property) =>
            element.TryGetProperty(property, out var names) && names.ValueKind == JsonValueKind.Array
                ? [.. names.EnumerateArray().Where(name => name.ValueKind == JsonValueKind.String).Select(name => name.GetString()!).Where(name => name.Length > 0)]
                : [];

        private static AniListEntryFields EntryFields(JsonElement row)
        {
            string Day(string property)
            {
                int Part(string name) => Child(row, property) is { } date && date.TryGetProperty(name, out var part) && part.TryGetWhole(out var number) ? number : 0;
                var (year, month, day) = (Part("year"), Part("month"), Part("day"));
                return year is < 1 or > 9999 ? "" : month is < 1 or > 12 ? year.ToString("0000", CultureInfo.InvariantCulture)
                    : day >= 1 && day <= DateTime.DaysInMonth(year, month) ? new DateOnly(year, month, day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : new DateOnly(year, month, 1).ToString("yyyy-MM", CultureInfo.InvariantCulture);
            }

            var scores = Child(row, "advancedScores") is { } given
                ? given.EnumerateObject().Where(score => score.Value.ValueKind == JsonValueKind.Number && score.Value.TryGetDecimal(out var number) && number > 0).ToDictionary(score => score.Name, score => score.Value.GetDecimal())
                : [];
            string[] lists = Child(row, "customLists") is { } own ? [.. own.EnumerateObject().Where(list => list.Value.ValueKind == JsonValueKind.True).Select(list => list.Name)] : [];
            return new AniListEntryFields(Day("startedAt"), Day("completedAt"), row.TryGetProperty("repeat", out var again) && again.TryGetWhole(out var repeats) && repeats > 0 ? repeats : 0,
                row.TryGetProperty("notes", out var notes) && notes.ValueKind == JsonValueKind.String ? notes.GetString()! : "", row.TryGetProperty("private", out var hidden) && hidden.ValueKind == JsonValueKind.True, scores, lists);
        }

        // Only progress changes (and the start of a planned entry); no status, score, note or date besides that is ever written.
        // A completed entry that is set back below its total becomes CURRENT again, without a date. A planned entry that gets progress starts today; the last episode or volume completes the entry today. Nothing else of the entry is written.
        public async Task<AniListSavedEntry> SaveProgressAsync(string token, long listEntryId, bool volumes, int progress, bool startsTracking, bool completes, DateTimeOffset now, CancellationToken ct, bool reopens = false)
        {
            var field = volumes ? "progressVolumes" : "progress";
            var variables = new Dictionary<string, object> { ["id"] = listEntryId, ["progress"] = progress };
            var declared = "$id: Int, $progress: Int";
            var written = $"id: $id, {field}: $progress";
            if (startsTracking || completes)
            {
                variables["year"] = now.Year;
                variables["month"] = now.Month;
                variables["day"] = now.Day;
                declared += ", $year: Int, $month: Int, $day: Int";
                written += completes ? ", status: COMPLETED" : ", status: CURRENT";
                written += startsTracking ? ", startedAt: { year: $year, month: $month, day: $day }" : "";
                written += completes ? ", completedAt: { year: $year, month: $month, day: $day }" : "";
            }
            else if (reopens)
            {
                // A completed entry set below its total goes back to being followed; its dates stay.
                written += ", status: CURRENT";
            }

            var query = $"mutation ({declared}) {{ SaveMediaListEntry({written}) {{ id progress progressVolumes updatedAt }} }}";

            using var document = await PostAsync(query, variables, ct, token);
            return Child(Child(document.RootElement, "data"), "SaveMediaListEntry") is { } saved
                && saved.TryGetProperty("progress", out var episodes) && episodes.TryGetInt32(out var savedProgress)
                && saved.TryGetProperty("progressVolumes", out var books) && books.TryGetInt32(out var savedVolumes)
                    ? new AniListSavedEntry(savedProgress, savedVolumes, UnixTime(saved) ?? now)
                    : throw new AniListException(AniListFailure.InvalidResponse, "AniList did not confirm the entry.");
        }

        private static AniListListEntry? ListEntry(JsonElement row, bool isManga)
        {
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("mediaId", out var mediaId) || !mediaId.TryGetInt32(out var id) || id <= 0
                || !row.TryGetProperty("id", out var entryId) || !entryId.TryGetInt64(out var listEntryId) || listEntryId <= 0 || Text(row, "status") is not { } status
                || Child(row, "media") is not { } media)
            {
                return null;
            }

            var title = Child(media, "title") is { } names ? Text(names, "english") ?? Text(names, "romaji") : null;
            if (title is null || UnixTime(row) is not { } updatedAt)
            {
                return null;
            }

            int Whole(string property) => row.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number >= 0 ? number : 0;
            var points = row.TryGetProperty("score", out var score) && score.ValueKind == JsonValueKind.Number && score.TryGetDouble(out var raw) ? (int)Math.Clamp(Math.Round(raw), 0, 100) : 0;
            var cover = Https(Child(media, "coverImage") is { } image ? Text(image, "large") : null);
            var year = Child(media, "startDate") is { } start ? Count(start, "year", 2200) : null;
            return new AniListListEntry(id, listEntryId, isManga, title.Length > 500 ? title[..500] : title, cover is { Length: <= 500 } ? cover : null, Text(media, "format") == "NOVEL", year is >= 1800 ? year : null,
                status, Whole("progress"), Whole("progressVolumes"), points, Count(media, isManga ? "chapters" : "episodes", 100_000), Count(media, "volumes", 10_000), updatedAt) { Fields = EntryFields(row) };
        }

        private static DateTimeOffset? UnixTime(JsonElement element) =>
            element.TryGetProperty("updatedAt", out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var seconds) && seconds > 0
                ? DateTimeOffset.FromUnixTimeSeconds(seconds)
                : null;
    }
    file static class JsonNumbers
    {
        public static bool TryGetWhole(this JsonElement element, out int number)
        {
            number = 0;
            return element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out number);
        }
    }
}
