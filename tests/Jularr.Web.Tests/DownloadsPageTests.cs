using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

public sealed class DownloadsPageTests
{
    // made-up values for tests only (never a real key or code)
    private static readonly string Key = Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray());

    private sealed class ClientFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, n) => { ctx.Connection.RemoteIpAddress ??= IPAddress.Parse("192.0.2.7"); return n(ctx); });
            next(app);
        };
    }

    private static async Task<WebApplication> StartAsync(TestDatabase db)
    {
        var app = JularrWebHost.Build([], b =>
        {
            b.Configuration["BASE_DB"] = db.Connection;
            b.Configuration["BASE_SECRET_KEY"] = Key;
            b.Configuration["BASE_SETUP_CODE"] = "TEST-CODE-0000";
            b.WebHost.UseTestServer();
            b.Services.AddTransient<IStartupFilter, ClientFilter>();
        });
        await JularrWebHost.StartAsync(app);
        return app;
    }

    private const string Seed = """
        INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "Host", "UseSsl") VALUES (1, 'Usenet servers', 6, 'news.example.com', TRUE);
        INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId") VALUES (2, 'Torrent engine', 12);
        INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl") VALUES (3, 'Anna''s Archive', 5, 'https://annas-archive.example.com');
        INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (1, 'A Made-Up Film'), (1, 'Another Made-Up Film'), (1, 'A Third Made-Up Film');
        INSERT INTO "WantedItems" ("WorkId") SELECT "Id" FROM "Works";
        INSERT INTO "AcquisitionReleases" ("WantedItemId", "AcquisitionConnectionId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId")
            SELECT "Id", NULL, 'r' || "Id", 'Release.Title.' || "Id", 1 FROM "WantedItems";
        INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AcquisitionConnectionId", "ProgressPercent", "SizeBytes", "RemainingBytes", "EtaSeconds", "DownloadStateTypeId")
            SELECT 2, 2, release."Id", CASE release."Id" WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE 3 END, 40, 2000000000, 1200000000, 600, 2 FROM "AcquisitionReleases" AS release;
        """;

    private static async Task<(string Admin, string Member)> PeopleAsync(WebApplication app, TestDatabase db)
    {
        var users = app.Services.GetRequiredService<UserStore>();
        var admin = await users.CreateAsync("owner", "", "made-up-secret", true, [], [Roles.Admin], false, noTotp: true);
        var member = await users.CreateAsync("someone", "", "made-up-secret", true, [], ["member"], false, noTotp: true);
        // the old account the admin maps to is the owner (stage 1.2's mapping table); the member's account is a plain user
        var owner = await OldAccounts.AddAsync(db, "olivia", "owner", true, null);
        var user = await OldAccounts.AddAsync(db, "ulrich", "user", true, null);
        await db.ExecAsync($"INSERT INTO \"AccountBaseUsers\" (\"AccountId\", \"BaseUserId\") VALUES ({owner}, '{admin.Id}'), ({user}, '{member.Id}')");
        var sessions = app.Services.GetRequiredService<SessionStore>();
        return (await sessions.CreateAsync(admin.Id, "192.0.2.7", "test"), await sessions.CreateAsync(member.Id, "192.0.2.7", "test"));
    }

    private static async Task<(HttpStatusCode Status, string Body)> GetAsync(WebApplication app, string path, string token)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + token);
        request.Headers.Add("Accept-Language", "de");
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AdminSeesEachClientWithItsPathAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await StartAsync(db);
        var (admin, member) = await PeopleAsync(app, db);

        var (status, body) = await GetAsync(app, "/downloads", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Downloads", body);
        Assert.Contains("A Made-Up Film", body);
        // Usenet and Anna's Archive go direct, the torrent engine through the VPN (without a profile its tunnel is not there)
        Assert.Contains("Usenet servers · direkt", body);
        Assert.Contains("Anna&#39;s Archive · direkt", body.Replace("&#x27;", "&#39;"));
        Assert.Contains("Torrent engine · kein VPN-Tunnel", body);
        Assert.Contains("href=\"/downloads?client=Torrent\"", body);
        Assert.DoesNotContain("<style", body);
        // the chip of a client filters the list
        var (_, torrent) = await GetAsync(app, "/downloads?client=Torrent", admin);
        Assert.Contains("Another Made-Up Film", torrent);
        Assert.DoesNotContain("A Made-Up Film", torrent);

        var (memberStatus, memberBody) = await GetAsync(app, "/downloads", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-Up Film", memberBody);
        await app.StopAsync();
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("unmapped")]
    [InlineData("ended")]
    public async Task ABasePersonWithoutAUsableAccountGets403AndNoServiceRuns(string case_)
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await StartAsync(db);
        var admin = await app.Services.GetRequiredService<UserStore>().CreateAsync("owner", "", "made-up-secret", true, [], [Roles.Admin], false, noTotp: true);
        var account = await OldAccounts.AddAsync(db, "olivia", "owner", true, null);
        if (case_ != "unmapped") await db.ExecAsync($"INSERT INTO \"AccountBaseUsers\" (\"AccountId\", \"BaseUserId\") VALUES ({account}, '{admin.Id}')");
        if (case_ == "disabled") await db.ExecAsync($"UPDATE \"Accounts\" SET \"IsEnabled\" = FALSE WHERE \"Id\" = {account}");
        var token = await app.Services.GetRequiredService<SessionStore>().CreateAsync(admin.Id, "192.0.2.7", "test");
        if (case_ == "ended") await db.ExecAsync("DELETE FROM base.sessions");

        var (status, body) = await GetAsync(app, "/downloads", token);
        Assert.NotEqual(HttpStatusCode.OK, status);
        if (case_ != "ended") Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.DoesNotContain("Made-Up Film", body);
        // no session row of the old host was made, so no backend service could have run as anybody
        Assert.Equal(["0"], await db.ColumnAsync("SELECT count(*)::text FROM \"AccountSessions\" WHERE \"BaseSessionId\" IS NOT NULL"));
        await app.StopAsync();
    }
}
