using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Admin.Network.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Provider;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Network;
using Jularr.Integrations.Logic.Network;
using Microsoft.Extensions.DependencyInjection;
using static Jularr.Backend.Tests.VpnRoutedClientTests;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    // The /vpn switches. Switching a source to VPN (or stopping or deleting the tunnel it needs) clears every route cache in the same request, so the very next call of the source goes
    // through the tunnel or waits for one, and the host's own direct path (a local listener that counts every connection) never sees it.
    [TestClass]
    public sealed class VpnSwitchTests
    {
        private sealed class Counting : IDisposable
        {
            private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
            public int Accepted;

            public Counting()
            {
                _listener.Start();
                _ = Task.Run(async () =>
                {
                    while (true)
                    {
                        using var client = await _listener.AcceptTcpClientAsync();
                        Interlocked.Increment(ref Accepted);
                    }
                });
            }

            public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
            public Uri Address => new("http://127.0.0.1:" + Port + "/");
            public void Dispose() => _listener.Stop();
        }

        private static VpnLease Lease(FakeTunnel tunnel) => new(1, (host, port, ct) => Socks5Connector.ConnectAsync(tunnel.EndPoint, "user", "secret", host, port, ct), () => { });

        // The host's provider routes with the real choice (read from the table) and a tunnel that is up, or not, as the test says.
        private static async Task<Host> StartAsync(Func<Task<VpnLease?>> acquire, Func<Task>? resetBrowser = null)
        {
            var host = await Host.CreateAsync(media: true, services: services =>
            {
                services.AddSingleton(provider =>
                {
                    var database = provider.GetRequiredKeyedService<SqlDatabase>(SqlLane.Worker);
                    return new ProviderRoutes(async ct =>
                    {
                        await using var sql = new SqlContext(database);
                        await sql.BeginAsync(SqlAccessMode.ReadOnly, cancellationToken: ct);
                        var rows = await new LogicContext(sql).ReadProviderRoutesAsync(ct);
                        return (IReadOnlyDictionary<string, bool>)rows.ToDictionary(row => row.Key, row => row.UseVpn, StringComparer.OrdinalIgnoreCase);
                    }, async ct => await acquire(), TimeProvider.System);
                });
                services.AddSingleton(provider => new VpnRouteCaches(provider.GetRequiredService<ProviderRoutes>(), provider.GetRequiredService<NetworkRoutes>(), resetBrowser ?? (() => Task.CompletedTask), () => Task.CompletedTask));
            });
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode, await login.Content.ReadAsStringAsync());
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = TRUE WHERE \"Key\" = 'Vpn'");
            return host;
        }

        private static HttpClient Client(Host host, string provider) => new(new ProviderRouteHandler(host.Services.GetRequiredService<ProviderRoutes>(), new ClientRouting([provider]))
        {
            InnerHandler = new SocketsHttpHandler { UseProxy = false }
        })
        { Timeout = TimeSpan.FromSeconds(10) };

        private static async Task<long> ProviderIdAsync(Host host, string key)
        {
            await host.Fixture.RunSqlAsync($"INSERT INTO \"Providers\" (\"Key\", \"IsEnabled\") VALUES ('{key}', TRUE) ON CONFLICT (\"Key\") DO NOTHING");
            return (long)(await host.ScalarAsync($"SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = '{key}'"))!;
        }

        [TestMethod]
        public async Task Provider_SwitchedToVpn_TheVeryNextCallWaitsWithoutATunnel_AndNeverGoesDirect()
        {
            using var direct = new Counting();
            await using var host = await StartAsync(() => throw new TunnelUnavailableException("vpn_unavailable"));
            var id = await ProviderIdAsync(host, "tmdb");
            using var http = Client(host, "tmdb");

            // The choice is read and cached by this call: direct, one connection.
            try { await http.GetAsync(direct.Address); } catch (HttpRequestException) { }
            await Task.Delay(200);
            var accepted = direct.Accepted;
            Assert.IsTrue(accepted > 0);

            using var switched = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/network/vpn/sources/providers/" + id, new SetSourceVpnDataV1(true));
            Assert.AreEqual(HttpStatusCode.OK, switched.StatusCode, await switched.Content.ReadAsStringAsync());

            var failure = await Assert.ThrowsAsync<ServiceUnavailableException>(() => http.GetAsync(direct.Address));
            await Task.Delay(200);
            Assert.AreEqual("vpn_unavailable", failure.Code);
            Assert.AreEqual(accepted, direct.Accepted, "Not one more direct connection after the switch.");
        }

        [TestMethod]
        public async Task Provider_SwitchedToVpn_TheVeryNextCallGoesThroughTheTunnel()
        {
            using var named = new Counting();
            using var web = new FakeWeb("through");
            await using var tunnel = new FakeTunnel(web.Port);
            await using var host = await StartAsync(() => Task.FromResult<VpnLease?>(Lease(tunnel)));
            var id = await ProviderIdAsync(host, "tmdb");
            using var http = Client(host, "tmdb");
            Assert.AreEqual("through", await http.GetStringAsync("http://127.0.0.1:" + web.Port + "/"), "Direct before the switch.");
            Assert.AreEqual(0, tunnel.Requested.Count);

            using var switched = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/network/vpn/sources/providers/" + id, new SetSourceVpnDataV1(true));
            Assert.AreEqual(HttpStatusCode.OK, switched.StatusCode, await switched.Content.ReadAsStringAsync());

            Assert.AreEqual("through", await http.GetStringAsync("http://tmdb.example.test:8080/3/movie/1"));
            await http.GetStringAsync("http://127.0.0.1:" + named.Port + "/");
            CollectionAssert.AreEqual(new[] { "tmdb.example.test:8080", "127.0.0.1:" + named.Port }, tunnel.Requested.ToArray());
            Assert.AreEqual(0, named.Accepted);
        }

        [TestMethod]
        public async Task LanOnlyProvider_AndLanOnlyConnection_CannotBeSwitched()
        {
            await using var host = await StartAsync(() => throw new TunnelUnavailableException("vpn_unavailable"));
            var plex = await ProviderIdAsync(host, "plex");
            using var provider = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/network/vpn/sources/providers/" + plex, new SetSourceVpnDataV1(true));
            Assert.AreEqual(HttpStatusCode.BadRequest, provider.StatusCode, await provider.Content.ReadAsStringAsync());
            Assert.AreEqual(false, await host.ScalarAsync("SELECT \"UseVpn\" FROM \"Providers\" WHERE \"Id\" = " + plex));

            await host.Fixture.RunSqlAsync("INSERT INTO \"AcquisitionConnections\" (\"Id\", \"Name\", \"AcquisitionConnectionTypeId\", \"BaseUrl\", \"ProtectedApiKey\") VALUES (901, 'Made-up SABnzbd', 2, 'http://192.0.2.10:8080', '\\x00'), (902, 'Made-up engine', 12, NULL, NULL)");
            foreach (var id in new[] { 901, 902 })
            {
                using var connection = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/network/vpn/sources/connections/" + id, new SetSourceVpnDataV1(true));
                Assert.AreEqual(HttpStatusCode.BadRequest, connection.StatusCode, await connection.Content.ReadAsStringAsync());
            }

            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionConnections\" WHERE \"UseVpn\""));
        }

        [TestMethod]
        public async Task Indexer_SwitchedToVpn_TheVeryNextCallWaitsWithoutATunnel_AndNeverGoesDirect()
        {
            using var indexer = new Counting();
            await using var host = await StartAsync(() => throw new TunnelUnavailableException("vpn_unavailable"));
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections",
                new SaveAcquisitionConnectionDataV1("Indexer", AcquisitionConnectionType.Newznab, indexer.Address.ToString(), "key", true, 10, [], null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var id = (long)(await host.ScalarAsync("SELECT max(\"Id\") FROM \"AcquisitionConnections\""))!;

            using var before = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections/" + id + "/test");
            Assert.AreNotEqual("vpn_unavailable", (await before.Content.ReadFromJsonAsync<AcquisitionConnectionTestV1>())!.ErrorKey);
            await Task.Delay(200);
            var accepted = indexer.Accepted;
            Assert.IsTrue(accepted > 0, "Direct before the switch.");

            using var switched = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/network/vpn/sources/connections/" + id, new SetSourceVpnDataV1(true));
            Assert.AreEqual(HttpStatusCode.OK, switched.StatusCode, await switched.Content.ReadAsStringAsync());

            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"UseVpn\" FROM \"AcquisitionConnections\" WHERE \"Id\" = " + id));
            using var after = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections/" + id + "/test");
            var test = (await after.Content.ReadFromJsonAsync<AcquisitionConnectionTestV1>())!;
            await Task.Delay(300);
            Assert.AreEqual("vpn_unavailable", test.ErrorKey);
            Assert.AreEqual(accepted, indexer.Accepted, "Not one more direct connection after the switch.");
        }

        [TestMethod]
        public async Task Browser_SwitchedToVpn_ResetsItsOpenConnections_AndTheNextConnectionWaits()
        {
            var resets = 0;
            await using var host = await StartAsync(() => throw new TunnelUnavailableException("vpn_unavailable"), () =>
            {
                resets++;
                return Task.CompletedTask;
            });
            var database = host.Services.GetRequiredKeyedService<SqlDatabase>(SqlLane.Worker);
            var route = new BrowserRoutes(database, host.Services.GetRequiredService<NetworkRoutes>(), always: false);
            Assert.IsFalse(await route.RequiresVpnAsync(CancellationToken.None));

            using var switched = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/network/vpn/sources/browser", new SetSourceVpnDataV1(true));
            Assert.AreEqual(HttpStatusCode.OK, switched.StatusCode, await switched.Content.ReadAsStringAsync());

            Assert.AreEqual(1, resets, "The browser's open direct connections are dropped in the same request.");
            Assert.IsTrue(await route.RequiresVpnAsync(CancellationToken.None));
            await Assert.ThrowsAsync<TunnelUnavailableException>(() => route.ConnectAsync("example.test", 443, CancellationToken.None));
        }

        // Writes a profile row the way an import would; the fake tunnel is up exactly while a profile exists.
        private static async Task<(Host Host, long Profile, Func<int> Acquired)> StartWithProfileAsync(Counting direct, FakeTunnel tunnel)
        {
            Host? host = null;
            var acquired = 0;
            host = await StartAsync(async () =>
            {
                Interlocked.Increment(ref acquired);
                return (long)(await host!.ScalarAsync("SELECT count(*) FROM \"VpnProfiles\""))! > 0 ? Lease(tunnel) : throw new TunnelUnavailableException("vpn_unavailable");
            });
            await host.Fixture.RunSqlAsync("INSERT INTO \"VpnProfiles\" (\"Id\", \"Name\", \"ProtectedConfiguration\", \"EndpointHost\", \"EndpointPort\", \"TunnelAddresses\", \"DnsServers\", \"HasIpv6Route\") " +
                "VALUES (1, 'Made-up profile', '\\x00', 'vpn.example.test', 51820, '{10.0.0.2/32}', '{10.0.0.1}', FALSE)");
            var provider = await ProviderIdAsync(host, "tmdb");
            using var switched = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/network/vpn/sources/providers/" + provider, new SetSourceVpnDataV1(true));
            Assert.AreEqual(HttpStatusCode.OK, switched.StatusCode, await switched.Content.ReadAsStringAsync());
            return (host, 1, () => acquired);
        }

        [TestMethod]
        [DataRow("stop")]
        [DataRow("delete")]
        public async Task TunnelEnded_TheVeryNextCallOfAVpnSourceWaits_NeverDirect_AndNeverOverTheOldLease(string how)
        {
            using var direct = new Counting();
            using var web = new FakeWeb("through");
            await using var tunnel = new FakeTunnel(web.Port);
            var (host, profile, acquired) = await StartWithProfileAsync(direct, tunnel);
            await using var _ = host;
            using var http = Client(host, "tmdb");

            // The call goes through the tunnel, and its lease and pooled connection are cached for the next ones.
            Assert.AreEqual("through", await http.GetStringAsync("http://tmdb.example.test:8080/"));
            Assert.AreEqual("through", await http.GetStringAsync("http://tmdb.example.test:8080/"));
            Assert.AreEqual(1, acquired(), "The route is reused while the tunnel stands.");

            if (how == "delete")
            {
                // Deleting the only profile: the tunnel has nothing left to come from.
                using var ended = await host.SendAsync(HttpMethod.Delete, "/api/v1/admin/network/vpn/profiles/" + profile + "?version=1");
                Assert.AreEqual(HttpStatusCode.OK, ended.StatusCode, await ended.Content.ReadAsStringAsync());
            }
            else
            {
                // Stopping it: the profile is still there but its tunnel is down, which the fake stands for by taking the profile away at the same moment.
                await host.Fixture.RunSqlAsync("DELETE FROM \"VpnProfiles\"");
                using var ended = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/network/vpn/profiles/" + profile + "/stop");
                Assert.AreEqual(HttpStatusCode.OK, ended.StatusCode, await ended.Content.ReadAsStringAsync());
            }

            var failure = await Assert.ThrowsAsync<ServiceUnavailableException>(() => http.GetAsync("http://127.0.0.1:" + direct.Port + "/"));
            await Task.Delay(200);
            Assert.AreEqual("vpn_unavailable", failure.Code, "The cached lease was dropped: the next call asked for a tunnel again.");
            Assert.AreEqual(2, acquired());
            Assert.AreEqual(0, direct.Accepted, "Never a direct connection.");
        }
    
        [TestMethod]
        public async Task ProviderChoices_ReadBeforeAForget_AreNotKeptAfterIt()
        {
            var reads = 0;
            var useVpn = false;
            var release = new TaskCompletionSource();
            using var routes = new ProviderRoutes(async ct =>
            {
                var answer = useVpn;
                if (Interlocked.Increment(ref reads) == 1) await release.Task;
                return (IReadOnlyDictionary<string, bool>)new Dictionary<string, bool> { ["tmdb"] = answer };
            }, _ => throw new TunnelUnavailableException("vpn_unavailable"), TimeProvider.System);

            // A read starts (it sees the old choice), the switch is committed and forgotten, then the read ends.
            var first = routes.UsesVpnAsync(["tmdb"], CancellationToken.None);
            await Task.Delay(100);
            useVpn = true;
            routes.Forget();
            release.SetResult();
            Assert.IsFalse(await first, "The caller that started before the switch may have the old answer.");

            Assert.IsTrue(await routes.UsesVpnAsync(["tmdb"], CancellationToken.None), "The old answer was not kept.");
            Assert.AreEqual(2, reads);
        }

        [TestMethod]
        public async Task DirectUsenetPass_SwitchedToVpn_EndsAtOnce_AndOpensNoNewDirectConnection()
        {
            await using var news = new UsenetTests.FakeNewsServer("reader", "news-secret");
            news.Publish("slow.mkv", new byte[3_000], 30);
            var files = Jularr.Integrations.Logic.Usenet.NzbReader.Read(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(news.Nzb("slow.mkv")))).Files;
            var directory = Path.Combine(Path.GetTempPath(), "jularr-switch-" + Guid.NewGuid().ToString("N"));
            await using var tunnels = new VpnTunnels(Microsoft.Extensions.Options.Options.Create(new VpnOptions { WireproxyPath = Path.Combine(directory, "none"), WorkPath = Path.Combine(directory, "work"), CheckAliveAddress = null }),
                new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider(), TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<VpnTunnels>.Instance);
            var routes = new NetworkRoutes(tunnels, TimeProvider.System);
            var vpn = false;
            var watch = new DirectRouteWatch(routes, (_, _) => Task.FromResult(vpn));
            var connects = 0;
            var server = new Jularr.Integrations.Data.Usenet.UsenetServer("127.0.0.1", news.Port, false, "reader", "news-secret", 1, async (host, port, token) =>
            {
                Interlocked.Increment(ref connects);
                var client = new TcpClient { NoDelay = true };
                await client.ConnectAsync(host, port, token);
                return client.GetStream();
            });
            await using var downloader = new Jularr.Integrations.Logic.Usenet.UsenetDownloader();
            using var staging = new LibraryTests.TemporaryDirectory();
            var articles = 0;
            using var scope = watch.Begin(1, CancellationToken.None);
            var pass = downloader.DownloadAsync(server, files, staging.Path, new HashSet<string>(), DateTimeOffset.UtcNow.AddSeconds(30), 1_000_000, CancellationToken.None, 0, null, async (_, ct) =>
            {
                // Every article takes its time; the third one is when the switch is committed.
                if (Interlocked.Increment(ref articles) == 3)
                {
                    vpn = true;
                    routes.Changed();
                }

                await Task.Delay(100, ct);
            }, null, scope.Token);
            var progress = await pass;
            var seen = connects;

            Assert.IsTrue(scope.Switched);
            Assert.IsTrue(progress.Done.Count is > 0 and < 30, "The pass ended with articles left: " + progress.Done.Count);
            await Task.Delay(500);
            Assert.AreEqual(seen, connects, "No connection after the pass ended.");
        }
    }
}
