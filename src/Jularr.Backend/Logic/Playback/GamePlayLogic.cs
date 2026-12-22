using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Playback
{
    // Saves and play time belong to the profile; only games of an emulated platform the profile sees are played.
    internal static class GamePlayLogic
    {
        // The one rule for which of the profile's save sets belongs to an asset, read by reading and writing: the save linked to it, else one of the
        // same platform and ROM hash, else one of the same platform and file name whose hash or the file's is unknown, whose game is this one or gone
        // and whose own file is gone.
        // Gives "target" (the asset the profile sees, with its served file) and "fitting" (the save set, if any).
        internal const string SaveOfAsset =
            """
            WITH target AS (
                SELECT
                    asset."Id" AS "MediaAssetId",
                    asset."WorkId",
                    release."GamePlatformId",
                    platform."IgdbId",
                    file."Sha1",
                    file."FileName"
                FROM
                    "MediaAssets" AS asset
                    LEFT JOIN "GameReleases" AS release ON release."WorkVersionId" = asset."WorkVersionId"
                    LEFT JOIN "GamePlatforms" AS platform ON platform."Id" = release."GamePlatformId"
                    LEFT JOIN LATERAL (
                        SELECT
                            candidate."Sha1",
                            substring(candidate."RelativePath" from '[^/]*$') AS "FileName"
                        FROM
                            "StoredFiles" AS candidate
                        WHERE
                            candidate."MediaAssetId" = asset."Id"
                        ORDER BY
                            candidate."MissingSince" IS NOT NULL,
                            candidate."Id"
                        LIMIT 1
                    ) AS file ON TRUE
                WHERE
                    asset."Id" = @MediaAssetId
                    AND asset."MediaAssetTypeId" = 5
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."WorkId" = asset."WorkId" AND visible."ProfileId" = @ProfileId)
            ),
            fitting AS (
                SELECT
                    candidate."Id"
                FROM
                    target
                    JOIN "GameSaves" AS candidate ON candidate."ProfileId" = @ProfileId
                        AND (candidate."MediaAssetId" = target."MediaAssetId"
                            OR (candidate."GamePlatformId" = target."GamePlatformId"
                                AND (candidate."RomSha1" = target."Sha1"
                                    OR ((candidate."RomSha1" IS NULL OR target."Sha1" IS NULL)
                                        AND lower(candidate."FileName") = lower(target."FileName")
                                        AND (candidate."WorkId" IS NULL OR candidate."WorkId" = target."WorkId")
                                        AND NOT EXISTS (
                                            SELECT 1 FROM "StoredFiles" AS own WHERE own."MediaAssetId" = candidate."MediaAssetId" AND own."MissingSince" IS NULL)))))
                ORDER BY
                    CASE
                        WHEN candidate."MediaAssetId" = target."MediaAssetId" THEN 1
                        WHEN candidate."RomSha1" = target."Sha1" THEN 2
                        ELSE 3
                    END,
                    candidate."UpdatedAt" DESC,
                    candidate."Id" DESC
                LIMIT 1
            )

            """;

        // Play time adds up in the game's progress; each report covers at most a few minutes.
        public static async Task RecordGamePlayAsync(this LogicContext ctx, GamePlayData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs")
                SELECT
                    @ProfileId,
                    asset."WorkId",
                    asset."WorkUnitId",
                    3,
                    @Seconds * 1000::bigint
                FROM
                    "MediaAssets" AS asset
                    JOIN "GameReleases" AS release ON release."WorkVersionId" = asset."WorkVersionId"
                    JOIN "GamePlatforms" AS platform ON platform."Id" = release."GamePlatformId"
                WHERE
                    asset."Id" = @MediaAssetId
                    AND asset."MediaAssetTypeId" = 5
                    AND platform."IgdbId" = ANY(@EmulatedPlatforms)
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."WorkId" = asset."WorkId" AND visible."ProfileId" = @ProfileId)
                ON CONFLICT ("ProfileId", "WorkId", "WorkUnitId") DO UPDATE
                SET
                    "ProgressPositionTypeId" = 3,
                    "PositionMs" = CASE WHEN "MediaProgress"."ProgressPositionTypeId" = 3 THEN coalesce("MediaProgress"."PositionMs", 0) ELSE 0 END + EXCLUDED."PositionMs",
                    "Locator" = NULL,
                    "Progression" = NULL,
                    "UpdatedAt" = now();
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new KeyNotFoundException("The game was not found.");
            }
        }
    }
}
