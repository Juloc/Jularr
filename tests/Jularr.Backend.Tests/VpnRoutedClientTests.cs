using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Network;
using Jularr.Integrations.Logic.Common;
using Jularr.Integrations.Logic.Network;
using Jularr.Integrations.Logic.Newznab;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    // A source that chose VPN is reached only through its tunnel: by host name (no local lookup), and with no tunnel at no socket at all.
    [TestClass]
    public sealed class VpnRoutedClientTests
    {
        private static IServiceProvider Services(bool publicOnly = false)
        {
            var services = new ServiceCollection();
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton(new NewznabGate(TimeSpan.Zero));
            services.AddSingleton(new ClientProfile<NewznabClient>(new ClientProfile(ExternalCallLimits.Download(10, TimeSpan.FromMinutes(1)), 4, false, null, null, publicOnly)));
            return services.BuildServiceProvider();
        }

        private static VpnLease Lease(FakeTunnel tunnel, Action? release = null) =>
            new(1, (host, port, ct) => Socks5Connector.ConnectAsync(tunnel.EndPoint, "user", "secret", host, port, ct), release ?? (() => { }));

        [TestMethod]
        public async Task Routed_GoesThroughTheTunnelByHostName_AndNeverResolvesItLocally()
        {
            using var web = new FakeWeb("hello");
            await using var tunnel = new FakeTunnel(web.Port);
            using var routed = RoutedClients.Create<NewznabClient>(Services(), Lease(tunnel));

            // A name under .test never resolves: the call can only succeed when the name travels to the tunnel unresolved.
            var bytes = await routed.Client.ReadFileAsync(new Uri("http://indexer.example.test:8080/getnzb/abc"), CancellationToken.None);

            Assert.AreEqual("hello", Encoding.ASCII.GetString(bytes));
            CollectionAssert.AreEqual(new[] { "indexer.example.test:8080" }, tunnel.Requested.ToArray());
        }

        [TestMethod]
        public async Task Routed_NeverConnectsToTheTargetDirectly()
        {
            // The target as the link names it listens here; the tunnel relays to another server. A direct connection would show up as a pending accept.
            using var named = new TcpListener(IPAddress.Loopback, 0);
            named.Start();
            var namedPort = ((IPEndPoint)named.LocalEndpoint).Port;
            using var web = new FakeWeb("through");
            await using var tunnel = new FakeTunnel(web.Port);
            using var routed = RoutedClients.Create<NewznabClient>(Services(), Lease(tunnel));

            var bytes = await routed.Client.ReadFileAsync(new Uri("http://127.0.0.1:" + namedPort + "/file"), CancellationToken.None);

            Assert.AreEqual("through", Encoding.ASCII.GetString(bytes));
            Assert.IsFalse(named.Pending(), "No direct connection to the named target.");
            CollectionAssert.AreEqual(new[] { "127.0.0.1:" + namedPort }, tunnel.Requested.ToArray());
        }

        [TestMethod]
        public async Task Routed_LeaseEnded_ConnectsNothing_NotEvenDirectly()
        {
            using var named = new TcpListener(IPAddress.Loopback, 0);
            named.Start();
            var namedPort = ((IPEndPoint)named.LocalEndpoint).Port;
            using var web = new FakeWeb("never");
            await using var tunnel = new FakeTunnel(web.Port);
            var lease = Lease(tunnel);
            using var routed = RoutedClients.Create<NewznabClient>(Services(), lease);
            lease.Dispose();

            var failure = await Assert.ThrowsAsync<Exception>(() => routed.Client.ReadFileAsync(new Uri("http://127.0.0.1:" + namedPort + "/file"), CancellationToken.None), "");

            Assert.IsNotNull(RoutedClients.TunnelLost(failure));
            Assert.IsFalse(named.Pending());
            Assert.AreEqual(0, tunnel.Requested.Count, "The ended lease did not even reach the tunnel.");
        }

        [TestMethod]
        public async Task Routed_TunnelLostDuringUse_FailsWithTheReason_AndNeverFallsBackToDirect()
        {
            using var named = new TcpListener(IPAddress.Loopback, 0);
            named.Start();
            var namedPort = ((IPEndPoint)named.LocalEndpoint).Port;
            var attempts = 0;
            var lease = new VpnLease(1, (host, port, ct) =>
            {
                attempts++;
                throw new TunnelUnavailableException("vpn_unavailable");
            }, () => { });
            using var routed = RoutedClients.Create<NewznabClient>(Services(), lease);

            var failure = await Assert.ThrowsAsync<Exception>(() => routed.Client.ReadFileAsync(new Uri("http://127.0.0.1:" + namedPort + "/file"), CancellationToken.None), "");

            Assert.AreEqual("vpn_unavailable", RoutedClients.TunnelLost(failure)?.ReasonKey);
            Assert.AreEqual(1, attempts);
            Assert.IsFalse(named.Pending());
        }

        [TestMethod]
        public async Task Routed_AnyFailureWhileTheTunnelIsDown_IsTheTunnelsFailure()
        {
            using var named = new TcpListener(IPAddress.Loopback, 0);
            named.Start();
            var up = true;
            var lease = new VpnLease(1, (host, port, ct) =>
            {
                up = false;
                throw new InvalidOperationException("the helper died");
            }, () => { }, () => up);
            using var routed = RoutedClients.Create<NewznabClient>(Services(), lease);

            var failure = await Assert.ThrowsAsync<Exception>(() => routed.Client.ReadFileAsync(new Uri("http://127.0.0.1:" + ((IPEndPoint)named.LocalEndpoint).Port + "/file"), CancellationToken.None), "");

            Assert.AreEqual("vpn_unavailable", RoutedClients.TunnelLost(failure)?.ReasonKey);
            Assert.IsFalse(named.Pending());
        }

        [TestMethod]
        public async Task Routed_Dispose_ReleasesTheLeaseOnce()
        {
            using var web = new FakeWeb("x");
            await using var tunnel = new FakeTunnel(web.Port);
            var released = 0;
            var routed = RoutedClients.Create<NewznabClient>(Services(), Lease(tunnel, () => released++));

            routed.Dispose();
            routed.Dispose();

            Assert.AreEqual(1, released);
        }

        [TestMethod]
        public async Task Routed_PublicOnlyClient_RefusesAnAddressOfTheLocalNetwork_WithoutAskingTheTunnel()
        {
            using var web = new FakeWeb("x");
            await using var tunnel = new FakeTunnel(web.Port);
            using var routed = RoutedClients.Create<NewznabClient>(Services(publicOnly: true), Lease(tunnel));

            var failure = await Assert.ThrowsAsync<Exception>(() => routed.Client.ReadFileAsync(new Uri("http://192.168.1.10/file"), CancellationToken.None), "");

            Assert.IsNotNull(failure);
            Assert.AreEqual(0, tunnel.Requested.Count);
        }

        [TestMethod]
        public async Task Source_OnVpnWithoutATunnel_IsNeverReached_AndDirectStaysUnchanged()
        {
            // The indexer as its link names it: a local listener that counts every connection, standing for the host's own direct path.
            using var indexer = new TcpListener(IPAddress.Loopback, 0);
            indexer.Start();
            var accepted = 0;
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    using var client = await indexer.AcceptTcpClientAsync();
                    accepted++;
                }
            });
            var address = "http://127.0.0.1:" + ((IPEndPoint)indexer.LocalEndpoint).Port + "/";
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections",
                new SaveAcquisitionConnectionDataV1("Indexer", AcquisitionConnectionType.Newznab, address, "key", true, 10, [], null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var id = (long)(await host.ScalarAsync("SELECT max(\"Id\") FROM \"AcquisitionConnections\""))!;
            await host.Fixture.RunSqlAsync("UPDATE \"AcquisitionConnections\" SET \"UseVpn\" = TRUE WHERE \"Id\" = " + id);

            // The Test button, the free text search of one indexer and the search across the indexers.
            using var tested = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections/" + id + "/test");
            var test = (await tested.Content.ReadFromJsonAsync<AcquisitionConnectionTestV1>())!;
            Assert.IsFalse(test.IsAvailable);
            Assert.AreEqual("vpn_unavailable", test.ErrorKey);

            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections/" + id + "/search", new SearchAcquisitionConnectionDataV1("example"));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, searched.StatusCode);
            StringAssert.Contains(await searched.Content.ReadAsStringAsync(), "vpn_unavailable");

            using var all = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/indexer-search", new IndexerSearchDataV1("example"));
            Assert.AreEqual(HttpStatusCode.OK, all.StatusCode, await all.Content.ReadAsStringAsync());
            var result = (await all.Content.ReadFromJsonAsync<IndexerSearchResultV1>())!;
            Assert.AreEqual("vpn_unavailable", result.Indexers.Single().ErrorKey);

            await Task.Delay(300);
            Assert.AreEqual(0, accepted, "Not one connection reached the indexer without its tunnel.");

            // The same indexer on the direct route is asked as before.
            await host.Fixture.RunSqlAsync("UPDATE \"AcquisitionConnections\" SET \"UseVpn\" = FALSE WHERE \"Id\" = " + id);
            using var direct = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections/" + id + "/test");
            var directTest = (await direct.Content.ReadFromJsonAsync<AcquisitionConnectionTestV1>())!;
            Assert.AreNotEqual("vpn_unavailable", directTest.ErrorKey);
            await Task.Delay(300);
            Assert.IsTrue(accepted > 0, "Without VPN the indexer is reached directly.");
        }

        [TestMethod]
        [DataRow(AcquisitionConnectionType.Opds)]
        [DataRow(AcquisitionConnectionType.Gutenberg)]
        [DataRow(AcquisitionConnectionType.Narou)]
        [DataRow(AcquisitionConnectionType.AnnasArchive)]
        public async Task DirectSource_OnVpnWithoutATunnel_IsNeverReached(AcquisitionConnectionType type)
        {
            using var source = new TcpListener(IPAddress.Loopback, 0);
            source.Start();
            var accepted = 0;
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    using var client = await source.AcceptTcpClientAsync();
                    accepted++;
                }
            });
            // Narō and Anna's Archive only accept their own https addresses; the others are the local listener.
            var address = type switch
            {
                AcquisitionConnectionType.Narou => "https://ncode.syosetu.com/",
                AcquisitionConnectionType.AnnasArchive => "https://annas.example.test/",
                _ => "http://127.0.0.1:" + ((IPEndPoint)source.LocalEndpoint).Port + "/"
            };
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections",
                new SaveAcquisitionConnectionDataV1("Source", type, address, null, true, 10, [], null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var id = (long)(await host.ScalarAsync("SELECT max(\"Id\") FROM \"AcquisitionConnections\""))!;
            await host.Fixture.RunSqlAsync("UPDATE \"AcquisitionConnections\" SET \"UseVpn\" = TRUE WHERE \"Id\" = " + id);

            using var tested = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections/" + id + "/test");
            var test = (await tested.Content.ReadFromJsonAsync<AcquisitionConnectionTestV1>())!;

            Assert.IsFalse(test.IsAvailable);
            Assert.AreEqual("vpn_unavailable", test.ErrorKey);
            await Task.Delay(300);
            Assert.AreEqual(0, accepted, "Not one connection reached the source without its tunnel.");
        }

        [TestMethod]
        public async Task Routed_AnnasArchive_TakesTheBrowserItIsGiven()
        {
            var services = new ServiceCollection();
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<Jularr.Integrations.Data.Common.ISourceGateResolver, Jularr.Integrations.Logic.Common.NoSourceGateResolver>();
            // The registered browser stands for the host's own; the routed client must not receive it.
            services.AddSingleton<Jularr.Integrations.Data.Browser.ISourceBrowser>(_ => throw new InvalidOperationException("The registered browser leaves the host directly."));
            services.AddSingleton(new ClientProfile<Jularr.Integrations.Logic.AnnasArchive.AnnasArchiveClient>(
                new ClientProfile(ExternalCallLimits.Download(10, TimeSpan.FromMinutes(1)), null, true, null, null, true)));
            using var web = new FakeWeb("x");
            await using var tunnel = new FakeTunnel(web.Port);

            using var routed = RoutedClients.Create<Jularr.Integrations.Logic.AnnasArchive.AnnasArchiveClient>(services.BuildServiceProvider(), Lease(tunnel),
                new Jularr.Integrations.Logic.Browser.SourceBrowser(new Jularr.Integrations.Logic.Browser.BrowserOptions { ProfilePath = Path.Combine(Path.GetTempPath(), "jularr-vpn-browser-test") }));

            Assert.IsNotNull(routed.Client);
        }

        // The browser's loopback proxy with a route: what the browser asked for, as it answers.
        private static async Task<string> ConnectViaProxyAsync(Jularr.Integrations.Data.Browser.IBrowserRoute route, string target, string? request = null)
        {
            using var proxy = new Jularr.Integrations.Logic.Browser.BrowserEgressProxy(route);
            proxy.Start();
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, proxy.Port);
            var stream = client.GetStream();
            await stream.WriteAsync(Encoding.ASCII.GetBytes("CONNECT " + target + " HTTP/1.1\r\nHost: " + target + "\r\n\r\n"));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var text = new StringBuilder();
            var buffer = new byte[1024];
            var sent = false;
            while (!timeout.IsCancellationRequested)
            {
                var read = await stream.ReadAsync(buffer, timeout.Token);
                if (read == 0) break;
                text.Append(Encoding.ASCII.GetString(buffer, 0, read));
                if (request is not null && !sent && text.ToString().Contains("200 Connection Established"))
                {
                    sent = true;
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(request));
                }

                if (request is null || text.ToString().Contains("hello")) break;
            }

            return text.ToString();
        }

        private sealed class FakeRoute(bool requiresVpn, Func<string, int, Task<Stream>>? connect = null) : Jularr.Integrations.Data.Browser.IBrowserRoute
        {
            public int Connects;

            public Task<bool> RequiresVpnAsync(CancellationToken ct) => Task.FromResult(requiresVpn);

            public Task<Stream> ConnectAsync(string host, int port, CancellationToken ct)
            {
                Interlocked.Increment(ref Connects);
                return connect?.Invoke(host, port) ?? throw new TunnelUnavailableException("vpn_unavailable");
            }
        }

        [TestMethod]
        public async Task Browser_VpnOnAndNoTunnel_RefusesTheConnect_AndOpensNoDirectSocket()
        {
            // A name that only resolves far away: a direct attempt would need a local lookup and a socket, and could not answer 403.
            var route = new FakeRoute(true);

            var answer = await ConnectViaProxyAsync(route, "annas-archive.example.test:443");

            StringAssert.Contains(answer, "403 Forbidden");
            Assert.AreEqual(1, route.Connects, "The tunnel was asked once and nothing else.");
        }

        [TestMethod]
        public async Task Browser_VpnOnAndRouteFails_RefusesTheConnect()
        {
            var route = new BrokenRoute();

            var answer = await ConnectViaProxyAsync(route, "annas-archive.example.test:443");

            StringAssert.Contains(answer, "403 Forbidden");
        }

        private sealed class BrokenRoute : Jularr.Integrations.Data.Browser.IBrowserRoute
        {
            public Task<bool> RequiresVpnAsync(CancellationToken ct) => throw new InvalidOperationException("The setting could not be read.");
            public Task<Stream> ConnectAsync(string host, int port, CancellationToken ct) => throw new InvalidOperationException("Not asked.");
        }

        [TestMethod]
        public async Task Browser_VpnOn_PrivateAddressInTheRequest_IsRefusedBeforeTheTunnel()
        {
            var route = new FakeRoute(true);

            var answer = await ConnectViaProxyAsync(route, "127.0.0.1:443");

            StringAssert.Contains(answer, "403 Forbidden");
            Assert.AreEqual(0, route.Connects);
        }

        [TestMethod]
        public async Task Browser_VpnOn_ConnectGoesThroughTheTunnelByHostName()
        {
            using var web = new FakeWeb("hello");
            await using var tunnel = new FakeTunnel(web.Port);
            var released = 0;
            var lease = Lease(tunnel, () => released++);
            var route = new FakeRoute(true, async (host, port) => await lease.ConnectAsync(host, port, CancellationToken.None));

            // A name under .test never resolves here: only a tunnel that receives it unresolved can answer.
            var answer = await ConnectViaProxyAsync(route, "annas-archive.example.test:443", "GET / HTTP/1.0\r\n\r\n");

            StringAssert.Contains(answer, "200 Connection Established");
            StringAssert.Contains(answer, "hello");
            CollectionAssert.AreEqual(new[] { "annas-archive.example.test:443" }, tunnel.Requested.ToArray());
        }

        [TestMethod]
        public async Task Browser_ResetConnections_ClosesOpenTunnels_AndTheNextConnectAsksTheRouteAgain()
        {
            using var web = new FakeWeb("hello");
            await using var tunnel = new FakeTunnel(web.Port);
            var lease = Lease(tunnel);
            var route = new FakeRoute(true, async (host, port) => await lease.ConnectAsync(host, port, CancellationToken.None));
            using var proxy = new Jularr.Integrations.Logic.Browser.BrowserEgressProxy(route);
            proxy.Start();
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, proxy.Port);
            var stream = client.GetStream();
            await stream.WriteAsync(Encoding.ASCII.GetBytes("CONNECT a.example.test:443 HTTP/1.1\r\nHost: a.example.test:443\r\n\r\n"));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var buffer = new byte[256];
            Assert.IsTrue(Encoding.ASCII.GetString(buffer, 0, await stream.ReadAsync(buffer, timeout.Token)).Contains("200"));
            Assert.AreEqual(1, route.Connects);

            proxy.DropConnections();

            Assert.AreEqual(0, await stream.ReadAsync(buffer, timeout.Token), "The open tunnel was closed.");
            var again = await ConnectViaProxyAsync(route, "b.example.test:443");
            Assert.AreEqual(2, route.Connects, "The next CONNECT asked the route again.");
            Assert.IsNotNull(again);
        }

        [TestMethod]
        public async Task Browser_VpnOff_KeepsTheDirectPathAndItsPublicCheck()
        {
            var route = new FakeRoute(false);

            var answer = await ConnectViaProxyAsync(route, "127.0.0.1:443");

            StringAssert.Contains(answer, "403 Forbidden");
            Assert.AreEqual(0, route.Connects, "A direct browser never touches the tunnel.");
        }

        // A web server that answers every request with one body.
        internal sealed class FakeWeb : IDisposable
        {
            private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
            private readonly CancellationTokenSource _stop = new();

            public FakeWeb(string body)
            {
                _listener.Start();
                Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                _ = Task.Run(async () =>
                {
                    while (!_stop.IsCancellationRequested)
                    {
                        var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                        _ = Task.Run(async () =>
                        {
                            using var _ = client;
                            var stream = client.GetStream();
                            var buffer = new byte[4096];
                            var read = await stream.ReadAsync(buffer, _stop.Token);
                            var response = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}");
                            await stream.WriteAsync(response, _stop.Token);
                        });
                    }
                });
            }

            public int Port { get; }

            public void Dispose()
            {
                _stop.Cancel();
                _listener.Stop();
            }
        }

        // A SOCKS5 tunnel stand-in (with the sign-in of the real helper) that records the names it is asked for and relays every connection to one local server.
        internal sealed class FakeTunnel : IAsyncDisposable
        {
            private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
            private readonly CancellationTokenSource _stop = new();
            private readonly System.Collections.Concurrent.ConcurrentQueue<string> _requested = new();

            public FakeTunnel(int targetPort)
            {
                _listener.Start();
                _ = Task.Run(async () =>
                {
                    while (!_stop.IsCancellationRequested)
                    {
                        var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                        _ = Task.Run(() => ServeAsync(client, targetPort));
                    }
                });
            }

            public IPEndPoint EndPoint => (IPEndPoint)_listener.LocalEndpoint;
            public IReadOnlyCollection<string> Requested => _requested;

            private async Task ServeAsync(TcpClient client, int targetPort)
            {
                using var _ = client;
                try
                {
                    var stream = client.GetStream();
                    await stream.ReadExactlyAsync(new byte[3], _stop.Token);
                    await stream.WriteAsync(new byte[] { 5, 2 }, _stop.Token);
                    var head = new byte[2];
                    await stream.ReadExactlyAsync(head, _stop.Token);
                    await stream.ReadExactlyAsync(new byte[head[1]], _stop.Token);
                    var length = new byte[1];
                    await stream.ReadExactlyAsync(length, _stop.Token);
                    await stream.ReadExactlyAsync(new byte[length[0]], _stop.Token);
                    await stream.WriteAsync(new byte[] { 1, 0 }, _stop.Token);
                    var request = new byte[5];
                    await stream.ReadExactlyAsync(request, _stop.Token);
                    // A name travels as itself (type 3); an address written in the link as its four bytes (type 1).
                    var host = new byte[request[3] == 1 ? 3 : request[4]];
                    await stream.ReadExactlyAsync(host, _stop.Token);
                    var name = request[3] == 1 ? string.Join('.', new[] { request[4] }.Concat(host)) : Encoding.ASCII.GetString(host);
                    var port = new byte[2];
                    await stream.ReadExactlyAsync(port, _stop.Token);
                    _requested.Enqueue(name + ":" + System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(port));
                    using var upstream = new TcpClient();
                    await upstream.ConnectAsync(IPAddress.Loopback, targetPort, _stop.Token);
                    await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, 0, 0 }, _stop.Token);
                    var up = upstream.GetStream();
                    await Task.WhenAny(stream.CopyToAsync(up, _stop.Token), up.CopyToAsync(stream, _stop.Token));
                }
                catch (Exception exception) when (exception is IOException or OperationCanceledException or SocketException or EndOfStreamException)
                {
                }
            }

            public async ValueTask DisposeAsync()
            {
                await _stop.CancelAsync();
                _listener.Stop();
            }
        }
    }
}
