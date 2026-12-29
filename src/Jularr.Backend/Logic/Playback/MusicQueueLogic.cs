using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.Fields.Playback;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Integrations.Logic.Media;

namespace Jularr.Backend.Logic.Playback
{
    // The one owner of a profile's music queue. Each change locks the queue, works out both orders in memory and writes them back.
    internal static class MusicQueueLogic
    {
        public static async Task<long> StartQueueAsync(this LogicContext ctx, long profileId, StartPlayQueueDataV1 data, CancellationToken ct)
        {
            // A playlist, the liked songs and an artist name their songs themselves.
            var isKept = data.PlaylistId is not null || data.Liked || data.ArtistId is not null;
            var named = new[] { data.PlaylistId is not null, data.Liked, data.ArtistId is not null }.Count(given => given);
            if (isKept && (data.AlbumWorkId is not null || data.WorkUnitIds is not null || named > 1))
            {
                throw new DataValidationException(nameof(data.WorkUnitIds), "required");
            }

            var songs = data.ArtistId is { } artist ? await ctx.ReadArtistSongIdsAsync(profileId, artist, ct)
                : isKept ? await ctx.ReadKeptSongIdsAsync(profileId, data.PlaylistId, ct)
                : await ctx.ReadSongIdsAsync(profileId, data.AlbumWorkId, data.WorkUnitIds, ct);
            var start = data.StartWorkUnitId is { } wanted ? songs.IndexOf(wanted)
                : data.Shuffle ? Random.Shared.Next(songs.Count) : 0;
            if (start < 0)
            {
                throw new DataValidationException(nameof(data.StartWorkUnitId), "unknown_reference");
            }

            // A playlist, the liked songs or an artist may be longer than a queue: it takes a stretch that holds the start song, shuffled any songs with it.
            if (songs.Count > MusicQueueFields.MaximumSongs)
            {
                var first = songs[start];
                if (data.Shuffle)
                {
                    var others = songs.Where(id => id != first).ToArray();
                    Random.Shared.Shuffle(others);
                    songs = [first, .. others.Take(MusicQueueFields.MaximumSongs - 1)];
                }
                else
                {
                    songs = songs.GetRange(Math.Min(start, songs.Count - MusicQueueFields.MaximumSongs), MusicQueueFields.MaximumSongs);
                }

                start = songs.IndexOf(first);
            }

            var queue = await ctx.LockQueueAsync(profileId, ct);
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "PlayQueueItems"
                WHERE
                    "ProfileId" = @ProfileId;
                """;
            sql.Parameters.Add(new ProfileParameters(profileId));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // Places in the order of play; the start song comes first when shuffled.
            var played = Enumerable.Range(0, songs.Count).ToArray();
            if (data.Shuffle)
            {
                (played[0], played[start]) = (start, played[0]);
                Random.Shared.Shuffle(played.AsSpan(1));
            }

            var places = new int[songs.Count];
            for (var place = 0; place < played.Length; place++)
            {
                places[played[place]] = place;
            }

            var source = data.ArtistId is not null ? MusicPlaySource.Artist : isKept ? MusicPlaySource.Playlist : data.AlbumWorkId is null ? data.Source ?? MusicPlaySource.Queue : MusicPlaySource.Album;
            var ids = await ctx.InsertItemsAsync(new PlayQueueOrderData(profileId, [.. songs], places, [.. Enumerable.Range(0, songs.Count)], source), ct);
            var version = queue.Version + 1;
            await ctx.SaveQueueAsync(new PlayQueueStateData(profileId, ids[places[start]], 0, data.Shuffle, queue.RepeatModeId, version, version), ct);
            return version;
        }

        public static async Task<long> AddToQueueAsync(this LogicContext ctx, long profileId, AddPlayQueueDataV1 data, CancellationToken ct)
        {
            var songs = await ctx.ReadSongIdsAsync(profileId, data.AlbumWorkId, data.WorkUnitIds, ct);
            var (queue, items) = await ctx.ReadQueueAsync(profileId, ct);
            if (items.Count + songs.Count > MusicQueueFields.MaximumSongs)
            {
                throw new DataValidationException(nameof(data.WorkUnitIds), "out_of_range");
            }

            // A new song has no item yet: it is marked with a negative number.
            var added = songs.Select((_, index) => -(long)index - 1).ToList();
            var played = items.Select(item => item.Id).ToList();
            var original = items.OrderBy(item => item.OriginalOrder).Select(item => item.Id).ToList();
            var current = data.Next ? queue.CurrentItemId : null;
            played.InsertRange(current is { } now ? played.IndexOf(now) + 1 : data.Next ? 0 : played.Count, added);
            original.InsertRange(current is { } kept ? original.IndexOf(kept) + 1 : data.Next ? 0 : original.Count, added);

            var ids = await ctx.InsertItemsAsync(new PlayQueueOrderData(profileId, [.. songs], [.. added.Select(id => played.IndexOf(id))], [.. added.Select(id => original.IndexOf(id))], MusicPlaySource.Queue), ct);
            await ctx.WriteOrdersAsync(profileId, played, original, ct);
            var version = queue.Version + 1;
            // Without a current song the first added one is it.
            var first = queue.CurrentItemId ?? ids[played.IndexOf(added[0])];
            await ctx.SaveQueueAsync(new PlayQueueStateData(profileId, first, queue.PositionMs, queue.IsShuffled, queue.RepeatModeId, version, queue.ReplacedVersion), ct);
            return version;
        }

        public static async Task<long> RemoveFromQueueAsync(this LogicContext ctx, long profileId, long itemId, CancellationToken ct)
        {
            var (queue, items) = await ctx.ReadQueueAsync(profileId, ct);
            var index = items.FindIndex(item => item.Id == itemId);
            if (index < 0)
            {
                throw new KeyNotFoundException("The queue item was not found.");
            }

            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "PlayQueueItems"
                WHERE
                    "Id" = @ItemId;
                """;
            sql.Parameters.Add(new PlayQueueItemParametersV1(itemId));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // Without its song the queue goes on with the next one, else the one before.
            items.RemoveAt(index);
            var removed = queue.CurrentItemId == itemId;
            var current = !removed ? queue.CurrentItemId : items.Count == 0 ? null : items[Math.Min(index, items.Count - 1)].Id;
            var version = queue.Version + 1;
            await ctx.SaveQueueAsync(new PlayQueueStateData(profileId, current, removed ? 0 : queue.PositionMs, queue.IsShuffled, queue.RepeatModeId, version, queue.ReplacedVersion), ct);
            return version;
        }

        public static async Task<long> MoveInQueueAsync(this LogicContext ctx, long profileId, long itemId, long? beforeItemId, CancellationToken ct)
        {
            var (queue, items) = await ctx.ReadQueueAsync(profileId, ct);
            var played = items.Select(item => item.Id).ToList();
            if (!played.Contains(itemId))
            {
                throw new KeyNotFoundException("The queue item was not found.");
            }

            if (beforeItemId is { } before && (before == itemId || !played.Contains(before)))
            {
                throw new DataValidationException(nameof(beforeItemId), "unknown_reference");
            }

            played.Remove(itemId);
            played.Insert(beforeItemId is { } target ? played.IndexOf(target) : played.Count, itemId);
            // A moved song of a shuffled queue keeps its place in the order before shuffling.
            var original = queue.IsShuffled ? items.OrderBy(item => item.OriginalOrder).Select(item => item.Id).ToList() : played;
            await ctx.WriteOrdersAsync(profileId, played, original, ct);
            var version = queue.Version + 1;
            await ctx.SaveQueueAsync(new PlayQueueStateData(profileId, queue.CurrentItemId, queue.PositionMs, queue.IsShuffled, queue.RepeatModeId, version, queue.ReplacedVersion), ct);
            return version;
        }

        public static async Task<long> EmptyQueueAsync(this LogicContext ctx, long profileId, CancellationToken ct)
        {
            var queue = await ctx.LockQueueAsync(profileId, ct);
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "PlayQueueItems"
                WHERE
                    "ProfileId" = @ProfileId;
                """;
            sql.Parameters.Add(new ProfileParameters(profileId));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            var version = queue.Version + 1;
            await ctx.SaveQueueAsync(new PlayQueueStateData(profileId, null, 0, queue.IsShuffled, queue.RepeatModeId, version, version), ct);
            return version;
        }

        // The place a device reached. The last report of the same queue wins; one of a queue replaced or taken over meanwhile changes nothing.
        public static async Task<long> SaveQueueStateAsync(this LogicContext ctx, long profileId, SavePlayQueueStateDataV1 data, CancellationToken ct)
        {
            var queue = await ctx.LockQueueAsync(profileId, ct);
            if (data.Version < queue.ReplacedVersion)
            {
                throw new DataValidationException(nameof(data.Version), "outdated_version");
            }

            var items = await ctx.ReadOrdersAsync(profileId, ct);
            var played = items.Select(item => item.Id).ToList();
            if (data.CurrentItemId is { } named ? !played.Contains(named) : played.Count > 0)
            {
                throw new DataValidationException(nameof(data.CurrentItemId), "unknown_reference");
            }

            var shuffled = data.IsShuffled ?? queue.IsShuffled;
            if (shuffled != queue.IsShuffled)
            {
                var original = items.OrderBy(item => item.OriginalOrder).Select(item => item.Id).ToList();
                var order = original;
                if (shuffled)
                {
                    // The current song stays where it is; the others change places around it.
                    var others = played.Where(id => id != data.CurrentItemId).ToArray();
                    Random.Shared.Shuffle(others);
                    order = [.. others];
                    if (data.CurrentItemId is { } current)
                    {
                        order.Insert(played.IndexOf(current), current);
                    }
                }

                await ctx.WriteOrdersAsync(profileId, order, original, ct);
            }

            var version = queue.Version + 1;
            await ctx.SaveQueueAsync(new PlayQueueStateData(profileId, data.CurrentItemId, data.PositionMs, shuffled, data.Repeat ?? queue.RepeatModeId, version, data.TakeOver ? version : queue.ReplacedVersion), ct);
            return version;
        }

        // The songs asked for that the profile's library shows: an album's with a file here, or exactly the list.
        public static async Task<List<long>> ReadSongIdsAsync(this LogicContext ctx, long profileId, long? albumWorkId, long[]? workUnitIds, CancellationToken ct)
        {
            if (albumWorkId is null == workUnitIds is null || workUnitIds is { Length: 0 })
            {
                throw new DataValidationException(nameof(workUnitIds), "required");
            }

            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                SELECT
                    unit."Id"
                FROM
                    "WorkUnits" AS unit
                    JOIN "Works" AS work ON work."Id" = unit."WorkId" AND work."MediaTypeId" = 6
                WHERE
                    unit."WorkUnitTypeId" = 5
                    AND {{(albumWorkId is null ? """unit."Id" = ANY(@WorkUnitIds)""" : $"""unit."WorkId" = @AlbumWorkId AND EXISTS ({PresentFile})""")}}
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."ProfileId" = @ProfileId AND visible."WorkId" = unit."WorkId")
                ORDER BY
                    unit."DiscNumber" NULLS FIRST,
                    unit."Number"
                LIMIT 2001;
                """;
            sql.Parameters.Add(new SongLookupData(profileId, albumWorkId, workUnitIds));
            var found = (await ctx.ReadSql.ReadListAsync<SongIdRowData>(sql, ct)).Select(row => row.Id).ToList();
            if (albumWorkId is not null)
            {
                return found.Count == 0 ? throw new KeyNotFoundException("The album was not found.")
                    : found.Count > MusicQueueFields.MaximumSongs ? throw new DataValidationException(nameof(albumWorkId), "out_of_range") : found;
            }

            var known = found.ToHashSet();
            return workUnitIds!.All(known.Contains) ? [.. workUnitIds!] : throw new DataValidationException(nameof(workUnitIds), "unknown_reference");
        }

        // The songs with a file of a playlist the profile may see, else of its liked songs, that its library shows.
        private static async Task<List<long>> ReadKeptSongIdsAsync(this LogicContext ctx, long profileId, long? playlistId, CancellationToken ct)
        {
            if (playlistId is { } playlist)
            {
                await ctx.ReadPlaylistAsync(profileId, playlist, false, ct);
            }

            var (table, owner, order) = playlistId is null ? ("MusicLikes", """kept."ProfileId" = @ProfileId""", """kept."LikedAt" DESC, unit."Id" DESC""")
                : ("MusicPlaylistSongs", """kept."PlaylistId" = @PlaylistId""", """kept."SortOrder", kept."Id" """);
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    unit."Id"
                FROM
                    "{table}" AS kept
                    JOIN "WorkUnits" AS unit ON unit."Id" = kept."WorkUnitId"
                WHERE
                    {owner}
                    AND EXISTS ({PresentFile})
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."ProfileId" = @ProfileId AND visible."WorkId" = unit."WorkId")
                ORDER BY
                    {order}
                LIMIT 10000;
                """;
            sql.Parameters.Add(new PlaylistKeyData(profileId, playlistId));
            var found = (await ctx.ReadSql.ReadListAsync<SongIdRowData>(sql, ct)).Select(row => row.Id).ToList();
            return found.Count == 0 ? throw new KeyNotFoundException("There is no song to play.") : found;
        }

        // The songs with a file of the albums credited to the artist that the profile's library shows.
        private static async Task<List<long>> ReadArtistSongIdsAsync(this LogicContext ctx, long profileId, long personId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    unit."Id"
                FROM
                    "WorkUnits" AS unit
                    JOIN "Works" AS work ON work."Id" = unit."WorkId" AND work."MediaTypeId" = 6
                WHERE
                    unit."WorkUnitTypeId" = 5
                    AND unit."WorkId" IN (SELECT "WorkId" FROM "WorkPeople" WHERE "PersonId" = @PersonId AND "PersonRoleId" = 9 AND "WorkUnitId" IS NULL)
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."ProfileId" = @ProfileId AND visible."WorkId" = unit."WorkId" AND NOT visible."IsHidden")
                    AND EXISTS ({PresentFile})
                ORDER BY
                    work."ReleaseYear" NULLS LAST,
                    unit."WorkId",
                    unit."DiscNumber" NULLS FIRST,
                    unit."Number"
                LIMIT 10000;
                """;
            sql.Parameters.Add(new ArtistSongLookupData(profileId, personId));
            var found = (await ctx.ReadSql.ReadListAsync<SongIdRowData>(sql, ct)).Select(row => row.Id).ToList();
            return found.Count == 0 ? throw new KeyNotFoundException("There is no song to play.") : found;
        }

        // A file of the song that is here; a subtitle beside it is none.
        public const string PresentFile =
            """
            SELECT
                asset."Id" AS "MediaAssetId",
                file."DurationMs"
            FROM
                "MediaAssets" AS asset
                JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
            WHERE
                asset."WorkId" = unit."WorkId"
                AND asset."WorkUnitId" = unit."Id"
                AND asset."MediaAssetTypeId" = 2
            """;

        // Songs as a listener sees them. "wanted" names them: "WorkUnitId", "ItemId" and "Place" in the list. Needs @ProfileId.
        public static string Songs(string wanted) =>
            $$"""
            WITH wanted AS MATERIALIZED (
                {{wanted}}
            ), visible AS MATERIALIZED (
                SELECT
                    profileWork."WorkId",
                    profileWork."Title"
                FROM
                    "ProfileWorks" AS profileWork
                WHERE
                    profileWork."ProfileId" = @ProfileId
                    AND profileWork."WorkId" = ANY(ARRAY(SELECT unit."WorkId" FROM wanted JOIN "WorkUnits" AS unit ON unit."Id" = wanted."WorkUnitId"))
            )
            SELECT
                wanted."ItemId",
                unit."Id" AS "WorkUnitId",
                unit."WorkId",
                visible."Title" AS "AlbumTitle",
                unit."Title",
                {{SongArtists("person.\"Name\"")}} AS "Artists",
                {{SongArtists("person.\"Id\"")}} AS "ArtistIds",
                unit."DiscNumber"::integer AS "DiscNumber",
                unit."Number",
                coalesce(best."DurationMs", unit."DurationMs") AS "DurationMs",
                {{Cover("unit.\"WorkId\"")}} AS "CoverUrl",
                best."MediaAssetId",
                EXISTS (SELECT 1 FROM "MusicLikes" AS liked WHERE liked."ProfileId" = @ProfileId AND liked."WorkUnitId" = unit."Id") AS "IsLiked"
            FROM
                wanted
                JOIN "WorkUnits" AS unit ON unit."Id" = wanted."WorkUnitId"
                JOIN visible ON visible."WorkId" = unit."WorkId"
                LEFT JOIN LATERAL (
                    {{PresentFile}}
                    ORDER BY
                        file."BitRate" DESC NULLS LAST,
                        file."SizeBytes" DESC,
                        asset."Id"
                    LIMIT 1
                ) AS best ON TRUE
            ORDER BY
                wanted."Place";
            """;

        public static SongV1 Song(SongRowData row) =>
            new(row.WorkUnitId, row.WorkId, row.AlbumTitle, row.Title, row.Artists, row.DiscNumber, row.Number, row.DurationMs, CoverAddress(row.CoverUrl), row.MediaAssetId, row.IsLiked,
                [.. row.ArtistIds.Zip(row.Artists, (id, name) => new MusicArtistRefV1(id, name))]);

        // A cover a provider still holds is served through Jularr; the browser never asks a foreign host. Every music answer with a cover goes through here.
        public static string? CoverAddress(string? url) => url is not null && CoverClient.IsProviderAddress(url) ? CoverPaths.External(url, CoverPaths.ExternalWidths[0]) : url;

        public static string Artists(string workId) =>
            $"""
            ARRAY(SELECT person."Name" FROM "WorkPeople" AS credit JOIN "People" AS person ON person."Id" = credit."PersonId"
                WHERE credit."WorkId" = {workId} AND credit."PersonRoleId" = 9 AND credit."WorkUnitId" IS NULL AND credit."WorkEditionId" IS NULL ORDER BY credit."Position")
            """;

        // The artists of a song: the track's own where it has them ("feat."), else the album's. Needs "unit".
        private static string SongArtists(string column) =>
            $"""
            ARRAY(SELECT {column} FROM "WorkPeople" AS credit JOIN "People" AS person ON person."Id" = credit."PersonId"
                WHERE credit."WorkId" = unit."WorkId" AND credit."PersonRoleId" = 9 AND credit."WorkEditionId" IS NULL
                    AND credit."WorkUnitId" IS NOT DISTINCT FROM (SELECT own."WorkUnitId" FROM "WorkPeople" AS own WHERE own."WorkId" = unit."WorkId" AND own."PersonRoleId" = 9 AND own."WorkUnitId" = unit."Id" LIMIT 1)
                ORDER BY credit."Position", person."Id")
            """;

        public static string Cover(string workId) =>
            $"""
            coalesce(
                (SELECT fact."Value" FROM "WorkMetadataFacts" AS fact WHERE fact."WorkId" = {workId} AND fact."FactKey" = 'Poster' ORDER BY fact."IsManual" DESC LIMIT 1),
                (SELECT covered."ImageUrl" FROM "Works" AS covered WHERE covered."Id" = {workId}))
            """;

        // The locked queue and its items in the order of play. A current song that is gone (its Work was deleted) counts as none.
        private static async Task<(PlayQueueRowData Queue, List<PlayQueueOrderRowData> Items)> ReadQueueAsync(this LogicContext ctx, long profileId, CancellationToken ct)
        {
            var queue = await ctx.LockQueueAsync(profileId, ct);
            var items = await ctx.ReadOrdersAsync(profileId, ct);
            return (items.Any(item => item.Id == queue.CurrentItemId) ? queue : queue with { CurrentItemId = null, PositionMs = 0 }, items);
        }

        // Makes the queue if there is none and holds it until the change is committed.
        private static async Task<PlayQueueRowData> LockQueueAsync(this LogicContext ctx, long profileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "PlayQueues" ("ProfileId")
                VALUES
                    (@ProfileId)
                ON CONFLICT ("ProfileId") DO UPDATE
                SET
                    "Version" = "PlayQueues"."Version"
                RETURNING
                    "CurrentItemId",
                    "PositionMs",
                    "IsShuffled",
                    "RepeatModeId",
                    "Version",
                    "ReplacedVersion";
                """;
            sql.Parameters.Add(new ProfileParameters(profileId));
            return await ctx.ReadRequiredAsync<PlayQueueRowData>(sql, ct);
        }

        // In the order of play.
        private static async Task<List<PlayQueueOrderRowData>> ReadOrdersAsync(this LogicContext ctx, long profileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    "Id",
                    "SortOrder",
                    "OriginalOrder"
                FROM
                    "PlayQueueItems"
                WHERE
                    "ProfileId" = @ProfileId
                ORDER BY
                    "SortOrder",
                    "Id";
                """;
            sql.Parameters.Add(new ProfileParameters(profileId));
            return [.. await ctx.ReadSql.ReadListAsync<PlayQueueOrderRowData>(sql, ct)];
        }

        // Ids holds the songs of the new items; the result their item ids by place.
        private static async Task<Dictionary<int, long>> InsertItemsAsync(this LogicContext ctx, PlayQueueOrderData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "PlayQueueItems" ("ProfileId", "WorkId", "WorkUnitId", "SourceId", "SortOrder", "OriginalOrder")
                SELECT
                    @ProfileId,
                    unit."WorkId",
                    unit."Id",
                    @SourceId,
                    added."SortOrder",
                    added."OriginalOrder"
                FROM
                    unnest(@Ids, @SortOrders, @OriginalOrders) AS added("WorkUnitId", "SortOrder", "OriginalOrder")
                    JOIN "WorkUnits" AS unit ON unit."Id" = added."WorkUnitId"
                RETURNING
                    "Id",
                    "SortOrder";
                """;
            sql.Parameters.Add(data);
            return (await ctx.Sql.ReadListAsync<NewPlayQueueItemRowData>(sql, ct)).ToDictionary(row => row.SortOrder, row => row.Id);
        }

        // Writes both places of the items that exist; the new ones (negative) already have theirs.
        private static async Task WriteOrdersAsync(this LogicContext ctx, long profileId, List<long> played, List<long> original, CancellationToken ct)
        {
            var places = original.Select((id, place) => (id, place)).ToDictionary(item => item.id, item => item.place);
            var existing = played.Select((id, place) => (Id: id, Place: place)).Where(item => item.Id > 0).ToList();
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "PlayQueueItems" AS item
                SET
                    "SortOrder" = changed."SortOrder",
                    "OriginalOrder" = changed."OriginalOrder"
                FROM
                    unnest(@Ids, @SortOrders, @OriginalOrders) AS changed("Id", "SortOrder", "OriginalOrder")
                WHERE
                    item."Id" = changed."Id"
                    AND item."ProfileId" = @ProfileId;
                """;
            sql.Parameters.Add(new PlayQueueOrderData(profileId, [.. existing.Select(item => item.Id)], [.. existing.Select(item => item.Place)], [.. existing.Select(item => places[item.Id])]));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        private static async Task SaveQueueAsync(this LogicContext ctx, PlayQueueStateData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "PlayQueues"
                SET
                    "CurrentItemId" = @CurrentItemId,
                    "PositionMs" = @PositionMs,
                    "IsShuffled" = @IsShuffled,
                    "RepeatModeId" = @RepeatModeId,
                    "Version" = @Version,
                    "ReplacedVersion" = @ReplacedVersion
                WHERE
                    "ProfileId" = @ProfileId;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
