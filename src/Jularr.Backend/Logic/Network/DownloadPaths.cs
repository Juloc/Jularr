using Jularr.Backend.Data.Enums.Acquisition;

namespace Jularr.Backend.Logic.Network
{
    // Which network a download's traffic uses, from the choice of the source that carries it out.
    internal static class DownloadPaths
    {
        // A Usenet server or a direct source follows its own choice; the torrent engine is always Vpn; SABnzbd and qBittorrent are External programs; no client, no path.
        public static NetworkPathType? OfDownload(DownloadClientKind? kind, bool connectionUseVpn) => kind switch
        {
            null => null,
            DownloadClientKind.Usenet or DownloadClientKind.Direct => connectionUseVpn ? NetworkPathType.Vpn : NetworkPathType.Direct,
            DownloadClientKind.Torrent => NetworkPathType.Vpn,
            _ => NetworkPathType.External
        };

        // All on the VPN is Vpn, none (or no source at all) is Direct, a mix is Mixed.
        public static NetworkPathType Combine(IReadOnlyCollection<bool> useVpn) =>
            useVpn.Count == 0 || useVpn.All(vpn => !vpn) ? NetworkPathType.Direct : useVpn.All(vpn => vpn) ? NetworkPathType.Vpn : NetworkPathType.Mixed;
    }
}
