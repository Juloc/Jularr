using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.Network.V1;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Logic.Network;
using Jularr.Backend.Service.Admin.Activity.V1;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class DownloadClientNetworkPathTests
    {
        [TestMethod]
        public void PathOf_EveryKind_NamesItsNetwork()
        {
            Assert.AreEqual(NetworkPathType.Vpn, DownloadClientNetworkPaths.PathOf(DownloadClientKind.Torrent));
            Assert.AreEqual(NetworkPathType.Direct, DownloadClientNetworkPaths.PathOf(DownloadClientKind.Usenet));
            Assert.AreEqual(NetworkPathType.Direct, DownloadClientNetworkPaths.PathOf(DownloadClientKind.Direct));
            Assert.AreEqual(NetworkPathType.External, DownloadClientNetworkPaths.PathOf(DownloadClientKind.Sabnzbd));
            Assert.AreEqual(NetworkPathType.External, DownloadClientNetworkPaths.PathOf(DownloadClientKind.Qbittorrent));
        }

        [TestMethod]
        public void PathOf_UsenetAndDirect_FollowTheirServersAndSources()
        {
            Assert.AreEqual(NetworkPathType.Direct, DownloadClientNetworkPaths.PathOf(DownloadClientKind.Usenet, [false, false]));
            Assert.AreEqual(NetworkPathType.Vpn, DownloadClientNetworkPaths.PathOf(DownloadClientKind.Usenet, [true, true]));
            Assert.AreEqual(NetworkPathType.Mixed, DownloadClientNetworkPaths.PathOf(DownloadClientKind.Usenet, [true, false]));
            Assert.AreEqual(NetworkPathType.Mixed, DownloadClientNetworkPaths.PathOf(DownloadClientKind.Direct, [false, true, true]));
            Assert.AreEqual(NetworkPathType.Direct, DownloadClientNetworkPaths.PathOf(DownloadClientKind.Direct, []));
            // The others never follow a source: the engine is always VPN, the external clients are external.
            Assert.AreEqual(NetworkPathType.Vpn, DownloadClientNetworkPaths.PathOf(DownloadClientKind.Torrent, [false]));
            Assert.AreEqual(NetworkPathType.External, DownloadClientNetworkPaths.PathOf(DownloadClientKind.Sabnzbd, [true]));
        }

        [TestMethod]
        public void PathOfDownload_FollowsItsConnection()
        {
            Assert.AreEqual(NetworkPathType.Vpn, DownloadClientNetworkPaths.PathOfDownload(DownloadClientKind.Usenet, true));
            Assert.AreEqual(NetworkPathType.Direct, DownloadClientNetworkPaths.PathOfDownload(DownloadClientKind.Direct, false));
            Assert.AreEqual(NetworkPathType.Vpn, DownloadClientNetworkPaths.PathOfDownload(DownloadClientKind.Torrent, false));
            Assert.AreEqual(NetworkPathType.External, DownloadClientNetworkPaths.PathOfDownload(DownloadClientKind.Qbittorrent, true));
            Assert.IsNull(DownloadClientNetworkPaths.PathOfDownload(null, true));
        }

        [TestMethod]
        public void ExitOf_DifferentAddress_IsOwnVpn()
        {
            Assert.AreEqual(ExternalExitCheck.OwnVpn, DownloadClientNetworkPaths.ExitOf("198.51.100.7", null, "192.0.2.10"));
            Assert.AreEqual(ExternalExitCheck.OwnVpn, DownloadClientNetworkPaths.ExitOf(null, "2001:db8::7", "2001:db8::10"));
        }

        [TestMethod]
        public void ExitOf_SameAddress_IsSameAsHost()
        {
            Assert.AreEqual(ExternalExitCheck.SameAsHost, DownloadClientNetworkPaths.ExitOf("192.0.2.10", null, "192.0.2.10"));
            Assert.AreEqual(ExternalExitCheck.SameAsHost, DownloadClientNetworkPaths.ExitOf(null, "2001:db8:0:0::10", "2001:db8::10"));
        }

        [TestMethod]
        public void ExitOf_OtherFamilyOrMissing_IsUnknown()
        {
            // The host is IPv4 but the client only reports IPv6 (and the reverse): nothing is compared.
            Assert.AreEqual(ExternalExitCheck.Unknown, DownloadClientNetworkPaths.ExitOf(null, "2001:db8::7", "192.0.2.10"));
            Assert.AreEqual(ExternalExitCheck.Unknown, DownloadClientNetworkPaths.ExitOf("198.51.100.7", null, "2001:db8::10"));
            Assert.AreEqual(ExternalExitCheck.Unknown, DownloadClientNetworkPaths.ExitOf(null, null, "192.0.2.10"));
            Assert.AreEqual(ExternalExitCheck.Unknown, DownloadClientNetworkPaths.ExitOf("198.51.100.7", null, null));
            Assert.AreEqual(ExternalExitCheck.Unknown, DownloadClientNetworkPaths.ExitOf("not an address", null, "192.0.2.10"));
        }

        private static VpnTunnelV1 Tunnel(VpnTunnelPhase phase, string? country, int leases) => new(phase, null, null, null, 0, 0, null, country, null, false, leases, null);

        private static VpnProfileHealth Health(long id) => new(id, 0, "SE", true, true, true, DateTimeOffset.UnixEpoch);

        [TestMethod]
        public void TunnelOf_NoProfile_IsNull()
        {
            Assert.IsNull(DownloadClientNetworkPaths.TunnelOf([], _ => VpnTunnelV1.Stopped, []));
        }

        [TestMethod]
        public void TunnelOf_LeasedProfile_WinsOverVerifiedAndFirst()
        {
            var tunnels = new Dictionary<long, VpnTunnelV1>
            {
                [1] = Tunnel(VpnTunnelPhase.Stopped, null, 0),
                [2] = Tunnel(VpnTunnelPhase.Connected, "SE", 0),
                [3] = Tunnel(VpnTunnelPhase.Connected, "NL", 2)
            };
            Assert.AreEqual((VpnTunnelPhase.Connected, "NL"), DownloadClientNetworkPaths.TunnelOf([1, 2, 3], id => tunnels[id], [Health(2), Health(3)]));
        }

        [TestMethod]
        public void TunnelOf_NoLease_TakesTheFirstVerifiedProfile()
        {
            var tunnels = new Dictionary<long, VpnTunnelV1>
            {
                [1] = Tunnel(VpnTunnelPhase.Connecting, null, 0),
                [2] = Tunnel(VpnTunnelPhase.Connected, "SE", 0),
                [3] = Tunnel(VpnTunnelPhase.Connected, "NL", 0)
            };
            Assert.AreEqual((VpnTunnelPhase.Connected, "SE"), DownloadClientNetworkPaths.TunnelOf([1, 2, 3], id => tunnels[id], [Health(3), Health(2)]));
        }

        [TestMethod]
        public void TunnelOf_NothingVerified_TakesTheFirstProfile()
        {
            var tunnels = new Dictionary<long, VpnTunnelV1>
            {
                [5] = Tunnel(VpnTunnelPhase.Failed, null, 0),
                [6] = Tunnel(VpnTunnelPhase.Connecting, null, 0)
            };
            Assert.AreEqual((VpnTunnelPhase.Failed, (string?)null), DownloadClientNetworkPaths.TunnelOf([5, 6], id => tunnels[id], []));
        }
    }
}
