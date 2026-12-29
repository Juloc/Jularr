using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Media
{
    internal static class GameMatchLogic
    {
        // The game that takes an IGDB entry, locked, while it still has none.
        public static Task<GameMatchTargetData?> LockUnmatchedGameAsync(this LogicContext ctx, long workId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    work."Id" AS "WorkId",
                    work."Version"
                FROM
                    "Works" AS work
                WHERE
                    work."Id" = @Id
                    AND work."MediaTypeId" = 7
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkExternalIdentities" AS identity
                        WHERE
                            identity."WorkId" = work."Id"
                            AND identity."Namespace" = 'igdb'
                    )
                FOR UPDATE OF work;
                """;
            sql.Parameters.Add(new WorkIdData(workId));
            return ctx.ReadOptionalAsync<GameMatchTargetData>(sql, ct);
        }

        // The game that holds an IGDB entry, locked for the files it may take.
        public static async Task<long?> LockGameOfEntryAsync(this LogicContext ctx, WorkIdentityData entry, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    work."Id"
                FROM
                    "WorkExternalIdentities" AS identity
                    JOIN "Works" AS work ON work."Id" = identity."WorkId"
                WHERE
                    identity."Namespace" = @Namespace
                    AND identity."Value" = @Value
                    AND work."MediaTypeId" = 7
                FOR UPDATE OF work;
                """;
            sql.Parameters.Add(entry);
            return (await ctx.ReadOptionalAsync<WorkIdData>(sql, ct))?.Id;
        }

        // What a person set on a game, and anything a game never has, does not move into another game: the merge would lose it.
        public static async Task<bool> CanMergeGameAsync(this LogicContext ctx, long workId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    NOT (
                        work."Version" > 1
                        OR work."IsMediaSubtypeManual"
                        OR work."IsFranchiseManual"
                        OR EXISTS (SELECT 1 FROM "WorkExternalIdentities" AS identity WHERE identity."WorkId" = work."Id")
                        OR EXISTS (SELECT 1 FROM "WorkTitles" AS title WHERE title."WorkId" = work."Id" AND title."IsManual" AND title."UiLocaleId" IS NOT NULL)
                        OR EXISTS (SELECT 1 FROM "WorkMetadataFacts" AS fact WHERE fact."WorkId" = work."Id" AND fact."IsManual")
                        OR EXISTS (SELECT 1 FROM "WorkUnits" AS unit WHERE unit."WorkId" = work."Id")
                    )
                FROM
                    "Works" AS work
                WHERE
                    work."Id" = @Id;
                """;
            sql.Parameters.Add(new WorkIdData(workId));
            return (bool)(await ctx.ReadSql.ExecuteScalarAsync(sql, ct))!;
        }

        // One game goes into another: its files with their platforms, the saves, play sessions, play time and finished mark of every profile, tags and history;
        // lists, collections, requests, wanted entries and notifications move as for any two Works that are one title. Runs in the caller's transaction.
        public static async Task MergeGameIntoAsync(this LogicContext ctx, long keptWorkId, long workId, CancellationToken ct)
        {
            var merge = new AnimePlaceholderMergeData(keptWorkId, [workId]);
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    version."Id"
                FROM
                    "WorkVersions" AS version
                WHERE
                    version."WorkId" = @Id
                ORDER BY
                    version."Id";
                """;
            sql.Parameters.Add(new WorkIdData(workId));

            // A version cannot change its Work while files hang on it, so each gets a twin at the kept game and its files move there. The files keep their ids.
            foreach (var version in await ctx.Sql.ReadListAsync<WorkIdData>(sql, ct))
            {
                sql = new SqlStatement();
                sql.Statement =
                    """
                    WITH old AS (
                        SELECT
                            version."Id",
                            version."Name" AS "VersionName",
                            version."CreatedAt",
                            edition."Name",
                            edition."LanguageCode",
                            edition."EditionFormatId"
                        FROM
                            "WorkVersions" AS version
                            JOIN "WorkEditions" AS edition ON edition."Id" = version."WorkEditionId"
                        WHERE
                            version."Id" = @Id
                    ), edition AS (
                        INSERT INTO
                            "WorkEditions" ("WorkId", "Name", "LanguageCode", "EditionFormatId")
                        SELECT
                            @KeptWorkId,
                            old."Name",
                            old."LanguageCode",
                            old."EditionFormatId"
                        FROM
                            old
                        ON CONFLICT ("WorkId", "Name", "LanguageCode", "EditionFormatId") DO UPDATE
                        SET
                            "WorkId" = EXCLUDED."WorkId"
                        RETURNING
                            "Id"
                    ), moved AS (
                        INSERT INTO
                            "WorkVersions" ("WorkId", "WorkEditionId", "Name", "CreatedAt")
                        SELECT
                            @KeptWorkId,
                            edition."Id",
                            old."VersionName",
                            old."CreatedAt"
                        FROM
                            old
                            CROSS JOIN edition
                        RETURNING
                            "Id"
                    ), released AS (
                        INSERT INTO
                            "GameReleases" ("WorkVersionId", "GamePlatformId")
                        SELECT
                            moved."Id",
                            release."GamePlatformId"
                        FROM
                            "GameReleases" AS release
                            CROSS JOIN moved
                        WHERE
                            release."WorkVersionId" = @Id
                    )
                    UPDATE
                        "MediaAssets" AS asset
                    SET
                        "WorkId" = @KeptWorkId,
                        "WorkVersionId" = moved."Id"
                    FROM
                        moved
                    WHERE
                        asset."WorkVersionId" = @Id;
                    """;
                sql.Parameters.Add(new GameVersionMoveData(version.Id, keptWorkId));
                await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            }

            // Who has played both has one row: the times add up, the newer last play and a finished mark stay.
            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "MediaProgress" AS kept
                SET
                    "ProgressPositionTypeId" = CASE WHEN moved."ProgressPositionTypeId" = 3 THEN 3 ELSE kept."ProgressPositionTypeId" END,
                    "PositionMs" = CASE
                        WHEN moved."ProgressPositionTypeId" <> 3 THEN kept."PositionMs"
                        WHEN kept."ProgressPositionTypeId" = 3 THEN coalesce(kept."PositionMs", 0) + coalesce(moved."PositionMs", 0)
                        ELSE moved."PositionMs"
                    END,
                    "IsCompleted" = kept."IsCompleted" OR moved."IsCompleted",
                    "CompletedAt" = least(kept."CompletedAt", moved."CompletedAt"),
                    "UpdatedAt" = greatest(kept."UpdatedAt", moved."UpdatedAt")
                FROM
                    "MediaProgress" AS moved
                WHERE
                    kept."WorkId" = @SeriesWorkId
                    AND kept."WorkUnitId" IS NULL
                    AND moved."WorkId" = ANY(@PlaceholderWorkIds)
                    AND moved."WorkUnitId" IS NULL
                    AND moved."ProfileId" = kept."ProfileId";

                UPDATE
                    "GamePlaySessions"
                SET
                    "WorkId" = @SeriesWorkId
                WHERE
                    "WorkId" = ANY(@PlaceholderWorkIds);

                UPDATE
                    "GameSaves"
                SET
                    "WorkId" = @SeriesWorkId
                WHERE
                    "WorkId" = ANY(@PlaceholderWorkIds);

                INSERT INTO
                    "WorkTags" ("WorkId", "TagId")
                SELECT
                    @SeriesWorkId,
                    tag."TagId"
                FROM
                    "WorkTags" AS tag
                WHERE
                    tag."WorkId" = ANY(@PlaceholderWorkIds)
                ON CONFLICT DO NOTHING;

                UPDATE
                    "ActivityEvents"
                SET
                    "WorkId" = @SeriesWorkId
                WHERE
                    "WorkId" = ANY(@PlaceholderWorkIds);
                """;
            sql.Parameters.Add(merge);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            await ctx.MergeWorksIntoAsync(merge, ct);
        }
    }
}
