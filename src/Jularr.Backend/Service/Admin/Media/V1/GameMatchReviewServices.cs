using Jularr.Backend.Logic.Media;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.Admin.Media.V1
{
    [ServiceEndpoint("GET", "/api/v1/admin/games/matches")]
    public sealed class ReadGameMatchesV1 : AdminService<ReadGameMatchesParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<GameMatchV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadGameMatchesParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(ReadGameMatchesParametersV1 parameters, Type resultType) => new("media.read");
        protected override PageRequest GetPageRequest(ReadGameMatchesParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            // Oldest waiting games first, each with one of its files.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    work."Id" AS "WorkId",
                    work."CanonicalTitle",
                    served."FileName",
                    served."System",
                    ARRAY(SELECT (candidate ->> 'Id')::integer FROM jsonb_array_elements(match."Candidates") AS candidate) AS "CandidateIds",
                    ARRAY(SELECT coalesce(candidate ->> 'Title', '') FROM jsonb_array_elements(match."Candidates") AS candidate) AS "CandidateTitles",
                    ARRAY(SELECT coalesce(candidate ->> 'Year', '') FROM jsonb_array_elements(match."Candidates") AS candidate) AS "CandidateYears",
                    ARRAY(SELECT coalesce(candidate ->> 'Platforms', '') FROM jsonb_array_elements(match."Candidates") AS candidate) AS "CandidatePlatforms",
                    ARRAY(SELECT coalesce(candidate ->> 'Cover', '') FROM jsonb_array_elements(match."Candidates") AS candidate) AS "CandidateImages"
                FROM
                    "WorkIdentityMatches" AS match
                    JOIN "Works" AS work ON work."Id" = match."WorkId"
                    LEFT JOIN LATERAL (
                        SELECT
                            substring(file."RelativePath" from '[^/]*$') AS "FileName",
                            platform."Name" AS "System"
                        FROM
                            "MediaAssets" AS asset
                            JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id"
                            LEFT JOIN "GameReleases" AS release ON release."WorkVersionId" = asset."WorkVersionId"
                            LEFT JOIN "GamePlatforms" AS platform ON platform."Id" = release."GamePlatformId"
                        WHERE
                            asset."WorkId" = work."Id"
                            AND asset."MediaAssetTypeId" = 5
                        ORDER BY
                """ + " " + GameFileSetLogic.ServedOrder("file") + "\n" +
                """
                        LIMIT 1
                    ) AS served ON TRUE
                WHERE
                    match."Namespace" = 'igdb'
                    AND match."IdentityMatchStatusTypeId" = 2
                ORDER BY
                    match."CheckedAt",
                    work."Id"
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<GameMatchV1>(sql, CancellationToken);
        }
    }

    [ServiceEndpoint("POST", "/api/v1/admin/games/matches/{workId:long}")]
    public sealed class ResolveGameMatchV1 : AdminService<IdentityReviewParametersV1, ResolveGameMatchDataV1>
    {
        private readonly GameMetadata _games;
        private readonly GameMatcher _matcher;

        internal ResolveGameMatchV1(GameMetadata games, GameMatcher matcher)
        {
            _games = games;
            _matcher = matcher;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(IdentityReviewParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(IdentityReviewParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // Only a waiting game is decided; a dismissed one is not looked up again.
            var waiting = await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        EXISTS (
                            SELECT
                                1
                            FROM
                                "WorkIdentityMatches"
                            WHERE
                                "WorkId" = @Id
                                AND "Namespace" = 'igdb'
                                AND "IdentityMatchStatusTypeId" = 2
                        );
                    """;
                sql.Parameters.Add(new WorkIdData(Parameters.WorkId));
                return (bool)(await ctx.ReadSql.ExecuteScalarAsync(sql, ct))!;
            }, CancellationToken);
            if (!waiting)
            {
                throw new KeyNotFoundException("No match of this game waits for a decision.");
            }

            if (Data.IgdbId is not { } chosen)
            {
                await Context.ExecuteBatchAsync(async (ctx, ct) =>
                {
                    await GameMatcher.SaveAsync(ctx, Parameters.WorkId, IdentityMatchStatusType.Dismissed, "[]", true, ct);
                    return true;
                }, CancellationToken);
                return new UpdateResult(true);
            }

            var connection = await _games.ConnectAsync(Context, CancellationToken);
            var found = await _games.ReadAsync(connection, chosen.ToString(global::System.Globalization.CultureInfo.InvariantCulture), CancellationToken);
            var outcome = await _matcher.ApplyAsync(Context, connection, Parameters.WorkId, found, true, CancellationToken);
            if (outcome == GameMatchOutcome.Blocked)
            {
                throw new DataValidationException(nameof(Data.IgdbId), "in_use");
            }

            return new UpdateResult(outcome != GameMatchOutcome.Gone);
        }
    }
}
