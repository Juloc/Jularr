using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Game.V1
{
    // The games the profile played, newest first: those to go on with, or all of them.
    [ServiceEndpoint("GET", "/api/v1/games/recent")]
    public sealed class ReadRecentGamesV1 : UserService<RecentGamesParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<RecentGameV1>>()];
        protected override ModuleRequirement GetInstanceModules(RecentGamesParametersV1 parameters) => ModuleRequirement.All("Library", "Emulation");
        protected override ServicePermission GetPermission(RecentGamesParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            // Play time, last play and the finished mark come from the game's progress, which also knows games played before sessions were kept.
            // Per game one file the browser plays: the last session's, else the one with the newest save, else the first.
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH played AS (
                    SELECT
                        progress."WorkId",
                        sum(coalesce(progress."PositionMs", 0))::bigint AS "PlayedMs",
                        max(progress."UpdatedAt") AS "PlayedAt",
                        bool_or(progress."IsCompleted") AS "IsFinished",
                        max(progress."ContinueHiddenAt") AS "ContinueHiddenAt"
                    FROM
                        "MediaProgress" AS progress
                    WHERE
                        progress."ProfileId" = @ProfileId
                        AND progress."ProgressPositionTypeId" = 3
                        AND progress."PositionMs" > 0
                    GROUP BY
                        progress."WorkId"
                )
                SELECT
                    played."WorkId",
                    seen."Title",
                    choice."MediaAssetId",
                    choice."System",
                    played."PlayedMs",
                    played."PlayedAt",
                    played."IsFinished",
                    state."EntryId" AS "StateEntryId",
                    state."HasPicture" AS "HasStatePicture"
                FROM
                    played
                    JOIN LATERAL (
                        SELECT
                            visible."Title"
                        FROM
                            "ProfileWorks" AS visible
                        WHERE
                            visible."WorkId" = played."WorkId"
                            AND visible."ProfileId" = @ProfileId
                            AND visible."MediaTypeId" = 7
                            AND NOT visible."IsHidden"
                        LIMIT 1
                    ) AS seen ON TRUE
                    JOIN LATERAL (
                        SELECT
                            version."Id" AS "MediaAssetId",
                            platform."Name" AS "System",
                            saved."GameSaveId"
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
                """ + "\n" + GamePlayLogic.SaveOfAsset.Replace("@MediaAssetId", "version.\"Id\"", StringComparison.Ordinal) +
                """
                                SELECT
                                    fitting."Id" AS "GameSaveId",
                                    (SELECT max(entry."UpdatedAt") FROM "GameSaveEntries" AS entry WHERE entry."GameSaveId" = fitting."Id") AS "SavedAt"
                                FROM
                                    fitting
                            ) AS saved ON TRUE
                        WHERE
                            version."WorkId" = played."WorkId"
                            AND version."MediaAssetTypeId" = 5
                            AND
                """ + " " + GamePlayLogic.Played("platform.\"IgdbId\"", "file.\"RelativePath\"") + "\n" +
                """
                        ORDER BY
                            coalesce(version."Id" = (
                                SELECT
                                    session."MediaAssetId"
                                FROM
                                    "GamePlaySessions" AS session
                                WHERE
                                    session."ProfileId" = @ProfileId
                                    AND session."WorkId" = played."WorkId"
                                ORDER BY
                                    session."LastSeenAt" DESC,
                                    session."Id" DESC
                                LIMIT 1
                            ), FALSE) DESC,
                            saved."SavedAt" DESC NULLS LAST,
                            version."Id"
                        LIMIT 1
                    ) AS choice ON TRUE
                    LEFT JOIN LATERAL (
                        SELECT
                            entry."Id" AS "EntryId",
                            entry."Picture" IS NOT NULL AS "HasPicture"
                        FROM
                            "GameSaveEntries" AS entry
                        WHERE
                            entry."GameSaveId" = choice."GameSaveId"
                            AND entry."GameSaveTypeId" = 2
                        ORDER BY
                            entry."UpdatedAt" DESC,
                            entry."Id" DESC
                        LIMIT 1
                    ) AS state ON TRUE
                WHERE
                    NOT @Unfinished
                    OR NOT played."IsFinished"
                        AND (played."ContinueHiddenAt" IS NULL OR played."PlayedAt" > played."ContinueHiddenAt")
                ORDER BY
                    played."PlayedAt" DESC,
                    played."WorkId" DESC
                LIMIT @Limit;
                """;
            sql.Parameters.Add(new RecentGamesData(Auth.ProfileId!.Value, Parameters.Unfinished, Parameters.Limit, GameRomMatching.EmulatedPlatforms));
            return new BaseDataList<RecentGameV1>(await Context.ReadSql.ReadListAsync<RecentGameV1>(sql, CancellationToken));
        }
    }

    [ServiceEndpoint("GET", "/api/v1/games/works/{workId:long}/sessions")]
    public sealed class ReadGameSessionsV1 : UserService<GameSessionsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<GameSessionV1>>()];
        protected override ModuleRequirement GetInstanceModules(GameSessionsParametersV1 parameters) => ModuleRequirement.All("Library", "Emulation");
        protected override ServicePermission GetPermission(GameSessionsParametersV1 parameters, Type resultType) => new("profile.playback");
        protected override PageRequest GetPageRequest(GameSessionsParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            // The profile's own sessions of a game it sees, newest first.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    session."StartedAt",
                    session."PlayedMs",
                    platform."Name" AS "System"
                FROM
                    "GamePlaySessions" AS session
                    LEFT JOIN "GamePlatforms" AS platform ON platform."Id" = session."GamePlatformId"
                WHERE
                    session."ProfileId" = @ProfileId
                    AND session."WorkId" = @WorkId
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."WorkId" = session."WorkId" AND visible."ProfileId" = @ProfileId)
                ORDER BY
                    session."LastSeenAt" DESC,
                    session."Id" DESC
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new GameSessionsData(Auth.ProfileId!.Value, Parameters.WorkId));
            sql.Page = Page;
            var rows = await Context.ReadSql.ReadPageAsync<GameSessionV1>(sql, CancellationToken);
            return new PageResult<GameSessionV1>(rows.Items, Page);
        }
    }
}
