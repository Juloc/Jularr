using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Igdb;

namespace Jularr.Backend.Service.System.Media.V1
{
    // A game the scan named by its file finds its IGDB entry, a few per pass; without a clear one it waits for a person.
    public sealed class MatchGamesV1 : SystemService<MediaMatchParametersV1, NoData>
    {
        private const int PassSize = 3;
        private readonly GameMetadata _games;
        private readonly GameMatcher _matcher;

        internal MatchGamesV1(GameMetadata games, GameMatcher matcher)
        {
            _games = games;
            _matcher = matcher;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(MediaMatchParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MediaMatchParametersV1 parameters, Type resultType) => new("system.media");

        // True while this pass decided a game, so the caller goes on; every decided game leaves the due ones.
        protected override async Task<IServiceOutput> OnExecute()
        {
            // A game in the library without an IGDB entry that nobody edited (only a person's edit raises a game's version), not asked before or
            // without a hit 30 days ago.
            var waiting = await Context.ExecuteBatchAsync((ctx, ct) =>
            {
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        work."Id" AS "WorkId",
                        work."CanonicalTitle",
                        ARRAY(
                            SELECT DISTINCT
                                platform."IgdbId"
                            FROM
                                "MediaAssets" AS asset
                                JOIN "GameReleases" AS release ON release."WorkVersionId" = asset."WorkVersionId"
                                JOIN "GamePlatforms" AS platform ON platform."Id" = release."GamePlatformId"
                            WHERE
                                asset."WorkId" = work."Id"
                                AND platform."IgdbId" IS NOT NULL
                        ) AS "IgdbPlatformIds"
                    FROM
                        "Works" AS work
                        LEFT JOIN "WorkIdentityMatches" AS match ON match."WorkId" = work."Id" AND match."Namespace" = 'igdb'
                    WHERE
                        work."MediaTypeId" = 7
                        AND work."Version" = 1
                        AND NOT work."IsMediaSubtypeManual"
                        AND (match."Id" IS NULL OR match."IdentityMatchStatusTypeId" = 3 AND match."CheckedAt" < now() - interval '30 days')
                        AND EXISTS (SELECT 1 FROM "WorkLibraryRelations" AS library WHERE library."WorkId" = work."Id")
                        AND NOT EXISTS (SELECT 1 FROM "WorkExternalIdentities" AS identity WHERE identity."WorkId" = work."Id" AND identity."Namespace" = 'igdb')
                        AND NOT EXISTS (SELECT 1 FROM "WorkTitles" AS title WHERE title."WorkId" = work."Id" AND title."IsManual" AND title."UiLocaleId" IS NOT NULL)
                    ORDER BY
                        match."CheckedAt" NULLS FIRST,
                        work."Id"
                    LIMIT @Limit;
                    """;
                sql.Parameters.Add(new IdentityMatchQueryData(null, PassSize));
                return ctx.ReadSql.ReadListAsync<GameMatchCandidateData>(sql, ct);
            }, CancellationToken);
            if (waiting.Count == 0)
            {
                return new UpdateResult(false);
            }

            // IGDB not set up, not reachable or out of requests ends the pass; the games stay due.
            var decided = 0;
            try
            {
                var connection = await _games.ConnectAsync(Context, CancellationToken);
                foreach (var game in waiting)
                {
                    try
                    {
                        if (await MatchAsync(connection, game))
                        {
                            decided++;
                        }
                    }
                    catch (Exception exception) when (exception is KeyNotFoundException or DataValidationException)
                    {
                        // IGDB dropped the entry or the game changed meanwhile: asked again like one without a hit, so it never keeps the others waiting.
                        await SaveAsync(game.WorkId, IdentityMatchStatusType.NoMatch, []);
                    }
                }
            }
            catch (ServiceUnavailableException)
            {
                return new UpdateResult(false);
            }

            return new UpdateResult(decided > 0);
        }

        private async Task<bool> MatchAsync(IgdbConnection connection, GameMatchCandidateData game)
        {
            var found = await _games.SearchAsync(connection, game.CanonicalTitle, null, CancellationToken);
            var match = GameMatching.Decide(game.CanonicalTitle, game.IgdbPlatformIds, found);
            if (match.Clear is { } clear)
            {
                var outcome = await _matcher.ApplyAsync(Context, connection, game.WorkId, clear, false, CancellationToken);
                if (outcome != GameMatchOutcome.Blocked)
                {
                    return outcome != GameMatchOutcome.Gone;
                }

                match = new GameMatch(null, [clear]);
            }

            var status = match.Proposed.Count > 0 ? IdentityMatchStatusType.Review : IdentityMatchStatusType.NoMatch;
            await SaveAsync(game.WorkId, status, match.Proposed);
            return true;
        }

        private Task<bool> SaveAsync(long workId, IdentityMatchStatusType status, IReadOnlyList<IgdbGame> proposed) =>
            Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                // Meanwhile gone or with an entry: nothing to keep.
                if (await ctx.LockUnmatchedGameAsync(workId, ct) is not null)
                {
                    await GameMatcher.SaveAsync(ctx, workId, status, GameMatcher.Candidates(proposed), false, ct);
                }

                return true;
            }, CancellationToken);
    }
}
