using System.Net;
using System.Net.Http.Json;
using System.Text;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Admin.Provider.V1;
using Jularr.Backend.Data.Admin.Storage.V1;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Storage;
using Jularr.Integrations.Logic.MediaServer;
using Jularr.Integrations.Logic.Newznab;
using Jularr.Integrations.Logic.Plex;
using Jularr.Integrations.Logic.Qbittorrent;
using Jularr.Integrations.Logic.Sabnzbd;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    // A stored key or password goes only to the server it was typed for.
    [TestClass]
    public sealed class StoredSecretTests
    {
        private const string Connections = "/api/v1/admin/acquisition/connections";
        private const string One = "https://one.example.com/app";
        private const string SameServerOtherPath = "https://ONE.example.com:443/other";
        private const string Two = "https://two.example.com/app";

        [TestMethod]
        [DataRow(AcquisitionConnectionType.Newznab, "ApiKey", false)]
        [DataRow(AcquisitionConnectionType.Sabnzbd, "ApiKey", true)]
        [DataRow(AcquisitionConnectionType.Qbittorrent, "Password", false)]
        public async Task Connection_AStoredSecretStaysWithItsServer(AcquisitionConnectionType type, string field, bool asksForFolder)
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var servers = new Servers();
            await using var host = await CreateHostAsync(storage.Path, servers);

            SaveAcquisitionConnectionDataV1 Data(string url, string? secret, bool folder) =>
                new("Client", type, url, field == "ApiKey" ? secret : null, true, 50, [], null, null, folder ? "/media/downloads" : null,
                    username: "test-user", password: field == "Password" ? secret : null);

            async Task<string> StoredAsync() => Convert.ToHexString((byte[])(await host.ScalarAsync("SELECT \"Protected" + field + "\" FROM \"AcquisitionConnections\""))!);
            async Task<object?> UrlAsync() => await host.ScalarAsync("SELECT \"BaseUrl\" FROM \"AcquisitionConnections\"");

            using var created = await host.SendAsync(HttpMethod.Post, Connections, Data(One, "first-secret", false));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var route = Connections + "/" + (await created.Content.ReadFromJsonAsync<CreateAcquisitionConnectionResultV1>())!.Id;
            var first = await StoredAsync();

            using var moved = await host.SendAsync(HttpMethod.Put, route, Data(Two, null, asksForFolder));
            await AssertRefusedAsync(moved, field);
            using var tested = await host.SendAsync(HttpMethod.Post, route + "/test");
            Assert.IsFalse(servers.Hosts.Contains("two.example.com"), "The new server got a request.");
            Assert.AreEqual(One, await UrlAsync());

            using var samePath = await host.SendAsync(HttpMethod.Put, route, Data(SameServerOtherPath, null, asksForFolder));
            Assert.AreEqual(HttpStatusCode.OK, samePath.StatusCode, await samePath.Content.ReadAsStringAsync());
            Assert.AreEqual(first, await StoredAsync());

            using var typed = await host.SendAsync(HttpMethod.Put, route, Data(Two, "second-secret", asksForFolder));
            Assert.AreEqual(HttpStatusCode.OK, typed.StatusCode, await typed.Content.ReadAsStringAsync());
            Assert.AreEqual(Two, await UrlAsync());
            Assert.AreNotEqual(first, await StoredAsync());
        }

        [TestMethod]
        public async Task NewsServer_AStoredPasswordStaysWithItsHostPortAndSsl()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, new Servers());

            SaveAcquisitionConnectionDataV1 Data(string newsHost, int? port, bool ssl, string? password) =>
                new("News", AcquisitionConnectionType.Usenet, null, password, true, 50, [], null, null, null, username: "test-user", host: newsHost, port: port, useSsl: ssl);

            using var created = await host.SendAsync(HttpMethod.Post, Connections, Data("one.example.com", 563, true, "first-secret"));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var route = Connections + "/" + (await created.Content.ReadFromJsonAsync<CreateAcquisitionConnectionResultV1>())!.Id;

            foreach (var data in new[] { Data("two.example.com", 563, true, null), Data("one.example.com", 119, true, null), Data("one.example.com", 563, false, null) })
            {
                using var moved = await host.SendAsync(HttpMethod.Put, route, data);
                await AssertRefusedAsync(moved, "ApiKey");
            }

            // No port means the usual one of the connection's kind.
            using var same = await host.SendAsync(HttpMethod.Put, route, Data("ONE.example.com", null, true, null));
            Assert.AreEqual(HttpStatusCode.OK, same.StatusCode, await same.Content.ReadAsStringAsync());
            using var typed = await host.SendAsync(HttpMethod.Put, route, Data("two.example.com", 119, false, "second-secret"));
            Assert.AreEqual(HttpStatusCode.OK, typed.StatusCode, await typed.Content.ReadAsStringAsync());
        }

        [TestMethod]
        [DataRow("/api/v1/admin/media-servers/Jellyfin", "ApiKey")]
        [DataRow("/api/v1/admin/providers/plex", "Token")]
        public async Task MediaServer_AStoredKeyStaysWithItsServer(string route, string field)
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var servers = new Servers();
            await using var host = await CreateHostAsync(storage.Path, servers);
            object Data(string url, string? secret) => field == "Token" ? new SavePlexServerDataV1(url, secret) : new SaveMediaServerDataV1(url, secret);

            using var connected = await host.SendAsync(HttpMethod.Post, route, Data(One, "first-secret"));
            Assert.AreEqual(HttpStatusCode.OK, connected.StatusCode, await connected.Content.ReadAsStringAsync());

            using var moved = await host.SendAsync(HttpMethod.Post, route, Data(Two, null));
            await AssertRefusedAsync(moved, field);
            Assert.IsFalse(servers.Hosts.Contains("two.example.com"), "The new server got a request.");

            using var samePath = await host.SendAsync(HttpMethod.Post, route, Data(SameServerOtherPath, null));
            Assert.AreEqual(HttpStatusCode.OK, samePath.StatusCode, await samePath.Content.ReadAsStringAsync());

            using var typed = await host.SendAsync(HttpMethod.Post, route, Data(Two, "second-secret"));
            Assert.AreEqual(HttpStatusCode.OK, typed.StatusCode, await typed.Content.ReadAsStringAsync());
            Assert.IsTrue(servers.Hosts.Contains("two.example.com"));
        }

        [TestMethod]
        public async Task Share_AStoredPasswordStaysWithItsHostUserAndDomain()
        {
            const string Route = "/api/v1/admin/storage/mounts";
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, new Servers());
            static SaveStorageMountDataV1 Data(string shareHost, string user, string? domain, string share, string? password) =>
                new("NAS", StorageProtocolType.Smb, shareHost, share, "3.1.1", user, domain, true, password);

            using var created = await host.SendAsync(HttpMethod.Post, Route, Data("one.example.com", "jularr", null, "/media", "first-secret"));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var route = Route + "/" + (await created.Content.ReadFromJsonAsync<CreateStorageMountResultV1>())!.Id;

            foreach (var data in new[] { Data("two.example.com", "jularr", null, "/media", null), Data("one.example.com", "other", null, "/media", null), Data("one.example.com", "jularr", "WORK", "/media", null) })
            {
                using var moved = await host.SendAsync(HttpMethod.Put, route, data);
                await AssertRefusedAsync(moved, "Password");
            }

            Assert.AreEqual("one.example.com", await host.ScalarAsync("SELECT \"Host\" FROM \"StorageMounts\""));
            using var same = await host.SendAsync(HttpMethod.Put, route, Data("ONE.example.com", "jularr", null, "/other", null));
            Assert.AreEqual(HttpStatusCode.OK, same.StatusCode, await same.Content.ReadAsStringAsync());
            using var typed = await host.SendAsync(HttpMethod.Put, route, Data("two.example.com", "other", null, "/media", "second-secret"));
            Assert.AreEqual(HttpStatusCode.OK, typed.StatusCode, await typed.Content.ReadAsStringAsync());
        }

        [TestMethod]
        public async Task Synology_AStoredPasswordStaysWithItsServerAndUser()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, new Servers());
            var route = "/api/v1/admin/storage/mounts/" + await LibraryTests.CreateMountAsync(host) + "/synology";

            using var saved = await host.SendAsync(HttpMethod.Put, route, new UpdateStorageSynologyDataV1("http://one.example.com:5000", "admin", "first-secret"));
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            using var moved = await host.SendAsync(HttpMethod.Put, route, new UpdateStorageSynologyDataV1("https://one.example.com:5000", "admin", null));
            await AssertRefusedAsync(moved, "Password");
            using var samePath = await host.SendAsync(HttpMethod.Put, route, new UpdateStorageSynologyDataV1("http://ONE.example.com:5000/dsm", "admin", null));
            Assert.AreEqual(HttpStatusCode.OK, samePath.StatusCode, await samePath.Content.ReadAsStringAsync());
        }

        private static async Task AssertRefusedAsync(HttpResponseMessage response, string field)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, body);
            StringAssert.Contains(body.ToLowerInvariant(), "\"" + field.ToLowerInvariant() + "\"");
            StringAssert.Contains(body, "required");
        }

        private static async Task<Host> CreateHostAsync(string root, Servers servers)
        {
            var host = await LibraryTests.CreateHostAsync(root, services: services =>
            {
                services.AddHttpClient<NewznabClient>().ConfigurePrimaryHttpMessageHandler(() => servers);
                services.AddHttpClient<SabnzbdClient>().ConfigurePrimaryHttpMessageHandler(() => servers);
                services.AddHttpClient<QbittorrentClient>().ConfigurePrimaryHttpMessageHandler(() => servers);
                services.AddHttpClient<PlexServerClient>().ConfigurePrimaryHttpMessageHandler(() => servers);
                services.AddHttpClient<MediaServerClient>().ConfigurePrimaryHttpMessageHandler(() => servers);
            });
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = TRUE WHERE \"Key\" IN ('Acquisition', 'ProgressSync', 'Library')");
            return host;
        }

        // Every made-up server at once; which hosts were asked is what matters.
        private sealed class Servers : HttpMessageHandler
        {
            private readonly System.Collections.Concurrent.ConcurrentQueue<string> _hosts = new();

            public IReadOnlyCollection<string> Hosts => [.. _hosts];

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var uri = request.RequestUri!;
                _hosts.Enqueue(uri.Host);
                var path = uri.AbsolutePath;
                var form = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
                var body = form.Contains("mode=status", StringComparison.Ordinal) ? """{"status":{"completedir":"/downloads/complete"}}"""
                    : form.Contains("mode=get_config", StringComparison.Ordinal) ? """{"config":{"categories":[{"name":"*","dir":""}]}}"""
                    : path.EndsWith("/app/preferences", StringComparison.Ordinal) ? """{"save_path":"/downloads"}"""
                    : path.EndsWith("/System/Info", StringComparison.Ordinal) ? """{"Id":"jf1","ServerName":"Home","Version":"10.10.7"}"""
                    : path.EndsWith("/Users", StringComparison.Ordinal) ? "[]"
                    : path.EndsWith("/identity", StringComparison.Ordinal) ? """{"MediaContainer":{"machineIdentifier":"plex-one","version":"1"}}"""
                    : path.EndsWith("/library/sections", StringComparison.Ordinal) ? """{"MediaContainer":{"Directory":[]}}"""
                    : "{}";
                var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                response.Headers.Add("Set-Cookie", "SID=test-session");
                return response;
            }
        }
    }
}
