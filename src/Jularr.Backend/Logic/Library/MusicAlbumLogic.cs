using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Library
{
    // Unassigned files of a library and the albums their tags name.
    internal static class MusicAlbumLogic
    {
        public static Task<IReadOnlyList<StoredFileCandidateData>> ReadUnassignedFilesAsync(this LogicContext ctx, StoredFileCursorData cursor, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id",
                    file."RelativePath",
                    file."SizeBytes",
                    file."ModifiedAt",
                    NULL::bigint AS "WorkId"
                FROM
                    "StoredFiles" AS file
                WHERE
                    file."LibraryRootId" = @LibraryRootId
                    AND file."Id" > @AfterId
                    AND file."MediaAssetId" IS NULL
                    AND file."MissingSince" IS NULL
                    AND NOT file."IsSubtitle"
                ORDER BY
                    file."Id"
                LIMIT 100;
                """;
            sql.Parameters.Add(cursor);
            return ctx.ReadSql.ReadListAsync<StoredFileCandidateData>(sql, ct);
        }

        // Files that were assigned to an album without a song, by Jularr itself: what a person assigned stays where it is.
        public static Task<IReadOnlyList<StoredFileCandidateData>> ReadFilesWithoutSongAsync(this LogicContext ctx, StoredFileCursorData cursor, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id",
                    file."RelativePath",
                    file."SizeBytes",
                    file."ModifiedAt",
                    asset."WorkId"
                FROM
                    "StoredFiles" AS file
                    JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId"
                    JOIN "Works" AS work ON work."Id" = asset."WorkId"
                WHERE
                    file."LibraryRootId" = @LibraryRootId
                    AND file."Id" > @AfterId
                    AND file."MissingSince" IS NULL
                    AND NOT file."IsSubtitle"
                    AND work."MediaTypeId" = 6
                    AND asset."WorkUnitId" IS NULL
                    AND NOT asset."IsProtected"
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "ActivityEvents" AS event
                        WHERE
                            event."StoredFileId" = file."Id"
                            AND event."ActivityEventTypeId" = 7
                    )
                ORDER BY
                    file."Id"
                LIMIT 100;
                """;
            sql.Parameters.Add(cursor);
            return ctx.ReadSql.ReadListAsync<StoredFileCandidateData>(sql, ct);
        }

        public static Task<IReadOnlyList<MusicSongData>> ReadMusicSongsAsync(this LogicContext ctx, WorkIdData work, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    unit."Number"::integer AS "Number",
                    unit."DiscNumber"::integer AS "Disc",
                    unit."Title",
                    unit."RecordingId",
                    unit."DurationMs"
                FROM
                    "WorkUnits" AS unit
                WHERE
                    unit."WorkId" = @Id
                    AND unit."WorkUnitTypeId" = 5
                    AND unit."Number" = trunc(unit."Number")
                    -- Songs kept behind the edition are not expected from any file.
                    AND unit."Number" <= {MusicEditionLogic.LeftOverNumber}
                ORDER BY
                    unit."Number";
                """;
            sql.Parameters.Add(work);
            return ctx.ReadSql.ReadListAsync<MusicSongData>(sql, ct);
        }

        // The albums Jularr already has.
        public static Task<IReadOnlyList<MusicAlbumMatchData>> ReadMusicAlbumsAsync(this LogicContext ctx, MusicAlbumLookupData lookup, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    identity."Value" AS "ExternalId",
                    identity."WorkId"
                FROM
                    "WorkExternalIdentities" AS identity
                    JOIN "Works" AS work ON work."Id" = identity."WorkId"
                WHERE
                    identity."Namespace" = 'musicbrainz'
                    AND identity."Value" = ANY(@ExternalIds)
                    AND work."MediaTypeId" = 6;
                """;
            sql.Parameters.Add(lookup);
            return ctx.ReadSql.ReadListAsync<MusicAlbumMatchData>(sql, ct);
        }
    }
}
