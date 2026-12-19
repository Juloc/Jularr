using Jularr.Backend.Data.Admin.Network.V1;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Logic.Network;

namespace Jularr.Backend.Service.Admin.Activity.V1
{
    // Which network each download client uses, and for the VPN the tunnel to show.
    internal static class DownloadClientNetworkPaths
    {
        // Jularr's torrent engine always runs through a tunnel and never direct; its Usenet client and direct sources always go direct; SABnzbd and qBittorrent
        // are external programs whose own traffic Jularr neither routes nor sees.
        public static NetworkPathType PathOf(DownloadClientKind kind) => kind switch
        {
            DownloadClientKind.Torrent => NetworkPathType.Vpn,
            DownloadClientKind.Usenet or DownloadClientKind.Direct => NetworkPathType.Direct,
            _ => NetworkPathType.External
        };

        // The tunnel the torrent engine uses or would use. This mirrors TorrentJob.AcquireRouteAsync (the first profile, in id order, whose tunnel the route
        // policy accepts) and must change with it: the profile that holds a lease, else the first with a verified tunnel, else the first profile.
        // No profile at all gives null.
        public static (VpnTunnelPhase Phase, string? ExitCountryCode)? TunnelOf(IReadOnlyList<long> profileIds, Func<long, VpnTunnelV1> read, IReadOnlyList<VpnProfileHealth> health)
        {
            if (profileIds.Count == 0) return null;
            var leased = profileIds.Select(read).FirstOrDefault(tunnel => tunnel.Leases > 0);
            var tunnel = leased ?? read(profileIds.FirstOrDefault(id => health.Any(entry => entry.ProfileId == id), profileIds[0]));
            return (tunnel.Phase, tunnel.ExitCountryCode);
        }
    }

    // A profile's id alone: the path never reads a name, an address or a key.
    public sealed class VpnProfileIdData(long id)
    {
        public long Id { get; } = id;
    }
}
