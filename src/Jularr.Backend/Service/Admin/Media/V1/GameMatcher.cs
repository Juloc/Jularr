using System.Globalization;
using System.Text.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Igdb;
using Jularr.Integrations.Logic.Igdb;
using Jularr.Integrations.Logic.Media;

namespace Jularr.Backend.Service.Admin.Media.V1
{
    // Gives a game that has no IGDB entry the chosen one, by the daily lookup or by a person.
    internal sealed class GameMatcher
    {
        private readonly GameMetadata _games;

        public GameMatcher(GameMetadata games)
        {
            _games = games;
        }

        // The proposals as they are stored for a person.
        public static string Candidates(IEnumerable<IgdbGame> candidates) => JsonSerializer.Serialize(candidates.Select(candidate => new
        {
            candidate.Id,
            Title = candidate.Name,
            candidate.Year,
            Platforms = TextLimit.Cut(string.Join(", ", candidate.Platforms.Select(platform => platform.Name).Distinct()), 500),
            Cover = candidate.CoverImageId is { } image && IgdbClient.CoverUrl(image) is var url && CoverClient.IsProviderAddress(url) ? CoverPaths.External(url, CoverPaths.ExternalWidths[0]) : null
        }));

        public static Task SaveAsync(LogicContext ctx, long workId, IdentityMatchStatusType status, string candidates, bool isManual, CancellationToken ct) =>
            ctx.SaveIdentityMatchAsync(new IdentityMatchResultData(workId, GameMetadata.Namespace, status, candidates, null, "[]", isManual), ct);

        // An entry no game holds: the game takes it and gets its details, as when an admin matches it. An entry another game holds: that game takes the files
        // and this one goes; it waits for a person instead when the merge would lose something of it. False when the game has an entry or is gone meanwhile.
        public async Task<GameMatchOutcome> ApplyAsync(LogicContext context, IgdbConnection connection, long workId, IgdbGame found, bool isManual, CancellationToken ct)
        {
            var value = found.Id.ToString(CultureInfo.InvariantCulture);
            var outcome = await context.ExecuteBatchAsync(async (ctx, token) =>
            {
                var target = await ctx.LockUnmatchedGameAsync(workId, token);
                if (target is null)
                {
                    return GameMatchOutcome.Gone;
                }

                if (await ctx.LockGameOfEntryAsync(new WorkIdentityData(GameMetadata.Namespace, value, workId), token) is { } holder)
                {
                    if (!await ctx.CanMergeGameAsync(workId, token))
                    {
                        return GameMatchOutcome.Blocked;
                    }

                    await ctx.MergeGameIntoAsync(holder, workId, token);
                    return GameMatchOutcome.Merged;
                }

                var year = found.Year is >= 1950 and <= 2200 ? found.Year : null;
                await ctx.RematchWorkAsync(new WorkRematchData(workId, GameMetadata.Namespace, value, found.Name, year, target.Version), MediaType.Game, token);
                await SaveAsync(ctx, workId, IdentityMatchStatusType.Matched, "[]", isManual, token);
                return GameMatchOutcome.Matched;
            }, ct);
            if (outcome == GameMatchOutcome.Matched)
            {
                await _games.ImportAsync(context, connection, value, ct);
            }

            return outcome;
        }
    }

    internal enum GameMatchOutcome : byte
    {
        Matched,
        Merged,
        Blocked,
        Gone
    }
}
