using Jularr.Backend.Data.Logic.Network;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Network;
using Jularr.Integrations.Data.Network;

namespace Jularr.Backend.Service.Core
{
    // The one place that turns "this source uses a VPN" into a route. Direct is null; VPN is a lease on a verified tunnel, and without one it throws:
    // a source that chose VPN is never reached directly.
    public sealed class NetworkRoutes(VpnTunnels tunnels, TimeProvider time)
    {
        private long _epoch;
        private CancellationTokenSource _change = new();

        /// <summary>
        /// The route epoch: it rises on every switch of a source's VPN choice and on every profile stop or delete (<see cref="Changed"/>). Work that runs for a long time on a route it chose earlier
        /// (a browser connection about to dial, a download pass) compares it with the one it started under, so a switch is honoured at once and not only by the next call.
        /// </summary>
        internal long Epoch => Interlocked.Read(ref _epoch);

        /// <summary>Cancelled at the next <see cref="Changed"/>.</summary>
        internal CancellationToken ChangeToken => Volatile.Read(ref _change).Token;

        internal void Changed()
        {
            Interlocked.Increment(ref _epoch);
            Interlocked.Exchange(ref _change, new CancellationTokenSource()).Cancel();
        }

        internal async Task<VpnLease?> AcquireAsync(LogicContext context, bool useVpn, CancellationToken ct)
        {
            // Direct touches neither the database nor a tunnel.
            if (!useVpn) return null;
            return await AcquireAsync(await context.ExecuteBatchAsync((ctx, token) => ctx.ReadVpnProfileSecretsAsync(token), ct), true, ct);
        }

        // The first profile (in id order) whose tunnel the route policy accepts for torrents (alive, exit measured and not the host's); a tunnel that is not
        // verified is never used. DownloadClientNetworkPaths.TunnelOf mirrors this choice and must change with it.
        internal async Task<VpnLease?> AcquireAsync(IReadOnlyList<VpnProfileSecretData> profiles, bool useVpn, CancellationToken ct)
        {
            if (!useVpn) return null;
            foreach (var profile in profiles)
            {
                VpnLease lease;
                try
                {
                    // A tunnel that was just started has no measured exit yet, and the route policy refuses an unmeasured tunnel: measure it now, once, or the job
                    // would rest for minutes and the tunnel would stop again without a lease.
                    if (!tunnels.Health().Any(health => health.ProfileId == profile.Id))
                        await tunnels.CheckAsync(profile.Id, profile.ProtectedConfiguration, ct);
                    lease = await tunnels.AcquireAsync(profile.Id, profile.ProtectedConfiguration, ct);
                }
                catch (TunnelUnavailableException)
                {
                    continue;
                }

                var decision = NetworkRouteLogic.Resolve(NetworkActivityKind.TorrentDownload, null, [new NetworkRouteRule(NetworkActivityKind.TorrentDownload, null,
                    NetworkRouteMode.VpnRequired, null, [profile.Id])], tunnels.Health(), time.GetUtcNow());
                if (decision.ProfileId == profile.Id) return lease;
                lease.Dispose();
            }

            throw new TunnelUnavailableException("vpn_unavailable");
        }
    }
}
