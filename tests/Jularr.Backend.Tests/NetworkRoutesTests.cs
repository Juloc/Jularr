using Jularr.Backend.Data.Logic.Network;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Network;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class NetworkRoutesTests
    {
        private static async Task WithRoutesAsync(Func<VpnTunnels, NetworkRoutes, Task> test)
        {
            var directory = Path.Combine(Path.GetTempPath(), "jularr-routes-" + Guid.NewGuid().ToString("N"));
            var options = new VpnOptions { WireproxyPath = Path.Combine(directory, "none"), WorkPath = Path.Combine(directory, "work"), CheckAliveAddress = null };
            await using var tunnels = new VpnTunnels(Options.Create(options), new EphemeralDataProtectionProvider(), TimeProvider.System, NullLogger<VpnTunnels>.Instance);
            await test(tunnels, new NetworkRoutes(tunnels, TimeProvider.System));
        }

        [TestMethod]
        public Task Direct_IsNull_AndNoTunnelIsTouched() => WithRoutesAsync(async (tunnels, routes) =>
        {
            // A profile that would fail if it were tried: direct never looks at the profiles.
            var lease = await routes.AcquireAsync([new VpnProfileSecretData(1, [1, 2, 3])], false, CancellationToken.None);

            Assert.IsNull(lease);
            Assert.IsFalse(tunnels.IsRunning);
            Assert.AreEqual(0, tunnels.Health().Count);
        });

        [TestMethod]
        public Task Vpn_WithoutAProfile_Throws_NeverNull() => WithRoutesAsync(async (tunnels, routes) =>
        {
            var failure = await Assert.ThrowsExactlyAsync<TunnelUnavailableException>(() => routes.AcquireAsync([], true, CancellationToken.None));

            Assert.AreEqual("vpn_unavailable", failure.ReasonKey);
            Assert.IsFalse(tunnels.IsRunning);
        });

        [TestMethod]
        public Task Vpn_WithoutAVerifiedTunnel_Throws_AndStartsNothing() => WithRoutesAsync(async (tunnels, routes) =>
        {
            // A configuration this installation cannot read is an unusable tunnel: skipped, and with no other profile the route fails closed.
            var failure = await Assert.ThrowsExactlyAsync<TunnelUnavailableException>(() => routes.AcquireAsync([new VpnProfileSecretData(1, [1, 2, 3]), new VpnProfileSecretData(2, [4])], true, CancellationToken.None));

            Assert.AreEqual("vpn_unavailable", failure.ReasonKey);
            Assert.IsFalse(tunnels.IsRunning);
        });
    }
}
