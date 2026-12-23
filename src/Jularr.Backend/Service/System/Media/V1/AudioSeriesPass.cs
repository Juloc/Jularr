using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.MusicBrainz;
using Jularr.Integrations.Logic.MusicBrainz;

namespace Jularr.Backend.Service.System.Media.V1
{
    // Followed audio play series: each is read again after a day, a few per run and only while somebody follows it, then its new episodes are proposed, told and, where the switch is on, requested.
    internal sealed class AudioSeriesPass(MusicBrainzClient musicBrainz, FollowedReleaseDelivery delivery)
    {
        private const int PassSize = 3;

        // True while more series are due.
        public async Task<bool> RunAsync(LogicContext context, bool isAway, CancellationToken ct)
        {
            var due = await context.ExecuteBatchAsync((ctx, token) =>
            {
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        series."MusicBrainzId"
                    FROM
                        "AudioSeries" AS series
                    WHERE
                        series."ReadAt" < now() - interval '1 day'
                        AND EXISTS (SELECT 1 FROM "AudioSeriesFollows" AS follow WHERE follow."SeriesId" = series."Id")
                    ORDER BY
                        series."ReadAt",
                        series."Id"
                    LIMIT 4;
                    """;
                return ctx.ReadSql.ReadListAsync<AudioSeriesIdData>(sql, token);
            }, ct, mode: SqlAccessMode.ReadOnly);

            foreach (var series in isAway ? [] : due.Take(PassSize))
            {
                try
                {
                    var read = await musicBrainz.ReadSeriesAsync(series.MusicBrainzId, ct);
                    await context.ExecuteBatchAsync(async (ctx, token) =>
                    {
                        await ctx.SaveAudioSeriesAsync(read, token);
                        return true;
                    }, ct);
                }
                catch (MusicBrainzException exception) when (exception.Failure is MusicBrainzFailure.NotFound or MusicBrainzFailure.InvalidResponse)
                {
                    // Nothing to read for this one; it rests until tomorrow and keeps what it has.
                    await context.ExecuteBatchAsync(async (ctx, token) =>
                    {
                        var sql = new SqlStatement();
                        sql.Statement = """UPDATE "AudioSeries" AS series SET "ReadAt" = now() WHERE series."MusicBrainzId" = @MusicBrainzId;""";
                        sql.Parameters.Add(new AudioSeriesKeyData(series.MusicBrainzId));
                        await ctx.ExecuteAsyncForAffectedRows(sql, token);
                        return true;
                    }, ct);
                }
                catch (MusicBrainzException)
                {
                    // MusicBrainz is away or limits us: what is stored stays, the next pass asks again.
                    break;
                }
            }

            // Also when nothing was read: an episode with a date ahead becomes due on its day.
            await context.ExecuteBatchAsync(async (ctx, token) =>
            {
                await ctx.ProposeNewEpisodesAsync(token);
                return true;
            }, ct);
            await delivery.NotifyEpisodesAsync(context, ct);
            await delivery.LoadEpisodesAsync(context, ct);
            return !isAway && due.Count > PassSize;
        }
    }
}
