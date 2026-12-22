using System.Collections.Concurrent;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Qbittorrent;
using Microsoft.AspNetCore.DataProtection;

namespace Jularr.Backend.Service.Admin.Activity.V1
{
    // Whether an external qBittorrent leaves through another public address than the server (so through its own VPN). The answer is kept briefly per
    // connection and asked under a short limit, so the page and its live refresh do not load qBittorrent and a client that does not answer never fails the read.
    internal sealed class QbittorrentExitChecks(VpnTunnels tunnels, TimeProvider time, IDataProtectionProvider protection)
    {
        private static readonly TimeSpan Age = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

        private readonly IDataProtector _protector = protection.CreateProtector(AcquisitionConnectionInput.ProtectorPurpose);
        private readonly ConcurrentDictionary<long, (ExternalExitCheck Exit, DateTimeOffset At)> _known = new();

        // The kept answer of a connection, or null when it is missing or old.
        public ExternalExitCheck? Known(long connectionId) =>
            _known.TryGetValue(connectionId, out var entry) && time.GetUtcNow() - entry.At < Age ? entry.Exit : null;

        public async Task<ExternalExitCheck> CheckAsync(QbittorrentClient client, long connectionId, AcquisitionConnectionData connection, CancellationToken ct)
        {
            using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limited.CancelAfter(Limit);
            var exit = ExternalExitCheck.Unknown;
            try
            {
                var own = await client.GetExternalAddressesAsync(DownloadActions.TorrentConnection(connection, _protector), limited.Token);
                if (own.V4 is not null || own.V6 is not null)
                {
                    var host = await tunnels.HostExitAsync(limited.Token);
                    exit = DownloadClientNetworkPaths.ExitOf(own.V4, own.V6, host?.Address);
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Not reachable, not answering in time or not readable: the page shows "own network" as before.
            }

            _known[connectionId] = (exit, time.GetUtcNow());
            return exit;
        }
    }
}
