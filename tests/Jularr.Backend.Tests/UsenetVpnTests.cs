using System.Net;
using System.Net.Sockets;
using System.Text;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Service.Admin.Wanted.V1;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Network;
using Jularr.Integrations.Data.Usenet;
using Jularr.Integrations.Logic.Usenet;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    // A news server that chose VPN is reached only through a lease: no tunnel means no socket at all, and the host name is never resolved here.
    [TestClass]
    public sealed class UsenetVpnTests
    {
        private static readonly IDataProtectionProvider Protection = new EphemeralDataProtectionProvider();

        private static AcquisitionConnectionData Connection(string host, int port, bool useVpn) =>
            new(1, "News", AcquisitionConnectionType.Usenet, null, Protection.CreateProtector(AcquisitionConnectionInput.ProtectorPurpose).Protect(Encoding.UTF8.GetBytes("news-secret")), true, 50, [], null, null, null, null, 1, "reader", 1, null, [], true, null, null, 0, 0, null, host, port, false, useVpn: useVpn);

        private static async Task WithJobAsync(Func<UsenetJob, NetworkRoutes, Task> test)
        {
            var directory = Path.Combine(Path.GetTempPath(), "jularr-usenet-vpn-" + Guid.NewGuid().ToString("N"));
            var options = new VpnOptions { WireproxyPath = Path.Combine(directory, "none"), WorkPath = Path.Combine(directory, "work"), CheckAliveAddress = null };
            await using var tunnels = new VpnTunnels(Options.Create(options), new EphemeralDataProtectionProvider(), TimeProvider.System, NullLogger<VpnTunnels>.Instance);
            var routes = new NetworkRoutes(tunnels, TimeProvider.System);
            await using var downloader = new UsenetDownloader();
            await test(new UsenetJob(downloader, new ArchiveTools(), Protection, new DownloadSpeeds(TimeProvider.System), routes), routes);
        }

        // A listener standing where a direct connection would arrive.
        private sealed class DirectListener : IDisposable
        {
            private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

            public DirectListener() => _listener.Start();

            public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

            public async Task<bool> WasReachedAsync()
            {
                await Task.Delay(300);
                return _listener.Pending();
            }

            public void Dispose() => _listener.Stop();
        }

        [TestMethod]
        public Task Test_VpnServerWithoutTunnel_AnswersVpnUnavailable_AndOpensNoSocket() => WithJobAsync(async (job, routes) =>
        {
            using var direct = new DirectListener();
            var server = Connection("127.0.0.1", direct.Port, true);

            var failure = await Assert.ThrowsExactlyAsync<TunnelUnavailableException>(() => job.TestAsync(server, token => routes.AcquireAsync([], server.UseVpn, token), CancellationToken.None));

            Assert.AreEqual("vpn_unavailable", failure.ReasonKey);
            Assert.IsFalse(await direct.WasReachedAsync(), "A VPN server must never be connected directly.");
        });

        [TestMethod]
        public Task Test_DirectServer_StaysDirect_WithNoLease() => WithJobAsync(async (job, routes) =>
        {
            await using var news = new UsenetTests.FakeNewsServer("reader", "news-secret");
            var server = Connection("127.0.0.1", news.Port, false);
            Assert.IsNull(job.Server(server, null).Connector);

            await job.TestAsync(server, token => routes.AcquireAsync([], server.UseVpn, token), CancellationToken.None);

            Assert.AreEqual(1, news.Logins.Count);
        });

        [TestMethod]
        public async Task Connector_ReceivesTheHostNameUnresolved_AndIsTheOnlySocket()
        {
            // The name has no address: a lookup here could not reach the server, so reaching it proves the name went to the connector as it is.
            await using var news = new UsenetTests.FakeNewsServer("reader", "news-secret");
            var seen = new List<(string Host, int Port)>();
            var server = new UsenetServer("news.example.test", 563, false, "reader", "news-secret", 1, async (host, port, token) =>
            {
                seen.Add((host, port));
                var client = new TcpClient { NoDelay = true };
                await client.ConnectAsync(IPAddress.Loopback, news.Port, token);
                return client.GetStream();
            });
            await using var downloader = new UsenetDownloader();

            await downloader.TestAsync(server, CancellationToken.None);

            CollectionAssert.AreEqual(new[] { ("news.example.test", 563) }, seen);
            Assert.AreEqual(1, news.Logins.Count);
        }

        [TestMethod]
        public async Task LostTunnel_EndsThePassWithTheTunnelFailure_AndNeverFallsBackToDirect()
        {
            using var staging = new TemporaryDirectory();
            using var direct = new DirectListener();
            var file = new NzbFile("lost.mkv", [new NzbSegment(1, 100, "lost@example.test")]);
            var server = new UsenetServer("127.0.0.1", direct.Port, false, "reader", "news-secret", 2, (_, _, _) => throw new TunnelUnavailableException("vpn_unavailable"));
            await using var downloader = new UsenetDownloader();

            var failure = await Assert.ThrowsExactlyAsync<TunnelUnavailableException>(() =>
                downloader.DownloadAsync(server, [file], staging.Path, new HashSet<string>(), DateTimeOffset.UtcNow.AddSeconds(15), 1_000_000, CancellationToken.None));

            Assert.AreEqual("vpn_unavailable", failure.ReasonKey);
            Assert.IsFalse(await direct.WasReachedAsync(), "A lost tunnel must not be replaced by a direct connection.");
        }

        [TestMethod]
        public async Task VpnSessions_DoNotOutliveThePass()
        {
            // The lease ends with the pass, so no session through it may wait in the pool for the next one.
            await using var news = new UsenetTests.FakeNewsServer("reader", "news-secret");
            var connects = 0;
            var server = new UsenetServer("127.0.0.1", news.Port, false, "reader", "news-secret", 1, async (host, port, token) =>
            {
                Interlocked.Increment(ref connects);
                var client = new TcpClient { NoDelay = true };
                await client.ConnectAsync(host, port, token);
                return client.GetStream();
            });
            news.Publish("pool.mkv", new byte[2_000], 2);
            var files = NzbReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(news.Nzb("pool.mkv")))).Files;
            await using var downloader = new UsenetDownloader();

            for (var pass = 0; pass < 2; pass++)
            {
                using var staging = new TemporaryDirectory();
                await downloader.DownloadAsync(server, files, staging.Path, new HashSet<string>(), DateTimeOffset.UtcNow.AddSeconds(15), 1_000_000, CancellationToken.None);
            }

            Assert.AreEqual(2, connects);
        }
    }
}
