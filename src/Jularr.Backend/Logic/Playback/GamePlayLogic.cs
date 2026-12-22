using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;

namespace Jularr.Backend.Logic.Playback
{
    // Saves and play time belong to the profile; only games of an emulated platform the profile sees are played.
    internal static class GamePlayLogic
    {
        // The verified dump of a game's file ("file"."Sha1"): as in the games files list, it names the platform of a file whose game has none ("release" is joined).
        public const string DumpOfFile =
            """
                    LEFT JOIN LATERAL (
                        SELECT
                            catalog."GamePlatformId"
                        FROM
                            "GameRoms" AS rom
                            JOIN "GameRomCatalogs" AS catalog ON catalog."Id" = rom."GameRomCatalogId"
                        WHERE
                            rom."Sha1" = file."Sha1"
                        ORDER BY
                            rom."GameRomCatalogId"
                        LIMIT 1
                    ) AS dump ON TRUE

            """;

        public const string PlatformOfFile = DumpOfFile +
            """
                    LEFT JOIN "GamePlatforms" AS platform ON platform."Id" = coalesce(release."GamePlatformId", dump."GamePlatformId")

            """;

        /// <summary>
        /// GameRomMatching.Played as a condition: a known platform has to be an emulated one (@EmulatedPlatforms), without one the extension of the file's name decides.
        /// The extensions are the constants of GameRomMatching, never input.
        /// </summary>
        public static string Played(string igdbId, string fileName) =>
            $"({igdbId} = ANY(@EmulatedPlatforms) OR {igdbId} IS NULL AND lower(substring({fileName} from '[.][^./]*$')) IN ({Extensions}))";

        private static readonly (string Extension, RetroSystem System)[] ByExtension =
            [.. GameRomMatching.Systems.SelectMany(system => system.Extensions.Select(extension => (extension, system))).OrderBy(item => item.extension, StringComparer.Ordinal)];

        private static readonly string Extensions = string.Join(", ", ByExtension.Select(item => $"'{item.Extension}'"));

        // The platform rows of the systems, as a table of extension, IGDB id, name and abbreviation: constants of GameRomMatching.
        private static readonly string Systems = string.Join(", ", ByExtension.Select(item => $"({Quoted(item.Extension)}, {item.System.IgdbId}, {Quoted(item.System.Name)}, {Quoted(item.System.Abbreviation)})"));

        private static string Quoted(string constant) => "'" + constant.Replace("'", "''", StringComparison.Ordinal) + "'";

        private static readonly string PlatformByExtension =
            "(SELECT named.\"Id\" FROM \"GamePlatforms\" AS named JOIN (VALUES " + Systems + ") AS system(extension, igdb, name, abbreviation) ON system.igdb = named.\"IgdbId\" " +
            "WHERE system.extension = lower(substring(file.\"FileName\" from '[.][^./]*$')))";

        /// <summary>A file whose platform nothing names is saved under the platform of its extension: that row is made when it is missing. Runs after <see cref="SaveOfAsset"/>.</summary>
        public static readonly string NamePlatformByExtension =
            "INSERT INTO \"GamePlatforms\" (\"IgdbId\", \"Name\", \"Abbreviation\") SELECT system.igdb, system.name, system.abbreviation FROM target " +
            "JOIN (VALUES " + Systems + ") AS system(extension, igdb, name, abbreviation) ON system.extension = lower(substring(target.\"FileName\" from '[.][^./]*$')) " +
            "WHERE target.\"GamePlatformId\" IS NULL ON CONFLICT (\"IgdbId\") DO NOTHING;";

        // The one rule for which of the profile's save sets belongs to an asset, read by reading and writing: the save linked to it, else one of the
        // same platform and ROM hash, else one of the same platform and file name whose hash or the file's is unknown, whose game is this one or gone
        // and whose own file is gone.
        // Gives "target" (the asset the profile sees, with its served file) and "fitting" (the save set, if any).
        internal static readonly string SaveOfAsset =
            """
            WITH target AS (
                SELECT
                    asset."Id" AS "MediaAssetId",
                    asset."WorkId",
                    platform."Id" AS "GamePlatformId",
                    platform."IgdbId",
                    file."Sha1",
                    file."FileName"
                FROM
                    "MediaAssets" AS asset
                    LEFT JOIN "GameReleases" AS release ON release."WorkVersionId" = asset."WorkVersionId"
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
            """ + "\n" + DumpOfFile +
            """
                    LEFT JOIN "GamePlatforms" AS platform ON platform."Id" = coalesce(release."GamePlatformId", dump."GamePlatformId",
            """ + " " + PlatformByExtension + ")\n" +
            """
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
                    LEFT JOIN "GameReleases" AS release ON release."WorkVersionId" = asset."WorkVersionId"
                    LEFT JOIN LATERAL (
                        SELECT
                            candidate."RelativePath",
                            candidate."Sha1"
                        FROM
                            "StoredFiles" AS candidate
                        WHERE
                            candidate."MediaAssetId" = asset."Id"
                        ORDER BY
                            candidate."MissingSince" IS NOT NULL,
                            candidate."Id"
                        LIMIT 1
                    ) AS file ON TRUE
                """ + "\n" + PlatformOfFile +
                """
                WHERE
                    asset."Id" = @MediaAssetId
                    AND asset."MediaAssetTypeId" = 5
                    AND
                """ + " " + Played("platform.\"IgdbId\"", "file.\"RelativePath\"") + "\n" +
                """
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
