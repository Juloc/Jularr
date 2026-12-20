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

    internal static async Task<WebApplication> StartAsync(TestDatabase db)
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

    internal const string Seed = """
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

    internal static async Task<(string Admin, string Member)> PeopleAsync(WebApplication app, TestDatabase db)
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

    internal static async Task<(HttpStatusCode Status, string Body)> GetAsync(WebApplication app, string path, string token)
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
        Assert.Contains("Jularr Usenet · direkt", body);
        Assert.Contains("Direkte Quellen · direkt", body);
        Assert.Contains("Jularr Torrent · kein VPN-Tunnel", body);
        Assert.Contains("href=\"/downloads?client=Torrent\"", body);
        // the chips wrap on a phone; the torrent engine without a tunnel is warned, the direct clients carry no tone
        Assert.Contains("chips wraps", body);
        Assert.DoesNotContain("chips swipe", body);
        var flat = body.ReplaceLineEndings(" ");
        Assert.Matches("class=\"chip warn\"[^>]*href=\"/downloads\\?client=Torrent\"", flat);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(flat, "class=\"chip warn"));
        Assert.DoesNotContain("chip danger", flat);
        // the path in a row is a badge ("kein VPN-Tunnel" is the amber one)
        Assert.Matches("class=\"badge[^\"]*\"[^>]*>(?:(?!</span>).)*kein VPN-Tunnel", flat);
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

    [Fact]
    public async Task EachDownloadShowsItsOwnPathAndAMixedClientIsCalledMixed()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        // a second Usenet server on the VPN (the first stays direct) and Anna's Archive on the VPN
        await db.ExecAsync("""INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "Host", "UseSsl", "UseVpn") VALUES (4, 'Second server', 6, 'news2.example.com', TRUE, TRUE);""");
        await db.ExecAsync("""UPDATE "AcquisitionConnections" SET "UseVpn" = TRUE WHERE "Id" = 3;""");
        await using var app = await StartAsync(db);
        var (admin, _) = await PeopleAsync(app, db);

        var (_, body) = await GetAsync(app, "/downloads", admin);
        Assert.Contains("Jularr Usenet · gemischt", body);
        // Anna's Archive is the only direct source: all of them on the VPN, and no tunnel exists
        Assert.Contains("Direkte Quellen · kein VPN-Tunnel", body);
        // the row of the download of Anna's Archive says VPN (no tunnel here), the one of the first Usenet server says direct
        Assert.Matches("A Third Made-Up Film.{0,600}kein VPN-Tunnel", body.ReplaceLineEndings(" "));
        Assert.Matches("A Made-Up Film.{0,600}direkt", body.ReplaceLineEndings(" "));
        await app.StopAsync();
    }

    internal static async Task<(HttpStatusCode Status, string Body, string? Location)> PostAsync(WebApplication app, string path, string token, params (string Name, string Value)[] fields)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        var cookie = Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + token;
        request.Headers.Add("Cookie", cookie);
        request.Headers.Add("Origin", "http://localhost");
        request.Headers.Host = "localhost";
        // the form's token is the session's (a script may send the header instead)
        request.Headers.Add(RequestChecks.Header, "1");
        request.Content = new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(), response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task AdminPausesAndRemovesADownloadAndAMemberCannotPost()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await StartAsync(db);
        var (admin, member) = await PeopleAsync(app, db);

        var (_, page) = await GetAsync(app, "/downloads", admin);
        Assert.Contains("value=\"pause\"", page);
        Assert.Contains("/downloads/remove/1", page);

        var (status, _, location) = await PostAsync(app, "/downloads", admin, ("do", "pause"), ("id", "1"), ("client", "Usenet"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/downloads?client=Usenet", location);
        Assert.Equal(["3"], await db.ColumnAsync("SELECT \"DownloadStateTypeId\"::text FROM \"Operations\" WHERE \"AcquisitionReleaseId\" = 1"));
        var (_, paused) = await GetAsync(app, "/downloads", admin);
        Assert.Contains("value=\"resume\"", paused);

        // the question names the choice; the post takes the download out and sends back to the same filter
        var (dialogStatus, dialog) = await GetAsync(app, "/downloads/remove/2?client=Torrent", admin);
        Assert.Equal(HttpStatusCode.OK, dialogStatus);
        Assert.Contains("name=\"block\"", dialog);
        var (removed, _, back) = await PostAsync(app, "/downloads/remove/2", admin, ("client", "Torrent"), ("block", "1"));
        Assert.Equal(HttpStatusCode.SeeOther, removed);
        Assert.Equal("/downloads?client=Torrent", back);
        Assert.Equal(["0"], await db.ColumnAsync("SELECT count(*)::text FROM \"Operations\" WHERE \"AcquisitionReleaseId\" = 2 AND \"OperationStatusTypeId\" IN (1, 2)"));

        var (memberPause, _, _) = await PostAsync(app, "/downloads", member, ("do", "pause"), ("id", "3"));
        Assert.Equal(HttpStatusCode.Forbidden, memberPause);
        var (memberRemove, _, _) = await PostAsync(app, "/downloads/remove/3", member);
        Assert.Equal(HttpStatusCode.Forbidden, memberRemove);
        Assert.Equal(["2"], await db.ColumnAsync("SELECT \"DownloadStateTypeId\"::text FROM \"Operations\" WHERE \"AcquisitionReleaseId\" = 3"));
        await app.StopAsync();
    }

    [Fact]
    public async Task AnActionAClientCannotDoIsNotOffered()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await StartAsync(db);
        var (admin, _) = await PeopleAsync(app, db);

        // a download of an indexer connection (no download client behind it) can neither be paused nor put first; it can still be removed
        await db.ExecAsync("""
            INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl") VALUES (4, 'Indexer', 1, 'https://indexer.example.com');
            INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (1, 'An Indexer Made-Up Film');
            INSERT INTO "WantedItems" ("WorkId") SELECT "Id" FROM "Works" WHERE "CanonicalTitle" = 'An Indexer Made-Up Film';
            INSERT INTO "AcquisitionReleases" ("WantedItemId", "AcquisitionConnectionId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId")
                SELECT "Id", NULL, 'r4', 'Release.Title.4', 1 FROM "WantedItems" ORDER BY "Id" DESC LIMIT 1;
            INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AcquisitionConnectionId", "ProgressPercent", "SizeBytes", "RemainingBytes", "EtaSeconds", "DownloadStateTypeId")
                SELECT 2, 2, "Id", 4, 40, 2000000000, 1200000000, 600, 2 FROM "AcquisitionReleases" WHERE "ReleaseIdentity" = 'r4';
            """);
        var (_, all) = await GetAsync(app, "/downloads", admin);
        Assert.Contains("An Indexer Made-Up Film", all);
        var row = all[all.IndexOf("An Indexer Made-Up Film", StringComparison.Ordinal)..];
        row = row[..row.IndexOf("</li>", StringComparison.Ordinal)];
        Assert.DoesNotContain("value=\"pause\"", row);
        Assert.DoesNotContain("value=\"top\"", row);
        Assert.Contains("/downloads/remove/", row);
        // a Usenet download offers pause and put first
        var (_, usenet) = await GetAsync(app, "/downloads?client=Usenet", admin);
        Assert.Contains("value=\"pause\"", usenet);
        Assert.Contains("value=\"top\"", usenet);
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
