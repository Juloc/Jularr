using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Game.V1
{
    // The versions of a game: each present file of the work, whether the browser plays it, what its name says and which of the profile's saves belong to it.
    [ServiceEndpoint("GET", "/api/v1/games/works/{workId:long}/versions")]
    public sealed class ReadGameVersionsV1 : UserService<WorkParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<GameVersionV1>>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library", "Emulation");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            // Every game file of the work with a present file, its platform and dump name, the save set of that file and the game's progress.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    version."Id" AS "MediaAssetId",
                    file."RelativePath",
                    named."Name" AS "DumpName",
                    platform."Name" AS "PlatformName",
                    platform."IgdbId",
                    saved."GameSaveId",
                    saved."SavedAt",
                    coalesce(saved."IsSaveLinked", FALSE) AS "IsSaveLinked",
                    CASE WHEN progress."ProgressPositionTypeId" = 3 THEN coalesce(progress."PositionMs", 0) ELSE 0 END AS "PlayedMs",
                    CASE WHEN progress."ProgressPositionTypeId" = 3 AND progress."PositionMs" > 0 THEN progress."UpdatedAt" END AS "PlayedAt"
                FROM
                    "MediaAssets" AS version
                    JOIN LATERAL (
                        SELECT
                            candidate."RelativePath",
                            candidate."Sha1"
                        FROM
                            "StoredFiles" AS candidate
                        WHERE
                            candidate."MediaAssetId" = version."Id"
                            AND candidate."MissingSince" IS NULL
                        ORDER BY
                """ + " " + GameFileSetLogic.ServedOrder("candidate") + "\n" +
                """
                        LIMIT 1
                    ) AS file ON TRUE
                    LEFT JOIN "GameReleases" AS release ON release."WorkVersionId" = version."WorkVersionId"
                """ + "\n" + GamePlayLogic.PlatformOfFile +
                """
                    LEFT JOIN LATERAL (
                        SELECT
                            rom."Name"
                        FROM
                            "GameRoms" AS rom
                        WHERE
                            rom."Sha1" = file."Sha1"
                        ORDER BY
                            rom."GameRomCatalogId"
                        LIMIT 1
                    ) AS named ON TRUE
                    LEFT JOIN LATERAL (
                """ + "\n" + GamePlayLogic.SaveOfAsset.Replace("@MediaAssetId", "version.\"Id\"", StringComparison.Ordinal) +
                """
                        SELECT
                            fitting."Id" AS "GameSaveId",
                            (SELECT max(entry."UpdatedAt") FROM "GameSaveEntries" AS entry WHERE entry."GameSaveId" = fitting."Id") AS "SavedAt",
                            EXISTS (SELECT 1 FROM "GameSaves" AS own WHERE own."Id" = fitting."Id" AND own."MediaAssetId" = version."Id") AS "IsSaveLinked"
                        FROM
                            fitting
                    ) AS saved ON TRUE
                    LEFT JOIN "MediaProgress" AS progress ON progress."ProfileId" = @ProfileId
                        AND progress."WorkId" = version."WorkId"
                        AND progress."WorkUnitId" IS NOT DISTINCT FROM version."WorkUnitId"
                WHERE
                    version."WorkId" = @WorkId
                    AND version."MediaAssetTypeId" = 5
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."WorkId" = version."WorkId" AND visible."ProfileId" = @ProfileId)
                ORDER BY
                    version."Id"
                LIMIT 50;
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            var rows = await Context.ReadSql.ReadListAsync<GameVersionData>(sql, CancellationToken);
            return new BaseDataList<GameVersionV1>(rows.Select(Describe));
        }

        private static GameVersionV1 Describe(GameVersionData row)
        {
            var file = Path.GetFileName(row.RelativePath);
            // the verified dump names the release; a file without one by its own name
            var release = GameRomName.Parse(row.DumpName ?? file);
            return new GameVersionV1(row.MediaAssetId, file, row.PlatformName, GameRomMatching.Played(row.IgdbId, file)?.Emulator, release.Regions, release.Languages, release.Revision,
                row.GameSaveId, row.SavedAt, row.IsSaveLinked, row.PlayedMs, row.PlayedAt);
        }
    }
}
