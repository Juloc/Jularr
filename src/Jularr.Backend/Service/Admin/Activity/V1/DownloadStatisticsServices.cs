using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.Network.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.System.Acquisition.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Service.Core;
using Microsoft.Extensions.Logging;

namespace Jularr.Backend.Service.Admin.Activity.V1
{
    // The numbers behind the graphs of the Downloads overview: speed per client, a week of finished downloads, free space and the VPN tunnels.
    [ServiceEndpoint("GET", "/api/v1/admin/activity/download-statistics")]
    public sealed class ReadDownloadStatisticsV1 : AdminService<ReadDownloadStatisticsParametersV1>
    {
        private readonly VpnTunnels _tunnels;
        private readonly TimeProvider _time;

        internal ReadDownloadStatisticsV1(VpnTunnels tunnels, TimeProvider time)
        {
            _tunnels = tunnels;
            _time = time;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<DownloadStatisticsV1>()];
        protected override ModuleRequirement GetInstanceModules(ReadDownloadStatisticsParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(ReadDownloadStatisticsParametersV1 parameters, Type resultType) => new("media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var now = _time.GetUtcNow().UtcDateTime;
            var start = DownloadStatisticsMath.SeriesStart(now);
            var window = new DownloadStatisticsWindowData(start, DateOnly.FromDateTime(now));

            // The clients in the Downloads page's order, then the samples of the last 24 hours spread over them.
            var clientSql = new SqlStatement();
            clientSql.Statement = DownloadClientSql.ClientCte +
                """
                SELECT
                    client."DownloadClientKindId",
                    client."ClientConnectionId" AS "AcquisitionConnectionId",
                    min(client."Name") AS "Name",
                    0::bigint AS "BytesPerSecond"
                FROM
                    client
                GROUP BY
                    client."DownloadClientKindId",
                    client."ClientConnectionId"
                ORDER BY
                    client."DownloadClientKindId",
                    min(client."Name"),
                    client."ClientConnectionId";
                """;
            var clients = await Context.ReadSql.ReadListAsync<DownloadClientRateData>(clientSql, CancellationToken);

            var speedSql = new SqlStatement();
            speedSql.Statement =
                """
                SELECT
                    sample."ClientKey",
                    sample."BucketStart",
                    sample."ByteSum",
                    sample."SampleCount"
                FROM
                    "DownloadSpeedSamples" AS sample
                WHERE
                    sample."BucketStart" >= @From;
                """;
            speedSql.Parameters.Add(window);
            var samples = (await Context.ReadSql.ReadListAsync<DownloadSpeedRowData>(speedSql, CancellationToken)).ToLookup(row => row.ClientKey, StringComparer.Ordinal);
            var speeds = clients.Select(client =>
            {
                var key = ReadDownloadClientsV1.Key(client.DownloadClientKindId, client.AcquisitionConnectionId);
                var series = DownloadStatisticsMath.Series(samples[key].Select(row => (row.BucketStart, row.ByteSum, row.SampleCount)), now);
                return new DownloadClientSpeedV1(key, client.DownloadClientKindId, client.AcquisitionConnectionId, client.Name, series, series.Max());
            });

            // Finished downloads as the history counts them: completed or failed download operations by the day they ended (UTC); a day without any is a row of zeros.
            var daySql = new SqlStatement();
            daySql.Statement =
                """
                WITH day AS (
                    SELECT
                        (@Today::timestamp - make_interval(days => n.n)) AT TIME ZONE 'UTC' AS "Start"
                    FROM
                        generate_series(0, 6) AS n (n)
                ), finished AS (
                    SELECT
                        operation."OperationStatusTypeId" AS "Status",
                        operation."SizeBytes" AS "Bytes",
                        CASE WHEN operation."OperationStatusTypeId" = 4 THEN operation."FinishedAt" ELSE coalesce(operation."DownloadCompletedAt", operation."FinishedAt") END AS "At"
                    FROM
                        "Operations" AS operation
                    WHERE
                        operation."OperationTypeId" = 2
                        AND operation."OperationStatusTypeId" IN (3, 4)
                        AND operation."FinishedAt" >= (SELECT min(day."Start") FROM day)
                )
                SELECT
                    (day."Start" AT TIME ZONE 'UTC')::date AS "Day",
                    count(finished."Status") FILTER (WHERE finished."Status" = 3)::integer AS "CompletedCount",
                    coalesce(sum(finished."Bytes") FILTER (WHERE finished."Status" = 3), 0)::bigint AS "CompletedBytes",
                    count(finished."Status") FILTER (WHERE finished."Status" = 4)::integer AS "FailedCount"
                FROM
                    day
                    LEFT JOIN finished ON finished."At" >= day."Start" AND finished."At" < day."Start" + interval '1 day'
                GROUP BY
                    day."Start"
                ORDER BY
                    day."Start";
                """;
            daySql.Parameters.Add(window);
            var days = (await Context.ReadSql.ReadListAsync<DownloadDayRowData>(daySql, CancellationToken))
                .Select(row => new DownloadDayV1(row.Day, row.CompletedCount, row.CompletedBytes, row.FailedCount, DownloadStatisticsMath.SuccessPercent(row.CompletedCount, row.FailedCount)));

            // Mount names and VPN profile names are for the people who may manage them (media.read alone also reaches the media managers); others get empty lists.
            var granted = ServiceGate.GetPermissions(Auth.AccountId, Auth.ProfileId, Auth.ProfileOwnerAccountId, Auth.AccountRoleTypeId, Auth.IsDevice);

            // The download storages: each area's two folders on their mounts, with what the mount's last check measured.
            var storageSql = new SqlStatement();
            storageSql.Statement =
                """
                SELECT
                    settings."DownloadStorageAreaId",
                    folder."IsComplete",
                    mount."Id" AS "StorageMountId",
                    mount."Name",
                    state."FreeBytes",
                    state."TotalBytes",
                    settings."FreeSpaceReserveBytes" AS "ReserveBytes"
                FROM
                    "DownloadStorageSettings" AS settings
                    CROSS JOIN LATERAL (VALUES (FALSE, settings."IncompleteStorageMountId"), (TRUE, settings."CompleteStorageMountId")) AS folder ("IsComplete", "MountId")
                    JOIN "StorageMounts" AS mount ON mount."Id" = folder."MountId"
                    LEFT JOIN "StorageMountStates" AS state ON state."StorageMountId" = mount."Id"
                ORDER BY
                    settings."DownloadStorageAreaId",
                    folder."IsComplete";
                """;
            var storages = (!granted.Contains("acquisition.manage") ? [] : await Context.ReadSql.ReadListAsync<DownloadStorageRowData>(storageSql, CancellationToken))
                .Select(row => new DownloadStorageSpaceV1(row.DownloadStorageAreaId, row.IsComplete, row.StorageMountId, row.Name, row.FreeBytes, row.TotalBytes, row.ReserveBytes));

            // The tunnels of the VPN profiles (only their names), when the VPN module is on.
            var vpnSql = new SqlStatement();
            vpnSql.Statement =
                """
                SELECT
                    profile."Id",
                    profile."Name"
                FROM
                    "VpnProfiles" AS profile
                WHERE
                    EXISTS (SELECT 1 FROM "InstanceModules" AS module WHERE module."Key" = 'Vpn' AND module."IsEnabled")
                ORDER BY
                    profile."Id"
                LIMIT 100;
                """;
            var trafficSql = new SqlStatement();
            trafficSql.Statement =
                """
                SELECT
                    sample."VpnProfileId",
                    sample."BucketStart",
                    sample."ReceivedBytes",
                    sample."SentBytes"
                FROM
                    "VpnTrafficSamples" AS sample
                WHERE
                    sample."BucketStart" >= @From;
                """;
            trafficSql.Parameters.Add(window);
            var traffic = !granted.Contains("instance.settings.read") ? Enumerable.Empty<VpnTrafficRowData>().ToLookup(row => row.VpnProfileId)
                : (await Context.ReadSql.ReadListAsync<VpnTrafficRowData>(trafficSql, CancellationToken)).ToLookup(row => row.VpnProfileId);
            var tunnels = (!granted.Contains("instance.settings.read") ? [] : await Context.ReadSql.ReadListAsync<VpnProfileNameData>(vpnSql, CancellationToken)).Select(profile =>
            {
                var tunnel = _tunnels.Read(profile.Id);
                return new DownloadTunnelV1(profile.Id, profile.Name, tunnel.Phase, tunnel.StartedAt,
                    DownloadStatisticsMath.UptimeSeconds(tunnel.Phase == VpnTunnelPhase.Connected, tunnel.StartedAt, now), tunnel.ReceivedBytes, tunnel.SentBytes,
                    tunnel.ExitCountryCode?.Trim().ToUpperInvariant() is { Length: > 0 } country ? country : null,
                    new DownloadTrafficV1(DownloadStatisticsMath.TrafficSeries(traffic[profile.Id].Select(row => (row.BucketStart, row.ReceivedBytes)), now),
                        DownloadStatisticsMath.TrafficSeries(traffic[profile.Id].Select(row => (row.BucketStart, row.SentBytes)), now)));
            });

            return new DownloadStatisticsV1(DownloadStatisticsMath.BucketMinutes, start, new BaseDataList<DownloadClientSpeedV1>(speeds), new BaseDataList<DownloadDayV1>(days),
                new BaseDataList<DownloadStorageSpaceV1>(storages), new BaseDataList<DownloadTunnelV1>(tunnels));
        }
    }

    // The download worker's pass takes each client's pace into the 5-minute bucket it is in, so the overview graphs have a day of speed to draw.
    public sealed class RecordDownloadSpeedsV1 : SystemService<AcquisitionCycleParametersV1, NoData>
    {
        private readonly VpnTunnels _tunnels;
        private readonly TimeProvider _time;
        private readonly ILogger<RecordDownloadSpeedsV1> _logger;

        internal RecordDownloadSpeedsV1(VpnTunnels tunnels, TimeProvider time, ILogger<RecordDownloadSpeedsV1> logger)
        {
            _tunnels = tunnels;
            _time = time;
            _logger = logger;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(AcquisitionCycleParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(AcquisitionCycleParametersV1 parameters, Type resultType) => new("system.acquisition");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var now = _time.GetUtcNow().UtcDateTime;
            var saved = await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                var rates = await ctx.ReadDownloadClientRatesAsync(ct);
                if (rates.Count == 0) return false;
                await ctx.SaveDownloadSpeedSamplesAsync(new DownloadSpeedSaveData([.. rates.Select(rate => ReadDownloadClientsV1.Key(rate.DownloadClientKindId, rate.AcquisitionConnectionId))],
                    [.. rates.Select(rate => rate.BytesPerSecond)], DownloadStatisticsMath.BucketStart(now), DownloadStatisticsMath.RetentionCutoff(now)), ct);
                return true;
            }, CancellationToken);

            // What the tunnels moved goes in after the speeds, in its own batch: a failure here (for example a profile deleted meanwhile) never stops the speeds,
            // and the baseline moves only after the save, so the next pass counts the same bytes again.
            var take = _tunnels.TakeTrafficDeltas();
            try
            {
                await Context.ExecuteBatchAsync(async (ctx, ct) =>
                {
                    await ctx.SaveVpnTrafficSamplesAsync(new VpnTrafficSaveData([.. take.Deltas.Select(t => t.ProfileId)], [.. take.Deltas.Select(t => t.Received)],
                        [.. take.Deltas.Select(t => t.Sent)], DownloadStatisticsMath.BucketStart(now), DownloadStatisticsMath.RetentionCutoff(now)), ct);
                    return true;
                }, CancellationToken);
                _tunnels.CommitTraffic(take);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(exception, "The VPN traffic samples were not saved; the next pass counts them again.");
            }

            return new UpdateResult(saved);
        }
    }
}
