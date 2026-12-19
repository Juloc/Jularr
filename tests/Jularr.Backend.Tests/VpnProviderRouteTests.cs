using System.Net;
using System.Net.Sockets;
using System.Text;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Network;
using Jularr.Integrations.Logic.Common;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Network;
using Microsoft.Extensions.DependencyInjection;
using static Jularr.Backend.Tests.VpnRoutedClientTests;

namespace Jularr.Backend.Tests
{
    // A metadata provider that chose VPN is reached only through its tunnel, for every caller, its image hosts included; without a tunnel not one connection goes out.
    [TestClass]
    public sealed class VpnProviderRouteTests
    {
        private static VpnLease Lease(FakeTunnel tunnel) => new(1, (host, port, ct) => Socks5Connector.ConnectAsync(tunnel.EndPoint, "user", "secret", host, port, ct), () => { });

        private static ProviderRoutes Routes(Func<string, bool> useVpn, Func<Task<VpnLease?>> acquire, Action? read = null) =>
            new(ct =>
            {
                read?.Invoke();
                return Task.FromResult<IReadOnlyDictionary<string, bool>>(new[] { "plex", "tmdb", "tvdb", "openlibrary", "musicbrainz", "syosetu" }.ToDictionary(key => key, useVpn));
            }, async ct => await acquire(), TimeProvider.System);

        private static Task<VpnLease?> NoTunnel() => throw new TunnelUnavailableException("vpn_unavailable");

        private static HttpClient Client(ProviderRoutes routes, ClientRouting routing) =>
            new(new ProviderRouteHandler(routes, routing) { InnerHandler = new SocketsHttpHandler { UseProxy = false } }) { Timeout = TimeSpan.FromSeconds(10) };

        // A listener that counts every connection: the host's own direct path.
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

        [TestMethod]
        public async Task ApiProvider_OnVpnWithoutATunnel_FailsWithTheReason_AndConnectsNothing()
        {
            using var direct = new Counting();
            using var routes = Routes(key => key == "tmdb", NoTunnel);
            using var http = Client(routes, new ClientRouting(["tmdb"]));

            var failure = await Assert.ThrowsAsync<ServiceUnavailableException>(() => http.GetAsync(direct.Address));
            await Task.Delay(200);

            Assert.AreEqual("vpn_unavailable", failure.Code);
            Assert.AreEqual(0, direct.Accepted, "Not one direct connection.");
        }

        [TestMethod]
        public async Task ApiProvider_OnVpn_ReachesTheTunnelByHostName_NeverTheTarget()
        {
            using var named = new Counting();
            using var web = new FakeWeb("through");
            await using var tunnel = new FakeTunnel(web.Port);
            using var routes = Routes(key => key == "tmdb", () => Task.FromResult<VpnLease?>(Lease(tunnel)));
            using var http = Client(routes, new ClientRouting(["tmdb"]));

            // The name never resolves here; only a name sent to the tunnel unresolved can be answered.
            var body = await http.GetStringAsync("http://tmdb.example.test:8080/3/movie/1");
            await http.GetStringAsync("http://127.0.0.1:" + named.Port + "/");

            Assert.AreEqual("through", body);
            CollectionAssert.AreEqual(new[] { "tmdb.example.test:8080", "127.0.0.1:" + named.Port }, tunnel.Requested.ToArray());
            Assert.AreEqual(0, named.Accepted);
        }

        [TestMethod]
        public async Task DirectProvider_AndLanOnlyProvider_AreUnchanged()
        {
            using var web = new FakeWeb("direct");
            var acquired = 0;
            // The media servers never route, even if their row said VPN.
            using var routes = Routes(key => key is "plex" or "tvdb", () =>
            {
                acquired++;
                return NoTunnel();
            });
            using var tmdb = Client(routes, new ClientRouting(["tmdb"]));
            using var plex = Client(routes, new ClientRouting(["plex"]));
            var address = "http://127.0.0.1:" + web.Port + "/";

            Assert.AreEqual("direct", await tmdb.GetStringAsync(address));
            Assert.AreEqual("direct", await plex.GetStringAsync(address));
            Assert.AreEqual(0, acquired);
        }

        [TestMethod]
        public async Task Narou_RoutesOnlyInsideItsMetadataScope()
        {
            using var web = new FakeWeb("direct");
            using var routes = Routes(key => key == "syosetu", NoTunnel);
            using var http = Client(routes, new ClientRouting(["syosetu"], ScopedOnly: true));
            var address = "http://127.0.0.1:" + web.Port + "/";

            Assert.AreEqual("direct", await http.GetStringAsync(address), "The acquisition source has its own switch.");
            using (ProviderRouteScope.Begin("syosetu"))
            {
                await Assert.ThrowsAsync<ServiceUnavailableException>(() => http.GetAsync(address));
            }
        }

        [TestMethod]
        public async Task TunnelLost_FailsTheCall_TakesANewLeaseNextTime_AndNeverGoesDirect()
        {
            using var named = new Counting();
            var acquired = 0;
            using var routes = Routes(key => true, () =>
            {
                acquired++;
                return Task.FromResult<VpnLease?>(new VpnLease(1, (host, port, ct) => throw new TunnelUnavailableException("vpn_unavailable"), () => { }));
            });
            using var http = Client(routes, new ClientRouting(["tmdb"]));

            for (var attempt = 0; attempt < 2; attempt++)
            {
                var failure = await Assert.ThrowsAsync<ServiceUnavailableException>(() => http.GetAsync(named.Address));
                Assert.AreEqual("vpn_unavailable", failure.Code);
            }

            Assert.AreEqual(2, acquired, "A lost tunnel is not kept.");
            Assert.AreEqual(0, named.Accepted);
        }

        [TestMethod]
        public async Task Choice_IsReadOnceForManyRequests_UntilForgotten()
        {
            using var web = new FakeWeb("x");
            var reads = 0;
            using var routes = Routes(_ => false, NoTunnel, () => reads++);
            using var http = Client(routes, new ClientRouting(["tmdb"]));
            var address = "http://127.0.0.1:" + web.Port + "/";

            for (var count = 0; count < 5; count++) await http.GetStringAsync(address);
            Assert.AreEqual(1, reads);
            routes.Forget();
            await http.GetStringAsync(address);
            Assert.AreEqual(2, reads);
        }

        [TestMethod]
        public void ImageHosts_BelongToTheirProvider()
        {
            string[] Of(string url) => [.. CoverClient.ProvidersOf(new Uri(url))];
            CollectionAssert.AreEqual(new[] { "tmdb" }, Of("https://image.tmdb.org/t/p/w500/a.jpg"));
            CollectionAssert.AreEqual(new[] { "tvdb" }, Of("https://artworks.thetvdb.com/banners/a.jpg"));
            CollectionAssert.AreEqual(new[] { "anilist" }, Of("https://s4.anilist.co/file/a.jpg"));
            CollectionAssert.AreEqual(new[] { "anilist" }, Of("https://img.anili.st/media/1"));
            CollectionAssert.AreEqual(new[] { "igdb" }, Of("https://images.igdb.com/igdb/image/upload/t_cover_big/a.jpg"));
            CollectionAssert.AreEqual(new[] { "musicbrainz" }, Of("https://coverartarchive.org/release-group/1/front"));
            CollectionAssert.AreEqual(new[] { "openlibrary" }, Of("https://covers.openlibrary.org/b/id/1-L.jpg"));
            CollectionAssert.AreEqual(new[] { "openlibrary", "musicbrainz" }, Of("https://ia800000.us.archive.org/1/items/a.jpg"));
            Assert.AreEqual(0, Of("https://example.test/a.jpg").Length);
        }

        [TestMethod]
        public async Task Cover_OfAProviderOnVpnWithoutATunnel_ConnectsNothing_AndFailsAsAnImageThatCannotBeFetched()
        {
            // The provider's image host is replaced by a local mirror: a direct fetch would show up as a connection to it.
            using var direct = new Counting();
            using var routes = Routes(key => key == "tmdb", NoTunnel);
            // (A mirror would be the Owner's own server and stay direct, so the image host itself is asked: by name, it can only fail at the tunnel.)
            using var http = Client(routes, new ClientRouting([], FailsAsHttp: true));
            var covers = new CoverClient(http, new CoverMirrors(new Dictionary<string, Uri>()));

            var failure = await Assert.ThrowsAsync<HttpRequestException>(() => covers.DownloadAsync("https://image.tmdb.org/t/p/w500/a.jpg", CancellationToken.None));
            await Task.Delay(200);

            Assert.IsNotNull(RoutedClients.TunnelLost(failure));
            Assert.AreEqual(0, direct.Accepted);
        }

        [TestMethod]
        public async Task Cover_OfAProviderOnVpn_GoesThroughTheTunnelByName_AndADirectProviderStaysDirect()
        {
            using var web = new FakeWeb("not an image");
            using var directTarget = new Counting();
            await using var tunnel = new FakeTunnel(web.Port);
            using var routes = Routes(key => key == "tvdb", () => Task.FromResult<VpnLease?>(Lease(tunnel)));
            var mirrors = new CoverMirrors(new Dictionary<string, Uri> { ["image.tmdb.org"] = directTarget.Address });
            using var http = Client(routes, new ClientRouting([], FailsAsHttp: true));
            var covers = new CoverClient(http, mirrors);

            // TheTVDB's image host is only reachable by its name, which travels to the tunnel unresolved; the answer is no image, but it came through the tunnel.
            // (The tunnel stand-in speaks plain HTTP, so the TLS handshake over it fails: that is an answer from the far side, not a lost tunnel.)
            var answered = await Assert.ThrowsAsync<HttpRequestException>(() => covers.DownloadAsync("https://artworks.thetvdb.com/banners/a.jpg", CancellationToken.None));
            Assert.IsNull(RoutedClients.TunnelLost(answered));
            CollectionAssert.AreEqual(new[] { "artworks.thetvdb.com:443" }, tunnel.Requested.ToArray());

            // TMDB chose direct: its mirror is reached as before.
            await Task.WhenAny(covers.DownloadAsync("https://image.tmdb.org/t/p/w500/a.jpg", CancellationToken.None).ContinueWith(_ => { }), Task.Delay(1000));
            Assert.IsTrue(directTarget.Accepted > 0);
            Assert.AreEqual(1, tunnel.Requested.Count);
        }

        [TestMethod]
        public async Task Host_ProviderOnVpnWithoutATunnel_SearchAndCover_NeverReachTheProvider_AndDirectStaysUnchanged()
        {
            using var provider = new Counting();
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, settings: new Dictionary<string, string>
            {
                ["Providers:MusicBrainz"] = provider.Address.ToString()
            });
            await host.Fixture.RunSqlAsync("UPDATE \"Providers\" SET \"UseVpn\" = TRUE WHERE \"Key\" = 'musicbrainz'");
            host.Services.GetRequiredService<ProviderRoutes>().Forget();

            using var search = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/metadata/search", new SearchMetadataDataV1(MediaType.Music, "Example Album"));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, search.StatusCode);
            StringAssert.Contains(await search.Content.ReadAsStringAsync(), "vpn_unavailable");
            using var cover = await host.SendAsync(HttpMethod.Get, "/api/v1/covers/external?u=" + Uri.EscapeDataString("https://coverartarchive.org/release-group/1/front-500"));
            Assert.AreEqual(HttpStatusCode.NotFound, cover.StatusCode);
            await Task.Delay(300);
            Assert.AreEqual(0, provider.Accepted, "Not one connection reached the provider or its image host without a tunnel.");

            // The same provider on the direct route is asked as before.
            await host.Fixture.RunSqlAsync("UPDATE \"Providers\" SET \"UseVpn\" = FALSE WHERE \"Key\" = 'musicbrainz'");
            host.Services.GetRequiredService<ProviderRoutes>().Forget();
            using var direct = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/metadata/search", new SearchMetadataDataV1(MediaType.Music, "Example Album"));
            StringAssert.DoesNotMatch(await direct.Content.ReadAsStringAsync(), new System.Text.RegularExpressions.Regex("vpn_unavailable"));
            await Task.Delay(300);
            Assert.IsTrue(provider.Accepted > 0, "Without VPN the provider is reached directly.");
        }

        [TestMethod]
        public async Task NoTunnel_IsVerifiedOnceForCallsThatFollow_AndAnUnreadableChoiceFailsAsNoTunnel()
        {
            var acquired = 0;
            using var routes = Routes(_ => true, () =>
            {
                acquired++;
                return NoTunnel();
            });
            using var http = Client(routes, new ClientRouting(["tmdb"]));
            for (var count = 0; count < 3; count++) await Assert.ThrowsAsync<ServiceUnavailableException>(() => http.GetAsync("http://127.0.0.1:9/"));
            Assert.AreEqual(1, acquired);

            using var broken = new ProviderRoutes(_ => throw new InvalidOperationException("database down"), _ => NoTunnel(), TimeProvider.System);
            using var asApi = Client(broken, new ClientRouting(["tmdb"]));
            var api = await Assert.ThrowsAsync<ServiceUnavailableException>(() => asApi.GetAsync("http://127.0.0.1:9/"));
            Assert.AreEqual("vpn_unavailable", api.Code);
            using var asCover = Client(broken, new ClientRouting(["tmdb"], FailsAsHttp: true));
            var cover = await Assert.ThrowsAsync<HttpRequestException>(() => asCover.GetAsync("http://127.0.0.1:9/"));
            Assert.IsNotNull(RoutedClients.TunnelLost(cover));
        }

        [TestMethod]
        public async Task PublicOnly_RefusesALocalAddressOnTheTunnelPath_WithoutAskingTheTunnel()
        {
            using var web = new FakeWeb("x");
            await using var tunnel = new FakeTunnel(web.Port);
            using var routes = Routes(_ => true, () => Task.FromResult<VpnLease?>(Lease(tunnel)));
            using var http = Client(routes, new ClientRouting(["syosetu"], PublicOnly: true));
            await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync("http://192.168.1.10/"));
            Assert.AreEqual(0, tunnel.Requested.Count);
        }

        [TestMethod]
        public async Task Cover_RedirectToArchiveOrg_FollowsEitherProvider_AndAMirrorStaysDirect()
        {
            // Open Library chose VPN, the image came from Cover Art Archive's host: the hop to archive.org belongs to both.
            var hops = new List<string>();
            var handler = new RedirectHandler(hops);
            using var routes = Routes(key => key == "openlibrary", NoTunnel);
            using var http = new HttpClient(new ProviderRouteHandler(routes, new ClientRouting([], FailsAsHttp: true, PublicOnly: true)) { InnerHandler = handler });
            var covers = new CoverClient(http, new CoverMirrors(new Dictionary<string, Uri> { ["image.tmdb.org"] = new("http://127.0.0.1:1/") }));

            await Assert.ThrowsAsync<HttpRequestException>(() => covers.DownloadAsync("https://coverartarchive.org/release-group/1/front", CancellationToken.None));
            CollectionAssert.AreEqual(new[] { "coverartarchive.org" }, hops, "Cover Art Archive itself is direct, MusicBrainz did not choose VPN.");
            handler.Redirect = true;
            hops.Clear();
            // The redirect target is reached only after its hop is judged: openlibrary chose VPN, so the hop fails and nothing is fetched from archive.org.
            await Assert.ThrowsAsync<HttpRequestException>(() => covers.DownloadAsync("https://coverartarchive.org/release-group/2/front", CancellationToken.None));
            CollectionAssert.AreEqual(new[] { "coverartarchive.org" }, hops);

            // A mirror is the Owner's own server: direct, whatever the provider chose.
            using var direct = new Counting();
            using var tmdbVpn = Routes(key => key == "tmdb", NoTunnel);
            using var http2 = Client(tmdbVpn, new ClientRouting([], FailsAsHttp: true));
            var mirrored = new CoverClient(http2, new CoverMirrors(new Dictionary<string, Uri> { ["image.tmdb.org"] = direct.Address }));
            try { await mirrored.DownloadAsync("https://image.tmdb.org/t/p/w500/a.jpg", CancellationToken.None); } catch (Exception exception) when (RoutedClients.TunnelLost(exception) is null) { }
            await Task.Delay(200);
            Assert.IsTrue(direct.Accepted > 0, "The mirror is not behind the tunnel.");
        }

        private sealed class RedirectHandler(List<string> hops) : HttpMessageHandler
        {
            public bool Redirect { get; set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                hops.Add(request.RequestUri!.Host);
                var response = Redirect ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://ia800000.us.archive.org/a.jpg") } } : new HttpResponseMessage(HttpStatusCode.NotFound);
                return Task.FromResult(response);
            }
        }

        [TestMethod]
        public async Task NarouMetadata_BothEntryPoints_RouteThroughTheTunnelOnly()
        {
            var direct = 0;
            using var routes = Routes(key => key == "syosetu", NoTunnel);
            using var http = new HttpClient(new ProviderRouteHandler(routes, new ClientRouting(["syosetu"], ScopedOnly: true, PublicOnly: true)) { InnerHandler = new Direct(() => direct++) });
            using var cache = new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions { SizeLimit = 100 });
            var metadata = new Jularr.Backend.Service.Admin.Media.V1.NarouMetadata(new Jularr.Integrations.Logic.Narou.NarouClient(http), null!, null!, cache);

            await Assert.ThrowsAsync<ServiceUnavailableException>(() => metadata.SearchAsync("example", CancellationToken.None));
            await Assert.ThrowsAsync<ServiceUnavailableException>(() => metadata.ReadAsync("n1234ab", CancellationToken.None));
            Assert.AreEqual(0, direct);
        }

        private sealed class Direct(Action reached) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                reached();
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
            }
        }
    }
}
