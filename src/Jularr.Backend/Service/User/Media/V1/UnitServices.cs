using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Media.V1
{
    // The volumes, chapters and tracks of a title with what is here of them and how far this profile is; episodes come season by season (ReadWorkEpisodesV1).
    [ServiceEndpoint("GET", "/api/v1/works/{workId:long}/units")]
    public sealed class ReadWorkUnitsV1 : UserService<WorkParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<WorkUnitItemV1>>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // Here when it has a present file, the text before the audio of the same volume; stored inventory only.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    unit."Id",
                    unit."WorkUnitTypeId",
                    unit."Number",
                    parent."Number" AS "ParentUnitNumber",
                    unit."DiscNumber"::integer AS "DiscNumber",
                    unit."Title",
                    unit."Overview",
                    unit."ImageUrl",
                    unit."ReleasedOn",
                    playable."Id" AS "MediaAssetId",
                    playable."MediaAssetTypeId",
                    CASE WHEN progress."ProgressPositionTypeId" = 1 THEN progress."PositionMs" END AS "ResumePositionMs",
                    coalesce(playable."DurationMs", unit."DurationMs") AS "DurationMs",
                    progress."Progression",
                    coalesce(progress."IsCompleted", FALSE) AS "IsCompleted",
                    CASE
                        WHEN playable."Id" IS NOT NULL THEN 3
                        WHEN unit."IsMonitored" AND EXISTS (SELECT 1 FROM "WantedItems" AS wanted WHERE wanted."WorkId" = unit."WorkId" AND NOT wanted."IsPaused") THEN 2
                        ELSE 1
                    END::smallint AS "MediaStateTypeId",
                    coalesce(unit."ReleasedOn" > current_date, FALSE) AS "IsUpcoming"
                FROM
                    "WorkUnits" AS unit
                    LEFT JOIN "WorkUnits" AS parent ON parent."Id" = unit."ParentWorkUnitId"
                    LEFT JOIN LATERAL (
                        SELECT
                            asset."Id",
                            asset."MediaAssetTypeId",
                            max(file."DurationMs") AS "DurationMs"
                        FROM
                            "MediaAssets" AS asset
                            JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                        WHERE
                            asset."WorkId" = unit."WorkId"
                            AND asset."WorkUnitId" = unit."Id"
                        GROUP BY
                            asset."Id"
                        ORDER BY
                            asset."MediaAssetTypeId" = 2,
                            asset."Id"
                        LIMIT 1
                    ) AS playable ON TRUE
                    LEFT JOIN "MediaProgress" AS progress ON progress."ProfileId" = @ProfileId
                        AND progress."WorkId" = unit."WorkId"
                        AND progress."WorkUnitId" = unit."Id"
                WHERE
                    unit."WorkId" = @WorkId
                    AND unit."WorkUnitTypeId" IN (3, 4, 5)
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."ProfileId" = @ProfileId AND visible."WorkId" = @WorkId)
                ORDER BY
                    unit."WorkUnitTypeId",
                    unit."DiscNumber" NULLS FIRST,
                    parent."Number" NULLS LAST,
                    unit."Number"
                LIMIT 5000;
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            return new BaseDataList<WorkUnitItemV1>(await Context.ReadSql.ReadListAsync<WorkUnitItemV1>(sql, CancellationToken));
        }
    }

    // The languages and the best picture over every file of a title, in one read however many files it has.
    [ServiceEndpoint("GET", "/api/v1/works/{workId:long}/languages")]
    public sealed class ReadWorkLanguagesV1 : UserService<WorkParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<WorkLanguagesV1>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH files AS MATERIALIZED (
                    SELECT
                        file."Id",
                        version."WorkEditionId"
                    FROM
                        "MediaAssets" AS asset
                        JOIN "WorkVersions" AS version ON version."Id" = asset."WorkVersionId"
                        JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL
                    WHERE
                        asset."WorkId" = @WorkId
                        AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."ProfileId" = @ProfileId AND visible."WorkId" = @WorkId)
                ), tracks AS MATERIALIZED (
                    SELECT DISTINCT
                        track."MediaTrackTypeId",
                        track."Language",
                        track."Height"
                    FROM
                        files
                        JOIN "MediaTracks" AS track ON track."StoredFileId" = files."Id"
                )
                SELECT
                    ARRAY(SELECT DISTINCT "Language" FROM tracks WHERE "MediaTrackTypeId" = 2 AND "Language" IS NOT NULL ORDER BY "Language") AS "AudioLanguages",
                    ARRAY(SELECT DISTINCT "Language" FROM tracks WHERE "MediaTrackTypeId" = 3 AND "Language" IS NOT NULL ORDER BY "Language") AS "SubtitleLanguages",
                    ARRAY(
                        SELECT DISTINCT
                            edition."LanguageCode"
                        FROM
                            "WorkEditions" AS edition
                        WHERE
                            edition."LanguageCode" IS NOT NULL
                            AND edition."Id" IN (SELECT "WorkEditionId" FROM files)
                        ORDER BY
                            edition."LanguageCode"
                    ) AS "EditionLanguages",
                    (SELECT max("Height") FROM tracks WHERE "MediaTrackTypeId" = 1) AS "Height";
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            return await Context.ReadSql.ReadRequiredAsync<WorkLanguagesV1>(sql, CancellationToken);
        }
    }

    // Marks a title, a unit or everything up to a unit, and answers with what taking it back needs (UndoWorkMarkV1).
    [ServiceEndpoint("PUT", "/api/v1/works/{workId:long}/marks")]
    public sealed class MarkWorkV1 : UserService<WorkParametersV1, MarkWorkDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<WorkMarkV1>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnUpdate() =>
            await Context.MarkAsync(new ProgressChangeData(Auth.ProfileId!.Value, Parameters.WorkId, Data.WorkUnitId), Data.IsUpTo, CancellationToken);
    }

    // Takes one mark back: what it finished is open again, what was finished before it stays, and the place the profile was at returns.
    [ServiceEndpoint("PUT", "/api/v1/works/{workId:long}/marks/undo")]
    public sealed class UndoWorkMarkV1 : UserService<WorkParametersV1, UndoWorkMarkDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            await Context.UndoMarkAsync(new ProgressChangeData(Auth.ProfileId!.Value, Parameters.WorkId, Data.StartedUnitId), Data, CancellationToken);
            return new UpdateResult(true);
        }
    }
}
