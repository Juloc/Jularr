using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class WorkPageTests
{
    // a made-up series with one season of two episodes (the second has not aired yet)
    private const string Seed = """
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (501, 2, 'A Made-Up Series', 2020);
        INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") VALUES (9001, 501, 1, 1);
        INSERT INTO "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "Title", "ReleasedOn") VALUES
            (501, 9001, 2, 1, 'Made-Up Pilot', DATE '2020-01-01'),
            (501, 9001, 2, 2, 'Made-Up Finale', DATE '2999-01-01');
        """;

    [Fact]
    public async Task AdminSeesTheHeadTheTabsAndASeasonWithItsUnitsAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/works/501", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("A Made-Up Series", body);
        Assert.Contains("(2020)", body);
        Assert.Contains("href=\"/title/501\"", body);
        Assert.Contains("href=\"/Admin/Works/501?Tab=Files\"", body);
        Assert.Contains("Staffel 1", body);
        Assert.Contains("Made-Up Pilot", body);
        Assert.Contains("Made-Up Finale", body);
        Assert.Contains("Nicht ausgestrahlt", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/works/501", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("A Made-Up Series", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task AnUnknownTitleGivesNotFound()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, _) = await DownloadsPageTests.GetAsync(app, "/works/999999", admin);
        Assert.Equal(HttpStatusCode.NotFound, status);
        await app.StopAsync();
    }

    // a file for the first episode
    private const string OneFile = """
        INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('Made-Up Mount', 3, '/srv/made-up', FALSE);
        INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") SELECT 1, 'Made-Up Shows', 2, "Id", 'shows' FROM "StorageMounts";
        INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (1, 501);
        INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 501, 1);
        INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") SELECT 1, 501, 1, "Id", 1 FROM "WorkUnits" WHERE "ParentWorkUnitId" = 9001 AND "Number" = 1;
        INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") VALUES (1, 'A Made-Up Series/pilot.mkv', 1048576, now(), now(), 1);
        """;

    private static int Occurrences(string text, string part) => text.Split(part).Length - 1;

    private const string Wanted = """INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (601, 501);""";

    [Fact]
    public async Task EveryActionNeedsTheTokenAndTheAdminAndTheMonitoredSwitchChangesTheUnit()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await db.ExecAsync(Wanted);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        var episode = (await db.ColumnAsync("""SELECT "Id"::text FROM "WorkUnits" WHERE "WorkId" = 501 AND "Number" = 1 AND "WorkUnitTypeId" = 2"""))[0];

        // the page offers the actions at the head, in the season and on the row
        var (_, body) = await DownloadsPageTests.GetAsync(app, "/works/501", admin);
        Assert.Contains("/works/501/monitor/0", body);
        Assert.Contains("/works/501/monitor/9001", body);
        Assert.Contains("/works/501/search/9001", body);
        Assert.Contains("/works/501/monitor/" + episode, body);
        Assert.Contains("/works/501/search/" + episode, body);
        Assert.Contains("/admin/wanted/601/search?parentUnitNumber=1&amp;unitNumber=1", body);
        // both searches are icon buttons of the season head and both rows, the manual one of a phone's top bar as well (not the table's quiet ones, which a phone hides) and lines with their words in the list of the page's actions; monitor of a season stays in its menu
        Assert.Equal(3, Occurrences(body, "aria-label=\"Automatisch suchen\"")); Assert.Contains(">Automatisch suchen</span>", body);
        Assert.Equal(4, Occurrences(body, "aria-label=\"Manuell suchen\"")); Assert.Contains(">Manuell suchen</span>", body);
        Assert.DoesNotContain("btn sm quiet icon-only", body);
        Assert.Contains("Weitere Aktionen für diese Zeile", body);

        // without the form's token nothing changes
        using (var client = app.GetTestClient())
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/works/501/monitor/" + episode);
            request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + admin);
            request.Headers.Add("Origin", "http://localhost");
            request.Headers.Host = "localhost";
            request.Content = new FormUrlEncodedContent([new("active", "0")]);
            using var response = await client.SendAsync(request);
            Assert.NotEqual(HttpStatusCode.SeeOther, response.StatusCode);
        }
        Assert.Equal(["true"], await db.ColumnAsync("""SELECT "IsMonitored"::text FROM "WorkUnits" WHERE "Id" = """ + episode));

        // a member cannot post any of them
        foreach (var path in new[] { "/works/501/monitor/" + episode, "/works/501/search/" + episode, "/works/501/delete/" + episode })
        {
            var (denied, _, _) = await DownloadsPageTests.PostAsync(app, path, member, ("active", "0"));
            Assert.Equal(HttpStatusCode.Forbidden, denied);
        }
        Assert.Equal(["true"], await db.ColumnAsync("""SELECT "IsMonitored"::text FROM "WorkUnits" WHERE "Id" = """ + episode));

        // the switch of an episode changes it and leads back to its season's fold
        var (status, _, back) = await DownloadsPageTests.PostAsync(app, "/works/501/monitor/" + episode, admin, ("active", "0"), ("next", "/works/501"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/works/501?open=9001", back);
        Assert.Equal(["false"], await db.ColumnAsync("""SELECT "IsMonitored"::text FROM "WorkUnits" WHERE "Id" = """ + episode));
        await DownloadsPageTests.PostAsync(app, "/works/501/monitor/" + episode, admin, ("active", "1"));
        Assert.Equal(["true"], await db.ColumnAsync("""SELECT "IsMonitored"::text FROM "WorkUnits" WHERE "Id" = """ + episode));

        // the title's switch pauses the target
        var (titleStatus, _, titleBack) = await DownloadsPageTests.PostAsync(app, "/works/501/monitor/0", admin, ("active", "0"));
        Assert.Equal(HttpStatusCode.SeeOther, titleStatus);
        Assert.Equal("/works/501", titleBack);
        Assert.Equal(["true"], await db.ColumnAsync("""SELECT "IsPaused"::text FROM "WantedItems" WHERE "Id" = 601"""));

        // a search of the title is queued, an unknown unit is refused
        var (searched, _, searchBack) = await DownloadsPageTests.PostAsync(app, "/works/501/search/0", admin);
        Assert.Equal(HttpStatusCode.SeeOther, searched);
        Assert.Equal("/works/501", searchBack);
        var (unknown, _, _) = await DownloadsPageTests.PostAsync(app, "/works/501/search/424242", admin);
        Assert.Equal(HttpStatusCode.NotFound, unknown);
        await app.StopAsync();
    }

    [Fact]
    public async Task DeletingFilesAsksFirstAndOnlyThePostDeletes()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await db.ExecAsync(Wanted);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        // the question says what goes and posts to the same address; the page has changed nothing
        var (status, body) = await DownloadsPageTests.GetAsync(app, "/works/501/delete/9001?open=9001", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("action=\"/works/501/delete/9001\"", body);
        Assert.Contains("0 Datei(en)", body);
        Assert.Contains("name=\"open\" value=\"9001\"", body);
        var (memberStatus, _) = await DownloadsPageTests.GetAsync(app, "/works/501/delete/9001", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);

        // the post runs the delete (this title has no file: nothing is found, the unit stays) and leads back
        var (deleted, _, back) = await DownloadsPageTests.PostAsync(app, "/works/501/delete/9001", admin, ("open", "9001"));
        Assert.Equal(HttpStatusCode.SeeOther, deleted);
        Assert.Equal("/works/501?open=9001", back);
        Assert.Equal(["2"], await db.ColumnAsync("""SELECT count(*)::text FROM "WorkUnits" WHERE "ParentWorkUnitId" = 9001"""));

        // with a file, delete stands in the menu of the season and of the episode's row, never as a button of the row
        await db.ExecAsync(OneFile);
        var episode = (await db.ColumnAsync("""SELECT "Id"::text FROM "WorkUnits" WHERE "WorkId" = 501 AND "Number" = 1 AND "WorkUnitTypeId" = 2"""))[0];
        var (_, page) = await DownloadsPageTests.GetAsync(app, "/works/501", admin);
        Assert.Contains("href=\"/works/501/delete/9001?open=9001\"", page);
        Assert.Contains("href=\"/works/501/delete/" + episode + "?open=9001\"", page);
        Assert.Equal(2, Occurrences(page, "menu-item danger\" href"));      // the sign-out of the profile is a button
        await app.StopAsync();
    }
}
