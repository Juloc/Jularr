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

    internal static async Task<WebApplication> StartAsync(TestDatabase db, Action<WebApplicationBuilder>? more = null)
    {
        var app = JularrWebHost.Build([], b =>
        {
            b.Configuration["BASE_DB"] = db.Connection;
            b.Configuration["BASE_SECRET_KEY"] = Key;
            b.Configuration["BASE_SETUP_CODE"] = "TEST-CODE-0000";
            b.WebHost.UseTestServer();
            b.Services.AddTransient<IStartupFilter, ClientFilter>();
            more?.Invoke(b);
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

    /// <summary>The page without the links of the draft panel (DraftChoice), which repeat the whole address of the visit; goes with the draft.</summary>
    internal static string WithoutDraft(string body) => System.Text.RegularExpressions.Regex.Replace(body, "href=\"[^\"]*d_medium=[^\"]*\"", "");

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
    public async Task OverviewShowsATilePerClientWithItsPathAndTheClientFilterAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await StartAsync(db);
        var (admin, member) = await PeopleAsync(app, db);

        var (status, body) = await GetAsync(app, "/downloads", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        var flat = body.ReplaceLineEndings(" ");
        // the tiles stand in one strip: the whole and one per client, each client with its path as a tag (written before its name) and its name as the label (the torrent engine without a tunnel is the amber one)
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(flat, "class=\"trio many raised\""));
        Assert.Contains("Gesamt", body);
        Assert.Matches("<a [^>]*class=\"has-icon[^>]*>(?:(?!</a>).)*direkt(?:(?!</a>).)*Jularr Usenet", flat);
        Assert.Matches("<a [^>]*class=\"has-icon[^>]*>(?:(?!</a>).)*direkt(?:(?!</a>).)*Direkte Quellen", flat);
        Assert.Matches("<a [^>]*class=\"has-icon[^>]*>(?:(?!</a>).)*kein Tunnel(?:(?!</a>).)*Jularr Torrent", flat);
        Assert.Contains("href=\"/downloads?client=Torrent\"", body);
        Assert.Contains("1 aktiv", body);
        // the old warning notice and the chips are gone; the one main action is pause all, the rest is behind the dots
        Assert.DoesNotContain("chip warn", flat);
        Assert.DoesNotContain("class=\"notice", flat);
        Assert.Contains("Alle pausieren", body);
        Assert.DoesNotContain("<style", body);
        // the small tables: open downloads (with the way to the tab) and history
        Assert.Contains("A Made-Up Film", body);
        Assert.Contains("href=\"/downloads/queue\"", body);
        Assert.Contains("href=\"/downloads/history\"", body);
        Assert.Contains("Alle Downloads anzeigen", body);
        // a tile filters the small table of downloads to its client, and the tile is then the chosen one that leads back to all
        var (_, torrent) = await GetAsync(app, "/downloads?client=Torrent", admin);
        Assert.Contains("Another Made-Up Film", torrent);
        Assert.DoesNotContain("A Made-Up Film", torrent);
        Assert.Matches("<a class=\"has-icon selected\" href=\"/downloads\" aria-current=\"true\"", torrent.ReplaceLineEndings(" "));

        var (memberStatus, memberBody) = await GetAsync(app, "/downloads", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-Up Film", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheMenuShowsTheAdminPlacesInTheOwnersOrder()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await StartAsync(db);
        // a place the person may not open is not shown (base); the admin sees them all
        var (admin, _) = await PeopleAsync(app, db);

        var (_, body) = await GetAsync(app, "/downloads", admin);
        var flat = body.ReplaceLineEndings(" ");
        // the administration is a menu of its own: every admin place in the owner's order, none of a person's, and the way back
        var menu = System.Text.RegularExpressions.Regex.Match(flat, "<nav class=\"nav nav-settings\".*?</nav>").Value;
        Assert.Matches("href=\"/admin\".*href=\"/activity\".*href=\"/works\".*href=\"/admin/libraries\".*href=\"/downloads\".*href=\"/admin/wanted\".*href=\"/admin/requests\".*href=\"/admin/system\"", menu);
        Assert.DoesNotContain("href=\"/favorites", menu);
        Assert.Contains("nav-back", flat);

        await app.StopAsync();
    }

    [Fact]
    public async Task OverviewDrawsTheGraphsFromTheStatisticsAndSaysSoWhenThereIsNoData()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await StartAsync(db);
        var (admin, _) = await PeopleAsync(app, db);

        // without samples and finished downloads: a sentence in place of each chart, and no tunnel or storage panel for the owner who has none
        var (_, empty) = await GetAsync(app, "/downloads", admin);
        Assert.DoesNotContain("<figure", empty);
        Assert.Contains("In den letzten 24 Stunden wurde nichts geladen.", empty);
        Assert.Contains("In den letzten 7 Tagen ist kein Download fertig geworden.", empty);
        Assert.DoesNotContain("Freier Platz", empty);
        Assert.DoesNotContain("VPN-Tunnel</h2>", empty);

        await db.ExecAsync(DownloadTabsTests.HistoryWork);
        await db.ExecAsync("""
            INSERT INTO "DownloadSpeedSamples" ("ClientKey", "BucketStart", "ByteSum", "SampleCount")
            VALUES ('Usenet', to_timestamp(floor(extract(epoch FROM now()) / 300) * 300) - interval '2 hours', 8000000, 1),
                   ('Usenet', to_timestamp(floor(extract(epoch FROM now()) / 300) * 300) - interval '1 hour', 2000000, 1),
                   ('Torrent', to_timestamp(floor(extract(epoch FROM now()) / 300) * 300) - interval '1 hour', 1000000, 1);
            """);
        var (status, body) = await GetAsync(app, "/downloads", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(body, "<figure").Count);
        Assert.Contains("Tempo, letzte 24 Stunden", body);
        Assert.Matches("Spitze [^<]{1,20}/s um \\d\\d:\\d\\d", body);
        Assert.Contains("Geladen, 7 Tage", body);
        // the legend names the clients as everywhere else, and the client without a byte is left out; the captions stand in the chart heads
        var flat = body.ReplaceLineEndings(" ");
        var speed = flat[flat.IndexOf("<figure", StringComparison.Ordinal)..];
        speed = speed[..speed.IndexOf("</figure>", StringComparison.Ordinal)];
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(speed, "class=\"ch-key\"").Count);
        Assert.Contains("Jularr Usenet", speed);
        Assert.Contains("Jularr Torrent", speed);
        Assert.DoesNotContain("Direkte Quellen", speed);
        Assert.Matches("<figcaption[^>]*>.*Spitze.*</figcaption>", speed.Insert(0, "<figcaption>").Replace("<div class=\"ch-legend", "</figcaption><div class=\"ch-legend"));
        // the small tables start with the name of the download, as the tabs do
        Assert.Matches("<th class=\"c-title[^\"]*\"[^>]*>(?:<span[^>]*>)?Werk(?:</span>)?</th><th[^>]*>(?:<span[^>]*>)?Weg(?:</span>)?</th>", flat);
        // one done and one failed today: half succeeded
        Assert.Matches("[^<]{1,20} geladen · 50\\s*% erfolgreich · 1 fehlgeschlagen", body);
        Assert.DoesNotContain("In den letzten 24 Stunden wurde nichts geladen.", body);
        // the small history table lists them with the same state tags as the history tab
        Assert.Contains("A Failed Made-Up Film", body);
        Assert.Contains("A Done Made-Up Film", body);
        Assert.Contains("Fehlgeschlagen", body);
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
        var tiles = body.ReplaceLineEndings(" ");
        Assert.Matches("<a [^>]*class=\"has-icon[^>]*>(?:(?!</a>).)*gemischt(?:(?!</a>).)*Jularr Usenet", tiles);
        // Anna's Archive is the only direct source: all of them on the VPN, and no tunnel exists
        Assert.Matches("<a [^>]*class=\"has-icon[^>]*>(?:(?!</a>).)*kein Tunnel(?:(?!</a>).)*Direkte Quellen", tiles);
        // the row of the download of Anna's Archive says VPN (no tunnel here), the one of the first Usenet server says direct
        Assert.Matches("A Third Made-Up Film.{0,2000}kein Tunnel", body.ReplaceLineEndings(" "));
        Assert.Matches("A Made-Up Film.{0,2000}direkt", body.ReplaceLineEndings(" "));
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

        var (_, page) = await GetAsync(app, "/downloads/queue", admin);
        Assert.Contains("value=\"pause\"", page);
        Assert.Contains("value=\"remove\"", page);

        var (status, _, location) = await PostAsync(app, "/downloads/queue", admin, ("do", "pause"), ("id", "1"), ("next", "/downloads/queue?client=Usenet"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/downloads/queue?client=Usenet", location);
        Assert.Equal(["3"], await db.ColumnAsync("SELECT \"DownloadStateTypeId\"::text FROM \"Operations\" WHERE \"AcquisitionReleaseId\" = 1"));
        var (_, paused) = await GetAsync(app, "/downloads/queue", admin);
        Assert.Contains("value=\"resume\"", paused);

        // the question names the choice; the post takes the download out and sends back to the same filter
        var (dialogStatus, dialog) = await GetAsync(app, "/downloads/remove/2?back=%2Fdownloads%2Fqueue%3Fclient%3DTorrent", admin);
        Assert.Equal(HttpStatusCode.OK, dialogStatus);
        Assert.Contains("name=\"block\"", dialog);
        var (removed, _, back) = await PostAsync(app, "/downloads/remove/2", admin, ("back", "/downloads/queue?client=Torrent"), ("block", "1"));
        Assert.Equal(HttpStatusCode.SeeOther, removed);
        Assert.Equal("/downloads/queue?client=Torrent", back);
        Assert.Equal(["0"], await db.ColumnAsync("SELECT count(*)::text FROM \"Operations\" WHERE \"AcquisitionReleaseId\" = 2 AND \"OperationStatusTypeId\" IN (1, 2)"));

        var (memberPause, _, _) = await PostAsync(app, "/downloads/queue", member, ("do", "pause"), ("id", "3"));
        Assert.Equal(HttpStatusCode.Forbidden, memberPause);
        // pause all on the overview goes back to the overview with its filter; a member cannot
        var (all, _, allBack) = await PostAsync(app, "/downloads", admin, ("do", "queue_pause"), ("client", "Torrent"));
        Assert.Equal(HttpStatusCode.SeeOther, all);
        Assert.Equal("/downloads?client=Torrent", allBack);
        var (memberAll, _, _) = await PostAsync(app, "/downloads", member, ("do", "queue_pause"));
        Assert.Equal(HttpStatusCode.Forbidden, memberAll);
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
        var (_, all) = await GetAsync(app, "/downloads/queue", admin);
        Assert.Contains("An Indexer Made-Up Film", all);
        var row = all[all.IndexOf("An Indexer Made-Up Film", StringComparison.Ordinal)..];
        row = row[..row.IndexOf("</tr>", StringComparison.Ordinal)];
        Assert.DoesNotContain("value=\"pause\"", row);
        Assert.DoesNotContain("value=\"top\"", row);
        // a Usenet download offers pause in its row; put first and remove are actions for the chosen rows (base: at most one action in a row)
        var (_, usenet) = await GetAsync(app, "/downloads/queue?client=Usenet", admin);
        Assert.Contains("value=\"pause\"", usenet);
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
