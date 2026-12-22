using System.Security;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Playback;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Playback
{
    // Liked songs and playlists. A shared playlist is read by every profile and changed by its owner alone.
    internal static class MusicPlaylistLogic
    {
        public static async Task LikeAsync(this LogicContext ctx, long profileId, long workUnitId, CancellationToken ct)
        {
            // Liking again keeps the first time.
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "MusicLikes" ("ProfileId", "WorkId", "WorkUnitId")
                SELECT
                    @ProfileId,
                    unit."WorkId",
                    unit."Id"
                FROM
                    "WorkUnits" AS unit
                    JOIN "Works" AS work ON work."Id" = unit."WorkId" AND work."MediaTypeId" = 6
                WHERE
                    unit."Id" = @WorkUnitId
                    AND unit."WorkUnitTypeId" = 5
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."ProfileId" = @ProfileId AND visible."WorkId" = unit."WorkId")
                ON CONFLICT ("ProfileId", "WorkUnitId") DO UPDATE
                SET
                    "LikedAt" = "MusicLikes"."LikedAt";
                """;
            sql.Parameters.Add(new PlaylistKeyData(profileId, workUnitId: workUnitId));
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) == 0)
            {
                throw new KeyNotFoundException("The song was not found.");
            }
        }

        public static async Task UnlikeAsync(this LogicContext ctx, long profileId, long workUnitId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "MusicLikes"
                WHERE
                    "ProfileId" = @ProfileId
                    AND "WorkUnitId" = @WorkUnitId;
                """;
            sql.Parameters.Add(new PlaylistKeyData(profileId, workUnitId: workUnitId));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The playlists "filter" names, own ones first, each with what the reader's library shows of it. Needs @ProfileId.
        public static string Summaries(string filter, string limit) =>
            $"""
            WITH lists AS MATERIALIZED (
                SELECT
                    playlist.*,
                    playlist."ProfileId" = @ProfileId AS "IsOwn"
                FROM
                    "MusicPlaylists" AS playlist
                WHERE
                    {filter}
                ORDER BY
                    "IsOwn" DESC,
                    playlist."Name",
                    playlist."Id"
                {limit}
            ), songs AS MATERIALIZED (
                SELECT
                    song."PlaylistId",
                    song."WorkId",
                    song."WorkUnitId",
                    song."SortOrder"
                FROM
                    "MusicPlaylistSongs" AS song
                WHERE
                    song."PlaylistId" = ANY(ARRAY(SELECT lists."Id" FROM lists))
            ), visible AS MATERIALIZED (
                SELECT
                    profileWork."WorkId"
                FROM
                    "ProfileWorks" AS profileWork
                WHERE
                    profileWork."ProfileId" = @ProfileId
                    AND profileWork."WorkId" = ANY(ARRAY(SELECT songs."WorkId" FROM songs))
            ), shown AS MATERIALIZED (
                SELECT
                    songs."PlaylistId",
                    songs."WorkId",
                    songs."SortOrder",
                    coalesce(best."DurationMs", unit."DurationMs") AS "DurationMs"
                FROM
                    songs
                    JOIN visible ON visible."WorkId" = songs."WorkId"
                    JOIN "WorkUnits" AS unit ON unit."Id" = songs."WorkUnitId"
                    LEFT JOIN LATERAL (
                        {MusicQueueLogic.PresentFile}
                        ORDER BY
                            file."BitRate" DESC NULLS LAST,
                            file."SizeBytes" DESC,
                            asset."Id"
                        LIMIT 1
                    ) AS best ON TRUE
            )
            SELECT
                lists."Id",
                lists."IsOwn",
                owner."DisplayName" AS "OwnerName",
                lists."Name",
                lists."IsShared",
                lists."Version",
                lists."CreatedAt",
                lists."UpdatedAt",
                (SELECT count(*)::integer FROM shown WHERE shown."PlaylistId" = lists."Id") AS "SongCount",
                (SELECT coalesce(sum(shown."DurationMs"), 0)::bigint FROM shown WHERE shown."PlaylistId" = lists."Id") AS "DurationMs",
                ARRAY(
                    SELECT
                        cover."Url"
                    FROM
                        (
                            SELECT
                                album."Place",
                                {MusicQueueLogic.Cover("album.\"WorkId\"")} AS "Url"
                            FROM
                                (SELECT shown."WorkId", min(shown."SortOrder") AS "Place" FROM shown WHERE shown."PlaylistId" = lists."Id" GROUP BY shown."WorkId") AS album
                        ) AS cover
                    WHERE
                        cover."Url" IS NOT NULL
                    ORDER BY
                        cover."Place"
                    LIMIT 4
                )::text[] AS "CoverUrls"
            FROM
                lists
                JOIN "Profiles" AS owner ON owner."Id" = lists."ProfileId"
            ORDER BY
                lists."IsOwn" DESC,
                lists."Name",
                lists."Id";
            """;

        public static PlaylistV1 Playlist(PlaylistSummaryRowData row) =>
            new(row.Id, row.Name, row.IsShared, row.IsOwn, row.OwnerName, row.SongCount, row.DurationMs, [.. row.CoverUrls.Select(url => MusicQueueLogic.CoverAddress(url)!)], row.Version, row.CreatedAt, row.UpdatedAt);

        public static async Task<long> CreatePlaylistAsync(this LogicContext ctx, long profileId, CreatePlaylistDataV1 data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "MusicPlaylists" ("ProfileId", "Name", "IsShared")
                VALUES
                    (@ProfileId, @Name, @IsShared)
                RETURNING
                    "Id",
                    "ProfileId",
                    "Name",
                    "IsShared",
                    "Version";
                """;
            sql.Parameters.Add(new PlaylistSaveData(profileId, null, data.Name, data.IsShared));
            return (await ctx.ReadRequiredAsync<PlaylistRowData>(sql, ct)).Id;
        }

        public static async Task<long> UpdatePlaylistAsync(this LogicContext ctx, long profileId, long playlistId, UpdatePlaylistDataV1 data, CancellationToken ct)
        {
            var playlist = await ctx.LockOwnPlaylistAsync(profileId, playlistId, ct);
            if (playlist.Version != data.Version)
            {
                throw new DataValidationException(nameof(data.Version), "outdated_version");
            }

            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "MusicPlaylists"
                SET
                    "Name" = @Name,
                    "IsShared" = @IsShared
                WHERE
                    "Id" = @PlaylistId;
                """;
            sql.Parameters.Add(new PlaylistSaveData(profileId, playlistId, data.Name, data.IsShared));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            return await ctx.TouchPlaylistAsync(profileId, playlist, ct);
        }

        public static async Task DeletePlaylistAsync(this LogicContext ctx, long profileId, long playlistId, CancellationToken ct)
        {
            await ctx.LockOwnPlaylistAsync(profileId, playlistId, ct);
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "MusicPlaylists"
                WHERE
                    "Id" = @PlaylistId;
                """;
            sql.Parameters.Add(new PlaylistKeyData(profileId, playlistId));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task<AddPlaylistSongsResultV1> AddToPlaylistAsync(this LogicContext ctx, long profileId, long playlistId, AddPlaylistSongsDataV1 data, CancellationToken ct)
        {
            var playlist = await ctx.LockOwnPlaylistAsync(profileId, playlistId, ct);
            var songs = await ctx.ReadSongIdsAsync(profileId, data.AlbumWorkId, data.WorkUnitIds, ct);
            var items = await ctx.ReadPlaylistSongsAsync(profileId, playlistId, ct);
            var held = items.Select(item => item.WorkUnitId).ToHashSet();
            var added = songs.Where(held.Add).ToArray();
            if (items.Count + added.Length > MusicPlaylistFields.MaximumSongs)
            {
                throw new DataValidationException(nameof(data.WorkUnitIds), "out_of_range");
            }

            if (added.Length == 0)
            {
                return new AddPlaylistSongsResultV1(0, playlist.Version);
            }

            var last = items.Count == 0 ? -1 : items[^1].SortOrder;
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "MusicPlaylistSongs" ("PlaylistId", "WorkId", "WorkUnitId", "SortOrder")
                SELECT
                    @PlaylistId,
                    unit."WorkId",
                    unit."Id",
                    added."SortOrder"
                FROM
                    unnest(@Ids, @SortOrders) AS added("WorkUnitId", "SortOrder")
                    JOIN "WorkUnits" AS unit ON unit."Id" = added."WorkUnitId";
                """;
            sql.Parameters.Add(new PlaylistOrderData(playlistId, added, [.. Enumerable.Range(last + 1, added.Length)]));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            return new AddPlaylistSongsResultV1(added.Length, await ctx.TouchPlaylistAsync(profileId, playlist, ct));
        }

        public static async Task<long> RemoveFromPlaylistAsync(this LogicContext ctx, long profileId, long playlistId, long itemId, CancellationToken ct)
        {
            var playlist = await ctx.LockOwnPlaylistAsync(profileId, playlistId, ct);
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "MusicPlaylistSongs"
                WHERE
                    "Id" = @ItemId
                    AND "PlaylistId" = @PlaylistId;
                """;
            sql.Parameters.Add(new PlaylistSongParametersV1(playlistId, itemId));
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) == 0)
            {
                throw new KeyNotFoundException("The playlist item was not found.");
            }

            return await ctx.TouchPlaylistAsync(profileId, playlist, ct);
        }

        // The item goes before another one; without one to the end.
        public static async Task<long> MoveInPlaylistAsync(this LogicContext ctx, long profileId, long playlistId, long itemId, long? beforeItemId, CancellationToken ct)
        {
            var playlist = await ctx.LockOwnPlaylistAsync(profileId, playlistId, ct);
            var order = (await ctx.ReadPlaylistSongsAsync(profileId, playlistId, ct)).Select(item => item.Id).ToList();
            if (!order.Contains(itemId))
            {
                throw new KeyNotFoundException("The playlist item was not found.");
            }

            if (beforeItemId is { } before && (before == itemId || !order.Contains(before)))
            {
                throw new DataValidationException(nameof(beforeItemId), "unknown_reference");
            }

            order.Remove(itemId);
            order.Insert(beforeItemId is { } target ? order.IndexOf(target) : order.Count, itemId);
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "MusicPlaylistSongs" AS item
                SET
                    "SortOrder" = changed."SortOrder"
                FROM
                    unnest(@Ids, @SortOrders) AS changed("Id", "SortOrder")
                WHERE
                    item."Id" = changed."Id"
                    AND item."PlaylistId" = @PlaylistId;
                """;
            sql.Parameters.Add(new PlaylistOrderData(playlistId, [.. order], [.. Enumerable.Range(0, order.Count)]));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            return await ctx.TouchPlaylistAsync(profileId, playlist, ct);
        }

        // Somebody else's private playlist does not exist for the reader.
        public static async Task<PlaylistRowData> ReadPlaylistAsync(this LogicContext ctx, long profileId, long playlistId, bool isLocked, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    "Id",
                    "ProfileId",
                    "Name",
                    "IsShared",
                    "Version"
                FROM
                    "MusicPlaylists"
                WHERE
                    "Id" = @PlaylistId
                    AND ("ProfileId" = @ProfileId OR "IsShared")
                {(isLocked ? "FOR UPDATE" : "")};
                """;
            sql.Parameters.Add(new PlaylistKeyData(profileId, playlistId));
            return (isLocked ? await ctx.ReadOptionalAsync<PlaylistRowData>(sql, ct) : await ctx.ReadSql.ReadOptionalAsync<PlaylistRowData>(sql, ct)) ?? throw new KeyNotFoundException("The playlist was not found.");
        }

        private static async Task<PlaylistRowData> LockOwnPlaylistAsync(this LogicContext ctx, long profileId, long playlistId, CancellationToken ct)
        {
            var playlist = await ctx.ReadPlaylistAsync(profileId, playlistId, true, ct);
            return playlist.ProfileId == profileId ? playlist : throw new SecurityException("Only the owner changes a playlist.");
        }

        // In the playlist's order, with the songs the library does not show.
        private static async Task<List<PlaylistSongRowData>> ReadPlaylistSongsAsync(this LogicContext ctx, long profileId, long playlistId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    "Id",
                    "WorkUnitId",
                    "SortOrder"
                FROM
                    "MusicPlaylistSongs"
                WHERE
                    "PlaylistId" = @PlaylistId
                ORDER BY
                    "SortOrder",
                    "Id";
                """;
            sql.Parameters.Add(new PlaylistKeyData(profileId, playlistId));
            return [.. await ctx.ReadSql.ReadListAsync<PlaylistSongRowData>(sql, ct)];
        }

        private static async Task<long> TouchPlaylistAsync(this LogicContext ctx, long profileId, PlaylistRowData playlist, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "MusicPlaylists"
                SET
                    "Version" = "Version" + 1,
                    "UpdatedAt" = now()
                WHERE
                    "Id" = @PlaylistId;
                """;
            sql.Parameters.Add(new PlaylistKeyData(profileId, playlist.Id));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            return playlist.Version + 1;
        }
    }
}
