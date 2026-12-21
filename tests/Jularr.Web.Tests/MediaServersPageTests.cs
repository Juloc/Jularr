using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;

namespace Jularr.Web.Tests;

public sealed class MediaServersPageTests
{
    private const string Path = "/admin/integrations/servers";

    // the modules the servers need, a made-up connected Jellyfin server with a stored (protected) key and one server person
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'ProgressSync');
        UPDATE "Providers" SET "IsEnabled" = TRUE, "BaseUrl" = 'http://jelly.example.com:8096/', "ExternalId" = 'made-up-server', "ProtectedSecret" = decode('c0ffee', 'hex') WHERE "Key" = 'jellyfin';
        INSERT INTO "ProviderProfileLinks" ("ProviderId", "ExternalUserId", "ExternalName") SELECT "Id", 'u1', 'Made-up viewer' FROM "Providers" WHERE "Key" = 'jellyfin';
        """;

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    // a made-up Jellyfin server that answers the two calls a save makes
    private sealed class FakeServer : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly Task _loop;
        public string Address { get; }

        public FakeServer()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            Address = $"http://127.0.0.1:{port}";
            _listener.Prefixes.Add(Address + "/");
            _listener.Start();
            _loop = Task.Run(async () =>
            {
                while (_listener.IsListening)
                {
                    HttpListenerContext context;
                    try { context = await _listener.GetContextAsync(); } catch { return; }
                    var json = context.Request.Url!.AbsolutePath.EndsWith("/Users", StringComparison.Ordinal)
                        ? """[{"Id":"0123456789abcdef0123456789abcdef","Name":"Made-up viewer"}]"""
                        : """{"Id":"fedcba9876543210fedcba9876543210","ServerName":"Made-up server","Version":"10.9.1"}""";
                    var bytes = System.Text.Encoding.UTF8.GetBytes(json);
                    context.Response.ContentType = "application/json";
                    await context.Response.OutputStream.WriteAsync(bytes);
                    context.Response.Close();
                }
            });
        }

        public async ValueTask DisposeAsync()
        {
            _listener.Stop();
            await _loop;
            _listener.Close();
        }
    }

    [Fact]
    public async Task AdminSeesTheServersWithoutAnyKeyAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, Path, admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Medienserver", body);
        Assert.Contains("jelly.example.com:8096", body);
        Assert.Contains("Made-up viewer", body);
        Assert.Contains("Verbunden", body);
        Assert.Contains("href=\"/admin/integrations/servers/plex\"", body);
        Assert.Contains("href=\"" + Path + "/jellyfin/disconnect\"", body);
        Assert.DoesNotContain("c0ffee", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<style", body);
        // the tab row leads here
        Assert.Contains("href=\"" + Path + "\"", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, Path, member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("jelly.example.com", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task ASaveNeedsTheTokenStoresTheAddressAndTheIntervalAndAnEmptyKeyKeepsTheStoredOne()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        await using var fake = new FakeServer();
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var version = await OneAsync(db, """SELECT "Version"::text FROM "InstanceSettings" WHERE "Id" = 1""");
        var fields = new[] { ("url-jellyfin", fake.Address), ("key-jellyfin", "made-up-key"), ("url-emby", ""), ("key-emby", ""), ("interval", "42"), ("version", version) };

        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, Path, admin, false, fields);
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("http://jelly.example.com:8096/", await OneAsync(db, """SELECT "BaseUrl" FROM "Providers" WHERE "Key" = 'jellyfin'"""));

        var (status, _, location) = await RequestRulesPageTests.PostAsync(app, Path, admin, true, fields);
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal(Path, location);
        Assert.Equal(fake.Address + "/", await OneAsync(db, """SELECT "BaseUrl" FROM "Providers" WHERE "Key" = 'jellyfin'"""));
        Assert.Equal("42", await OneAsync(db, """SELECT "ProviderSyncIntervalMinutes"::text FROM "InstanceSettings" WHERE "Id" = 1"""));
        var stored = await OneAsync(db, """SELECT encode("ProtectedSecret", 'hex') FROM "Providers" WHERE "Key" = 'jellyfin'""");
        Assert.NotEqual("c0ffee", stored);

        // another path on the same server, no key typed: the stored key stays as it is
        var (again, _, _) = await RequestRulesPageTests.PostAsync(app, Path, admin, true, ("url-jellyfin", fake.Address + "/proxy"), ("key-jellyfin", ""), ("interval", "42"), ("version", await OneAsync(db, """SELECT "Version"::text FROM "InstanceSettings" WHERE "Id" = 1""")));
        Assert.Equal(HttpStatusCode.SeeOther, again);
        Assert.Equal(fake.Address + "/proxy/", await OneAsync(db, """SELECT "BaseUrl" FROM "Providers" WHERE "Key" = 'jellyfin'"""));
        Assert.Equal(stored, await OneAsync(db, """SELECT encode("ProtectedSecret", 'hex') FROM "Providers" WHERE "Key" = 'jellyfin'"""));

        // a wrong interval shows the typed address again and saves nothing
        var (wrong, body, _) = await RequestRulesPageTests.PostAsync(app, Path, admin, true, ("url-jellyfin", "http://typed.example.com"), ("key-jellyfin", ""), ("interval", "1"), ("version", version));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong);
        Assert.Contains("typed.example.com", body);
        Assert.Equal("42", await OneAsync(db, """SELECT "ProviderSyncIntervalMinutes"::text FROM "InstanceSettings" WHERE "Id" = 1"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task DisconnectAsksFirstAndTheConfirmedPostClearsTheServer()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (askStatus, ask) = await DownloadsPageTests.GetAsync(app, Path + "/jellyfin/disconnect", admin);
        Assert.Equal(HttpStatusCode.OK, askStatus);
        Assert.Contains("jellyfin trennen?", ask);
        Assert.Equal("http://jelly.example.com:8096/", await OneAsync(db, """SELECT "BaseUrl" FROM "Providers" WHERE "Key" = 'jellyfin'"""));

        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, Path + "/jellyfin/disconnect", admin, false);
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("1", await OneAsync(db, """SELECT count(*)::text FROM "Providers" WHERE "Key" = 'jellyfin' AND "BaseUrl" IS NOT NULL"""));

        var (status, _, location) = await RequestRulesPageTests.PostAsync(app, Path + "/jellyfin/disconnect", admin, true);
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal(Path, location);
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "Providers" WHERE "Key" = 'jellyfin' AND "BaseUrl" IS NOT NULL"""));
        var (unknown, _) = await DownloadsPageTests.GetAsync(app, Path + "/nothing/disconnect", admin);
        Assert.NotEqual(HttpStatusCode.OK, unknown);
        await app.StopAsync();
    }

    [Fact]
    public async Task AChangedServerNeedsTheKeyTypedAgainOnSaveAndOnTest()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var version = await OneAsync(db, """SELECT "Version"::text FROM "InstanceSettings" WHERE "Id" = 1""");

        foreach (var action in new[] { "", "test:jellyfin" })
        {
            var (status, _, location) = await RequestRulesPageTests.PostAsync(app, Path, admin, true, ("do", action), ("url-jellyfin", "http://other.example.com:8096"), ("key-jellyfin", ""), ("interval", "42"), ("version", version));
            Assert.NotEqual(HttpStatusCode.SeeOther, status);
            Assert.Null(location);
        }

        Assert.Equal("http://jelly.example.com:8096/", await OneAsync(db, """SELECT "BaseUrl" FROM "Providers" WHERE "Key" = 'jellyfin'"""));
        Assert.Equal("c0ffee", await OneAsync(db, """SELECT encode("ProtectedSecret", 'hex') FROM "Providers" WHERE "Key" = 'jellyfin'"""));
        await app.StopAsync();
    }
}
