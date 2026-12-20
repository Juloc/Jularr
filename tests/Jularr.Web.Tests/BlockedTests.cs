using System.Net;

namespace Jularr.Web.Tests;

public sealed class BlockedTests
{
    // two blocked releases (one by hand, one by a fault), one allowed; the Requests module is on
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Requests';
        INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (1, 'A Blocked Made-Up Film'), (1, 'Another Blocked Made-Up Film'), (1, 'An Allowed Made-Up Film');
        INSERT INTO "WantedItems" ("WorkId") SELECT "Id" FROM "Works";
        INSERT INTO "AcquisitionReleases" ("WantedItemId", "AcquisitionConnectionId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId")
            SELECT item."Id", NULL, 'b' || item."Id", 'Blocked.Release.' || item."Id", CASE work."CanonicalTitle" WHEN 'An Allowed Made-Up Film' THEN 1 ELSE 4 END
            FROM "WantedItems" AS item JOIN "Works" AS work ON work."Id" = item."WorkId";
        """;

    private static Task<string> StatusesAsync(TestDatabase db) => db.ColumnAsync("""SELECT "AcquisitionReleaseStatusTypeId"::text FROM "AcquisitionReleases" ORDER BY "Id" """).ContinueWith(t => string.Join(",", t.Result));

    [Fact]
    public async Task AdminSeesTheBlockedReleasesAsOneTableAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/downloads/blocked", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Blocked.Release.1", body);
        Assert.Contains("A Blocked Made-Up Film", body);
        Assert.Contains("Another Blocked Made-Up Film", body);
        Assert.DoesNotContain("Blocked.Release.3", body);
        foreach (var header in new[] { "Release", "Werk", "Grund", "Blockiert am" }) Assert.Contains(header, body);
        Assert.Contains("von Hand blockiert", body);
        // the row icon and the bulk action
        Assert.Contains("aria-label=\"Freigeben\"", body);
        Assert.Contains("value=\"unblock\"", body);
        // a tab of the area, marked as the current one; no "next" while the page is not full
        Assert.Matches("aria-current=\"page\"[^>]*href=\"/downloads/blocked\"|href=\"/downloads/blocked\"[^>]*aria-current=\"page\"", body);
        Assert.DoesNotContain("page=2", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/downloads/blocked", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Blocked Made-Up Film", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task UnblockingLiftsOneOrSeveralBlocksAndAMemberCannot()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        Assert.Equal("4,4,1", await StatusesAsync(db));

        var (denied, _, _) = await DownloadsPageTests.PostAsync(app, "/downloads/blocked?id=1-1", member, ("do", "unblock"), ("next", "/downloads/blocked"));
        Assert.NotEqual(HttpStatusCode.SeeOther, denied);
        Assert.Equal("4,4,1", await StatusesAsync(db));

        // nonsense changes nothing
        var (odd, _, _) = await DownloadsPageTests.PostAsync(app, "/downloads/blocked", admin, ("do", "unblock"), ("id", "x-1"));
        Assert.NotEqual(HttpStatusCode.SeeOther, odd);
        var (other, _, _) = await DownloadsPageTests.PostAsync(app, "/downloads/blocked?id=1-1", admin, ("do", "remove"));
        Assert.NotEqual(HttpStatusCode.SeeOther, other);
        Assert.Equal("4,4,1", await StatusesAsync(db));

        // the row icon: one release (target 1, release 1)
        var (status, _, location) = await DownloadsPageTests.PostAsync(app, "/downloads/blocked?id=1-1", admin, ("do", "unblock"), ("next", "/downloads/blocked"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/downloads/blocked", location);
        Assert.Equal("5,4,1", await StatusesAsync(db));
        var (_, page) = await DownloadsPageTests.GetAsync(app, "/downloads/blocked", admin);
        Assert.DoesNotContain("Blocked.Release.1<", page);
        Assert.Contains("Blocked.Release.2", page);

        // the selection: the rest at once
        var (bulk, _, _) = await DownloadsPageTests.PostAsync(app, "/downloads/blocked", admin, ("do", "unblock"), ("id", "2-2"));
        Assert.Equal(HttpStatusCode.SeeOther, bulk);
        Assert.Equal("5,5,1", await StatusesAsync(db));
        var (_, empty) = await DownloadsPageTests.GetAsync(app, "/downloads/blocked", admin);
        Assert.Contains("Nichts blockiert", empty);
        await app.StopAsync();
    }
}
