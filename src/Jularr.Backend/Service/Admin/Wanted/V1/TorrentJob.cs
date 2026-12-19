using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Network;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Network;
using Jularr.Integrations.Data.Torrent;
using Jularr.Integrations.Logic.Torrent;

namespace Jularr.Backend.Service.Admin.Wanted.V1
{
    // Jularr's own torrent downloads: the .torrent or magnet, the verified pieces and the data live in staging. Every pass runs through a verified
    // VPN tunnel chosen by the route policy; without one nothing is sent and the job waits.
    internal sealed class TorrentJob(NetworkRoutes routes, DownloadSpeeds speeds)
    {
        public const string ExternalId = "torrent";
        private static readonly TimeSpan TrackerTimeout = TimeSpan.FromSeconds(20);

        // Always a VPN route: NetworkRoutes picks the tunnel and throws TunnelUnavailableException("vpn_unavailable") when none is verified.
        public async Task<VpnLease> AcquireRouteAsync(LogicContext context, CancellationToken ct) =>
            await routes.AcquireAsync(context, true, ct) ?? throw new InvalidOperationException("A VPN route is never null.");

        public async Task<TorrentPassResult> RunAsync(LogicContext context, string staging, DateTimeOffset deadline, CancellationToken ct, Func<long, long, Task>? report = null,
            CancellationToken finish = default)
        {
            using var lease = await AcquireRouteAsync(context, ct);
            using var trackers = new HttpClient(lease.CreateHandler()) { Timeout = TrackerTimeout };
            return await TorrentDownloader.RunAsync(new TorrentPassRequest(staging, lease.ConnectAsync, trackers, deadline, throttle: speeds.Torrent.WaitAsync, report: report,
                finish: finish), ct);
        }
    }
}
