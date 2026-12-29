using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Acquisition
{
    // The pace of every switched-on download client, kept in 5-minute buckets for the overview graphs.
    internal static class DownloadStatisticsLogic
    {
        // What each client downloads per second now: its open, running downloads added up as the Downloads page does.
        public static Task<IReadOnlyList<DownloadClientRateData>> ReadDownloadClientRatesAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = DownloadClientSql.ClientCte +
                """
                SELECT
                    client."DownloadClientKindId",
                    client."ClientConnectionId" AS "AcquisitionConnectionId",
                    min(client."Name") AS "Name",
                    coalesce(sum(operation."RemainingBytes" / operation."EtaSeconds") FILTER (WHERE operation."OperationStatusTypeId" IN (1, 2)
                        AND operation."DownloadStateTypeId" = 2 AND operation."EtaSeconds" > 0), 0)::bigint AS "BytesPerSecond"
                FROM
                    client
                    LEFT JOIN "Operations" AS operation ON operation."AcquisitionConnectionId" = client."Id"
                        AND operation."OperationTypeId" = 2
                        AND operation."OperationStatusTypeId" IN (1, 2)
                GROUP BY
                    client."DownloadClientKindId",
                    client."ClientConnectionId"
                ORDER BY
                    client."DownloadClientKindId",
                    client."ClientConnectionId";
                """;
            return ctx.ReadSql.ReadListAsync<DownloadClientRateData>(sql, ct);
        }

        // What the Usenet downloads usually do (bytes per second): the middle of the last week's buckets in which one ran; null while nothing was measured. The estimate "done in" stands on it.
        public static async Task<long?> ReadUsenetPaceAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    (percentile_cont(0.5) WITHIN GROUP (ORDER BY sample."ByteSum" / sample."SampleCount"))::bigint
                FROM
                    "DownloadSpeedSamples" AS sample
                WHERE
                    sample."BucketStart" > now() - interval '7 days'
                    AND sample."ByteSum" / sample."SampleCount" > 100000
                    AND (sample."ClientKey" LIKE 'Usenet%' OR sample."ClientKey" LIKE 'Sabnzbd%');
                """;
            return await ctx.ReadSql.ExecuteScalarAsync(sql, ct) is long pace ? pace : null;
        }

        // The paces go into the bucket (a row's sum grows by the pace and its count by one) and what is past retention leaves.
        public static async Task SaveDownloadSpeedSamplesAsync(this LogicContext ctx, DownloadSpeedSaveData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH old_samples AS (
                    DELETE FROM
                        "DownloadSpeedSamples"
                    WHERE
                        "BucketStart" < @Cutoff
                    RETURNING
                        1
                )
                INSERT INTO
                    "DownloadSpeedSamples" ("ClientKey", "BucketStart", "ByteSum", "SampleCount")
                SELECT
                    sample.key,
                    @BucketStart,
                    sample.speed,
                    1
                FROM
                    unnest(@ClientKeys, @BytesPerSecond) AS sample (key, speed)
                ON CONFLICT ("ClientKey", "BucketStart") DO UPDATE
                SET
                    "ByteSum" = "DownloadSpeedSamples"."ByteSum" + EXCLUDED."ByteSum",
                    "SampleCount" = "DownloadSpeedSamples"."SampleCount" + 1;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // What moved through the tunnels goes into the bucket (a row's bytes grow by what moved) and what is past retention leaves.
        public static async Task SaveVpnTrafficSamplesAsync(this LogicContext ctx, VpnTrafficSaveData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH old_samples AS (
                    DELETE FROM
                        "VpnTrafficSamples"
                    WHERE
                        "BucketStart" < @Cutoff
                    RETURNING
                        1
                )
                INSERT INTO
                    "VpnTrafficSamples" ("VpnProfileId", "BucketStart", "ReceivedBytes", "SentBytes")
                SELECT
                    sample.profile,
                    @BucketStart,
                    sample.received,
                    sample.sent
                FROM
                    unnest(@VpnProfileIds, @ReceivedBytes, @SentBytes) AS sample (profile, received, sent)
                    JOIN "VpnProfiles" AS profile ON profile."Id" = sample.profile
                ON CONFLICT ("VpnProfileId", "BucketStart") DO UPDATE
                SET
                    "ReceivedBytes" = "VpnTrafficSamples"."ReceivedBytes" + EXCLUDED."ReceivedBytes",
                    "SentBytes" = "VpnTrafficSamples"."SentBytes" + EXCLUDED."SentBytes";
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
