using System.Net;
using System.Net.Sockets;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.Network.V1;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Logic.Network;

namespace Jularr.Backend.Service.Admin.Activity.V1
{
    // Which network each download client uses, and for the VPN the tunnel to show.
    internal static class DownloadClientNetworkPaths
    {
        // Jularr's torrent engine always runs through a tunnel and never direct; SABnzbd and qBittorrent are external programs whose own traffic Jularr neither routes nor sees.
        // Its Usenet client and direct sources follow the choice of their servers and sources (UseVpn): all on the VPN, none, or Mixed. Without a choice to look at they are Direct.
        public static NetworkPathType PathOf(DownloadClientKind kind, IReadOnlyCollection<bool>? sourcesUseVpn = null) => kind switch
        {
            DownloadClientKind.Torrent => NetworkPathType.Vpn,
            DownloadClientKind.Usenet or DownloadClientKind.Direct => Combine(sourcesUseVpn ?? []),
            _ => NetworkPathType.External
        };

        // One download's path (see DownloadPaths).
        public static NetworkPathType? PathOfDownload(DownloadClientKind? kind, bool connectionUseVpn) => DownloadPaths.OfDownload(kind, connectionUseVpn);

        public static NetworkPathType Combine(IReadOnlyCollection<bool> useVpn) => DownloadPaths.Combine(useVpn);

        // The tunnel the torrent engine uses or would use. This mirrors NetworkRoutes.AcquireAsync (the first profile, in id order, whose tunnel the route
        // policy accepts) and must change with it: the profile that holds a lease, else the first with a verified tunnel, else the first profile.
        // No profile at all gives null.
        public static (VpnTunnelPhase Phase, string? ExitCountryCode)? TunnelOf(IReadOnlyList<long> profileIds, Func<long, VpnTunnelV1> read, IReadOnlyList<VpnProfileHealth> health)
        {
            if (profileIds.Count == 0) return null;
            var leased = profileIds.Select(read).FirstOrDefault(tunnel => tunnel.Leases > 0);
            var tunnel = leased ?? read(profileIds.FirstOrDefault(id => health.Any(entry => entry.ProfileId == id), profileIds[0]));
            return (tunnel.Phase, tunnel.ExitCountryCode);
        }

        // qBittorrent's own public address against the server's: the same family is compared (IPv4 to IPv4, IPv6 to IPv6); a missing or unreadable
        // address, or a server address of a family the client did not report, proves nothing.
        public static ExternalExitCheck ExitOf(string? clientV4, string? clientV6, string? hostAddress)
        {
            if (!IPAddress.TryParse(hostAddress, out var host)) return ExternalExitCheck.Unknown;
            if (host.IsIPv4MappedToIPv6) host = host.MapToIPv4();
            var client = host.AddressFamily == AddressFamily.InterNetwork ? clientV4 : clientV6;
            if (!IPAddress.TryParse(client, out var own) || own.AddressFamily != host.AddressFamily) return ExternalExitCheck.Unknown;
            return own.Equals(host) ? ExternalExitCheck.SameAsHost : ExternalExitCheck.OwnVpn;
        }
    }
}
