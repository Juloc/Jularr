using System.Globalization;
using System.Text.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Instance;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Provider;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Instance;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Provider;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.TvMaze;

namespace Jularr.Backend.Service.System.Media.V1
{
    // Who knows air times: one source of the job releaseTimes. It writes what it knows within its rank and says how many episodes changed;
    // one that is switched off asks nothing, one that cannot answer throws ServiceUnavailableException.
    internal interface IAirTimeSource
    {
        AirTimeSource Source { get; }

        Task<int> RefreshAsync(LogicContext context, DateTimeOffset now, CancellationToken ct);
    }

    internal static class AirTimeWindow
    {
        public static readonly TimeSpan Past = TimeSpan.FromDays(7);
        public static readonly TimeSpan Ahead = TimeSpan.FromDays(35);
    }

    // AniList's schedule for anime, while the AniList module is on. The AniBridge mappings say which episode at TheTVDB is meant.
    internal sealed class AniListAirTimes(AniListMetadata aniList) : IAirTimeSource
    {
        public AirTimeSource Source => AirTimeSource.AniList;

        public async Task<int> RefreshAsync(LogicContext context, DateTimeOffset now, CancellationToken ct)
        {
            var modules = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadModuleStatesAsync(new InstanceModuleParameters(["AniList"]), token), ct);
            if (!modules.Any(module => module.IsEnabled))
            {
                return 0;
            }

            var airings = await aniList.ReadAiringsAsync(now - AirTimeWindow.Past, now + AirTimeWindow.Ahead, ct);
            if (airings.Count == 0)
            {
                return 0;
            }

            var rows = JsonSerializer.Serialize(airings.Select(airing => new { AniListId = airing.MediaId, airing.Episode, AirsAt = airing.AirsAt.UtcDateTime }));
            return await context.ExecuteBatchAsync((ctx, token) => ctx.SaveReleaseTimesAsync(new ReleaseTimeData(rows), token), ct);
        }
    }

    // TVmaze for the series somebody waits for, while its provider is on; only TheTVDB and IMDb ids are sent.
    internal sealed class TvMazeAirTimes(TvMazeClient tvMaze) : IAirTimeSource
    {
        public const string ProviderKey = "tvmaze";

        public AirTimeSource Source => AirTimeSource.TvMaze;

        public async Task<int> RefreshAsync(LogicContext context, DateTimeOffset now, CancellationToken ct)
        {
            if (!await context.ExecuteBatchAsync((ctx, token) => ctx.IsProviderEnabledAsync(new ProviderParameters(ProviderKey), token), ct))
            {
                return 0;
            }

            var window = new AirTimeWindowData((now - AirTimeWindow.Past).UtcDateTime, (now + AirTimeWindow.Ahead).UtcDateTime);
            var targets = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadTvMazeTargetsAsync(window, token), ct);
            var changed = 0;
            try
            {
                foreach (var target in targets)
                {
                    try
                    {
                        changed += await RefreshAsync(context, target, ct);
                    }
                    catch (TvMazeException exception) when (exception.Failure == TvMazeFailure.InvalidResponse)
                    {
                        // One show TVmaze garbles does not hold back the others.
                    }
                }
            }
            catch (TvMazeException exception)
            {
                await SaveRunAsync(context, false, ct);
                throw new ServiceUnavailableException(exception.Failure == TvMazeFailure.RateLimited ? "metadata_rate_limited" : "metadata_unavailable");
            }

            await SaveRunAsync(context, true, ct);
            return changed;
        }

        private async Task<int> RefreshAsync(LogicContext context, AirTimeTargetData target, CancellationToken ct)
        {
            var known = Number(target.TvMazeId);
            var show = known ?? await tvMaze.FindShowAsync(Number(target.TvdbId), target.ImdbId, ct);
            if (show is not { } showId)
            {
                return 0;
            }

            var times = await tvMaze.ReadEpisodesAsync(showId, ct);
            if (times is null || known is null)
            {
                var id = times is null ? null : showId.ToString(CultureInfo.InvariantCulture);
                await context.ExecuteBatchAsync((ctx, token) => ctx.SaveTvMazeIdAsync(new TvMazeIdData(target.WorkId, id), token), ct);
            }

            if (times is null or { Count: 0 })
            {
                return 0;
            }

            var rows = JsonSerializer.Serialize(times.Select(time => new { time.Season, time.Episode, time.AirDate, AirsAt = time.AirsAt.UtcDateTime }));
            return await context.ExecuteBatchAsync((ctx, token) => ctx.SaveTvMazeTimesAsync(new TvMazeTimeData(target.WorkId, rows), token), ct);
        }

        private static int? Number(string? id) => int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 ? number : null;

        private static Task<int> SaveRunAsync(LogicContext context, bool succeeded, CancellationToken ct) =>
            context.ExecuteBatchAsync((ctx, token) => ctx.SaveProviderRunAsync(new ProviderRunData(ProviderKey, succeeded), token), ct);
    }
}
