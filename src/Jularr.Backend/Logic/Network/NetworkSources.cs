using Jularr.Backend.Data.Enums.Acquisition;

namespace Jularr.Backend.Logic.Network
{
    // The sources Jularr only ever reaches on the LAN (or that are not a network source at all): they never get a VPN switch. This is the one list;
    // the CHECK constraints of migration 0077 and the /vpn page follow it, and a test compares the migration with it.
    internal static class NetworkSources
    {
        // External download clients: Jularr only calls their API on the LAN. The torrent engine (Torrent) is not here: it is always VPN and has no switch.
        public static readonly IReadOnlyList<AcquisitionConnectionType> LanOnlyConnectionTypes = [AcquisitionConnectionType.Sabnzbd, AcquisitionConnectionType.Qbittorrent];

        // Media servers (rows of Providers).
        public static readonly IReadOnlyList<string> LanOnlyProviderKeys = ["plex", "jellyfin", "emby"];

        // The translation and AI machines are a list in the instance settings ("TranslationMachines"), not a row: they never carry a switch either.
        public const string LanOnlyMachinesSetting = "TranslationMachines";

        public static bool IsLanOnly(AcquisitionConnectionType type) => LanOnlyConnectionTypes.Contains(type);

        // The connections that carry a switch on /vpn: every source whose calls the router really covers (Newznab, Nyaa, the direct sources, the Usenet servers). The torrent engine is always VPN,
        // the subtitle services are not routed yet, and the LAN-only ones never are.
        public static readonly IReadOnlyList<AcquisitionConnectionType> SwitchableConnectionTypes =
        [
            AcquisitionConnectionType.Usenet, AcquisitionConnectionType.Newznab, AcquisitionConnectionType.Nyaa, AcquisitionConnectionType.Gutenberg, AcquisitionConnectionType.Opds,
            AcquisitionConnectionType.AnnasArchive, AcquisitionConnectionType.Narou
        ];

        public static bool CanSwitchVpn(AcquisitionConnectionType type) => SwitchableConnectionTypes.Contains(type);

        public static bool IsLanOnlyProvider(string key) => LanOnlyProviderKeys.Contains(key, StringComparer.OrdinalIgnoreCase);
    }
}
