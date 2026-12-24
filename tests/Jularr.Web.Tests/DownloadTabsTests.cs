using System.Net;
using System.Text.RegularExpressions;

namespace Jularr.Web.Tests;

public sealed class DownloadTabsTests
{
    private const string MoreWork = """
        INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") SELECT 1, 'Extra Made-Up Film ' || lpad(n::text, 2, '0') FROM generate_series(1, 30) AS n;
        INSERT INTO "WantedItems" ("WorkId") SELECT "Id" FROM "Works" WHERE "CanonicalTitle" LIKE 'Extra Made-Up Film%';
        INSERT INTO "AcquisitionReleases" ("WantedItemId", "AcquisitionConnectionId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId")
            SELECT item."Id", NULL, 'x' || item."Id", 'Extra.Release.' || item."Id", 1 FROM "WantedItems" AS item JOIN "Works" AS work ON work."Id" = item."WorkId" WHERE work."CanonicalTitle" LIKE 'Extra Made-Up Film%';
        INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AcquisitionConnectionId", "ProgressPercent", "SizeBytes", "RemainingBytes", "EtaSeconds", "DownloadStateTypeId")
            SELECT 2, 2, release."Id", 1, 40, 2000000000, 1200000000, 600, 2 FROM "AcquisitionReleases" AS release WHERE release."ReleaseIdentity" LIKE 'x%';
        """;

    internal const string HistoryWork = """
        INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (1, 'A Failed Made-Up Film'), (1, 'A Done Made-Up Film'), (1, 'An Importing Made-Up Film');
        INSERT INTO "WantedItems" ("WorkId") SELECT "Id" FROM "Works" WHERE "CanonicalTitle" IN ('A Failed Made-Up Film', 'A Done Made-Up Film', 'An Importing Made-Up Film');
        INSERT INTO "AcquisitionReleases" ("WantedItemId", "AcquisitionConnectionId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId")
            SELECT item."Id", NULL, 'h' || item."Id", 'History.Release.' || item."Id", 1 FROM "WantedItems" AS item JOIN "Works" AS work ON work."Id" = item."WorkId" WHERE work."CanonicalTitle" IN ('A Failed Made-Up Film', 'A Done Made-Up Film', 'An Importing Made-Up Film');
        INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AcquisitionConnectionId", "ProgressPercent", "SizeBytes", "DownloadStateTypeId", "FinishedAt")
            SELECT 2, CASE work."CanonicalTitle" WHEN 'A Failed Made-Up Film' THEN 4 WHEN 'A Done Made-Up Film' THEN 3 ELSE 2 END, release."Id", 1, 100, 3000000000,
                   CASE work."CanonicalTitle" WHEN 'An Importing Made-Up Film' THEN 4 ELSE 5 END, CASE work."CanonicalTitle" WHEN 'An Importing Made-Up Film' THEN NULL ELSE now() END
            FROM "AcquisitionReleases" AS release JOIN "WantedItems" AS item ON item."Id" = release."WantedItemId" JOIN "Works" AS work ON work."Id" = item."WorkId" WHERE release."ReleaseIdentity" LIKE 'h%';
        """;

    [Fact]
    public async Task TheSettingsTabLeadsToTheFourDownloadSettings()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(DownloadsPageTests.Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/downloads/settings", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        foreach (var href in new[] { "/Admin/Downloads/Servers", "/Admin/Downloads/Speed", "/Admin/Downloads/Clients", "/Admin/DownloadStorage" }) Assert.Contains($"href=\"{href}\"", body);
        foreach (var word in new[] { "Server", "Tempo und Zeitplan", "Externe Clients", "Download-Speicher" }) Assert.Contains(word, body);
        await app.StopAsync();
    }

    [Fact]
    public async Task EveryTabRendersForAnAdminWithTheSameTabRowAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(DownloadsPageTests.Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        foreach (var path in new[] { "/downloads", "/downloads/queue", "/downloads/history", "/downloads/settings" })
        {
            var (status, body) = await DownloadsPageTests.GetAsync(app, path, admin);
            Assert.Equal(HttpStatusCode.OK, status);
            // one tab row on every page: five areas and the settings (the owner, 21 Dec)
            Assert.Single(Regex.Matches(body, "<nav class=\"tabbar"));
            // the tabs wrap onto a second line on a phone instead of a sideways swipe
            Assert.Contains("<nav class=\"tabbar wraps\"", body);
            foreach (var href in new[] { "/downloads", "/downloads/queue", "/downloads/history", "/downloads/blocked", "/downloads/vpn", "/downloads/settings" })
                Assert.Contains($"href=\"{href}\"", body);
            foreach (var word in new[] { "Übersicht", "Verlauf", "Blockiert", "VPN", "Einstellungen" }) Assert.Contains(word, body);
            if (path != "/downloads/settings") Assert.DoesNotContain("href=\"/Admin/Downloads/Servers\"", body);
            Assert.Matches($"aria-current=\"page\"[^>]*href=\"{Regex.Escape(path)}\"|href=\"{Regex.Escape(path)}\"[^>]*aria-current=\"page\"", body);
            Assert.DoesNotContain("<style", body);
            var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, path, member);
            Assert.NotEqual(HttpStatusCode.OK, memberStatus);
            Assert.DoesNotContain("Made-Up Film", memberBody);
        }

        var (_, queue) = await DownloadsPageTests.GetAsync(app, "/downloads/queue", admin);
        foreach (var title in new[] { "A Made-Up Film", "Another Made-Up Film", "A Third Made-Up Film" }) Assert.Contains(title, queue);
        foreach (var label in new[] { "Release", "Client", "Weg" }) Assert.Contains($"<dt>{label}</dt>", queue);
        // each card: exactly what is loaded, the phase with its word, how much of how much, the time left; the chips choose by phase
        var card = DownloadsPageTests.Card(queue, 1);
        foreach (var word in new[] { "ph-loading", "Lädt", "noch ", "40 %", "role=\"meter\"" }) Assert.Contains(word, card);
        foreach (var chip in new[] { "loading", "processing", "waiting", "attention" }) Assert.Contains($"href=\"/downloads/queue?phase={chip}\"", queue);
        Assert.Contains("name=\"q\"", queue);
        // the torrent engine alone
        var (_, torrent) = await DownloadsPageTests.GetAsync(app, "/downloads/queue?client=Torrent", admin);
        Assert.Contains("Another Made-Up Film", torrent);
        Assert.DoesNotContain("A Third Made-Up Film", torrent);
        var (_, search) = await DownloadsPageTests.GetAsync(app, "/downloads/queue?q=third", admin);
        Assert.Contains("A Third Made-Up Film", search);
        Assert.DoesNotContain("Another Made-Up Film", search);

        var (memberPost, _, _) = await DownloadsPageTests.PostAsync(app, "/downloads/queue", member, ("do", "pause"), ("id", "1"));
        Assert.Equal(HttpStatusCode.Forbidden, memberPost);
        var (memberHistoryPost, _, _) = await DownloadsPageTests.PostAsync(app, "/downloads/history", member, ("do", "remove"), ("id", "1"));
        Assert.Equal(HttpStatusCode.Forbidden, memberHistoryPost);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheQueueIsEndlessByANextLinkWithACursor()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(DownloadsPageTests.Seed);
        await db.ExecAsync(MoreWork);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (_, first) = await DownloadsPageTests.GetAsync(app, "/downloads/queue", admin);
        var next = Regex.Match(first, "<a[^>]*rel=\"next\"[^>]*href=\"([^\"]+)\"|<a[^>]*href=\"([^\"]+)\"[^>]*rel=\"next\"");
        Assert.True(next.Success, "a full page has a next link");
        var href = System.Net.WebUtility.HtmlDecode(next.Groups[1].Success ? next.Groups[1].Value : next.Groups[2].Value);
        Assert.Matches("after=\\d+", href);
        Assert.DoesNotContain("page=", href);
        var firstRows = Regex.Matches(first, "name=\"id\" value=\"\\d+\"").Count;
        Assert.Equal(25, firstRows);

        var (_, second) = await DownloadsPageTests.GetAsync(app, href, admin);
        var secondIds = Regex.Matches(second, "name=\"id\" value=\"(\\d+)\"").Select(m => m.Groups[1].Value).ToArray();
        // 33 downloads in all: 8 are left, none of them on the first page
        Assert.Equal(8, secondIds.Length);
        Assert.Empty(secondIds.Intersect(Regex.Matches(first, "name=\"id\" value=\"(\\d+)\"").Select(m => m.Groups[1].Value)));
        Assert.DoesNotContain("rel=\"next\"", second);
        await app.StopAsync();
    }

    [Fact]
    public async Task ABulkPauseAndResumeChangeTheRowsAndAVpnHintSaysWaitingForVpn()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(DownloadsPageTests.Seed);
        await db.ExecAsync(MoreWork);
        await db.ExecAsync("""UPDATE "Operations" SET "HintKey" = 'vpn_unavailable' WHERE "AcquisitionReleaseId" = 3""");
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (_, before) = await DownloadsPageTests.GetAsync(app, "/downloads/queue?q=third", admin);
        Assert.Contains("Wartet auf VPN", before);

        var ids = (await db.ColumnAsync("""SELECT "Id"::text FROM "Operations" WHERE "AcquisitionConnectionId" = 1 ORDER BY "Id" LIMIT 2""")).ToArray();
        var (status, _, location) = await DownloadsPageTests.PostAsync(app, "/downloads/queue?client=Usenet", admin, ("do", "pause"), ("id", ids[0]), ("id", ids[1]));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/downloads/queue?client=Usenet", location);
        Assert.Equal(["3", "3"], await db.ColumnAsync($"""SELECT "DownloadStateTypeId"::text FROM "Operations" WHERE "Id" IN ({ids[0]}, {ids[1]}) ORDER BY "Id" """));
        var (_, paused) = await DownloadsPageTests.GetAsync(app, "/downloads/queue?client=Usenet", admin);
        Assert.Contains("value=\"resume\"", paused);
        Assert.Contains("Pausiert", paused);

        await DownloadsPageTests.PostAsync(app, "/downloads/queue", admin, ("do", "resume"), ("id", ids[0]), ("id", ids[1]));
        Assert.Equal(["2", "2"], await db.ColumnAsync($"""SELECT "DownloadStateTypeId"::text FROM "Operations" WHERE "Id" IN ({ids[0]}, {ids[1]}) ORDER BY "Id" """));

        // a single row button posts through the query's id and goes back to the sent address
        var (single, _, back) = await DownloadsPageTests.PostAsync(app, "/downloads/queue?id=" + ids[0], admin, ("do", "pause"), ("next", "/downloads/queue?q=extra"));
        Assert.Equal(HttpStatusCode.SeeOther, single);
        Assert.Equal("/downloads/queue?q=extra", back);
        Assert.Equal(["3"], await db.ColumnAsync($"""SELECT "DownloadStateTypeId"::text FROM "Operations" WHERE "Id" = {ids[0]}"""));
        // an address that is not this list is never followed
        var (_, _, elsewhere) = await DownloadsPageTests.PostAsync(app, "/downloads/queue", admin, ("do", "queue_resume"), ("next", "https://example.com/"));
        Assert.Equal("/downloads/queue", elsewhere);

        // a removal asks first, for several downloads at once, and goes back to the queue
        var (asked, dialog) = await DownloadsPageTests.GetAsync(app, $"/downloads/remove/{ids[0]}?back=%2Fdownloads%2Fqueue%3Fclient%3DUsenet&more={ids[1]}", admin);
        Assert.Equal(HttpStatusCode.OK, asked);
        Assert.Contains("name=\"more\" value=\"" + ids[1] + "\"", dialog);
        var (removed, _, removedBack) = await DownloadsPageTests.PostAsync(app, "/downloads/remove/" + ids[0], admin, ("back", "/downloads/queue?client=Usenet"), ("more", ids[1]));
        Assert.Equal(HttpStatusCode.SeeOther, removed);
        Assert.Equal("/downloads/queue?client=Usenet", removedBack);
        Assert.Equal(["0"], await db.ColumnAsync($"""SELECT count(*)::text FROM "Operations" WHERE "Id" IN ({ids[0]}, {ids[1]}) AND "OperationStatusTypeId" IN (1, 2)"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task TheHistoryFiltersByStatusAndRetriesOnlyAFailedDownload()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(DownloadsPageTests.Seed);
        await db.ExecAsync(HistoryWork);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, all) = await DownloadsPageTests.GetAsync(app, "/downloads/history", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        foreach (var title in new[] { "A Failed Made-Up Film", "A Done Made-Up Film", "An Importing Made-Up Film" }) Assert.Contains(title, all);
        Assert.DoesNotContain("A Third Made-Up Film", all);
        foreach (var word in new[] { "Fehlgeschlagen", "Wird importiert", "Fertig" }) Assert.Contains(word, all);

        var (_, failed) = await DownloadsPageTests.GetAsync(app, "/downloads/history?status=failed", admin);
        Assert.Contains("A Failed Made-Up Film", failed);
        Assert.DoesNotContain("A Done Made-Up Film", failed);
        var (_, done) = await DownloadsPageTests.GetAsync(app, "/downloads/history?status=done", admin);
        Assert.Contains("A Done Made-Up Film", done);
        Assert.DoesNotContain("A Failed Made-Up Film", done);
        Assert.DoesNotContain("An Importing Made-Up Film", done);
        var (_, importing) = await DownloadsPageTests.GetAsync(app, "/downloads/history?status=importing", admin);
        Assert.Contains("An Importing Made-Up Film", importing);
        Assert.DoesNotContain("A Done Made-Up Film", importing);

        // retry only on the failed row; every row can be removed
        Assert.Single(Regex.Matches(all, "value=\"retry\""));
        Assert.Equal(3, Regex.Matches(all, "value=\"remove\"").Count);

        var doneId = (await db.ColumnAsync("""SELECT "Id"::text FROM "Operations" WHERE "OperationStatusTypeId" = 3 AND "ProgressPercent" = 100""")).Single();
        var (removed, _, location) = await DownloadsPageTests.PostAsync(app, "/downloads/history?id=" + doneId, admin, ("do", "remove"), ("next", "/downloads/history?status=done"));
        Assert.Equal(HttpStatusCode.SeeOther, removed);
        Assert.Equal("/downloads/history?status=done", location);
        Assert.Equal(["0"], await db.ColumnAsync($"""SELECT count(*)::text FROM "Operations" WHERE "Id" = {doneId}"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task TheOneQueueShowsTheWorkQualityAndWhyADownloadWaitsAndCanRetryItsImport()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(DownloadsPageTests.Seed);
        // the first film is an episode whose files wait for a person (their quality is not allowed)
        await db.ExecAsync("""
            UPDATE "Works" SET "MediaTypeId" = 2 WHERE "Id" = 1;
            UPDATE "AcquisitionReleases" SET "QualityKey" = 'WEBDL-1080p', "ParentUnitNumber" = 1, "UnitStart" = 5, "UnitEnd" = 5 WHERE "Id" = 1;
            UPDATE "Operations" SET "AttentionKey" = 'import_quality_not_allowed' WHERE "AcquisitionReleaseId" = 1;
            """);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/downloads/queue", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        foreach (var label in new[] { "Qualität", "Grund" }) Assert.Contains($"<dt>{label}</dt>", body);
        Assert.True(body.Contains("href=\"/Admin/Works/1\""), body[Math.Max(0, body.IndexOf("A Made-Up Film", StringComparison.Ordinal) - 300)..Math.Min(body.Length, body.IndexOf("A Made-Up Film", StringComparison.Ordinal) + 300)]);
        Assert.Contains("Staffel 1, Folge 5", body);
        Assert.Contains("WEBDL-1080p", body);
        Assert.Contains("Die Qualität der Dateien erlaubt das Profil nicht", body);
        // retrying the import is in the card's menu and for the chosen cards; the manual import of a folder is the old page's flow
        Assert.Contains("value=\"retry_import\"", body);
        Assert.Contains("href=\"/Admin/Queue?import=true\"", body);
        Assert.Contains("Ordner importieren", body);

        var (memberStatus, _, _) = await DownloadsPageTests.PostAsync(app, "/downloads/queue", member, ("do", "retry_import"), ("id", "1"));
        Assert.Equal(HttpStatusCode.Forbidden, memberStatus);
        var (retry, _, location) = await DownloadsPageTests.PostAsync(app, "/downloads/queue?id=1", admin, ("do", "retry_import"), ("next", "/downloads/queue"));
        Assert.Equal(HttpStatusCode.SeeOther, retry);
        Assert.Equal("/downloads/queue", location);
        await app.StopAsync();
    }

    // an operation of a type that is not fetched from outside (a job, and a type added later), made to look like a download in every other way
    private const string OtherTypes = """
        INSERT INTO "OperationTypes" ("Id", "Key") VALUES (99, 'MadeUpLater');
        INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (1, 'A Job Made-Up Film'), (1, 'A Later Made-Up Film'), (1, 'A Failed Job Made-Up Film');
        INSERT INTO "WantedItems" ("WorkId") SELECT "Id" FROM "Works" WHERE "CanonicalTitle" LIKE '%Job Made-Up%' OR "CanonicalTitle" LIKE '%Later Made-Up%';
        INSERT INTO "AcquisitionReleases" ("WantedItemId", "AcquisitionConnectionId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId")
            SELECT item."Id", NULL, 'o' || item."Id", 'Other.Release.' || item."Id", 1 FROM "WantedItems" AS item JOIN "Works" AS work ON work."Id" = item."WorkId"
            WHERE work."CanonicalTitle" LIKE '%Job Made-Up%' OR work."CanonicalTitle" LIKE '%Later Made-Up%';
        INSERT INTO "WorkerJobs" ("Key") VALUES ('downloads') ON CONFLICT ("Key") DO NOTHING;
        -- the database allows no size and no download state on another type, and a job row only as a failed one
        INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AcquisitionConnectionId", "ProgressPercent", "WorkerJobKey", "FinishedAt")
            SELECT CASE work."CanonicalTitle" WHEN 'A Failed Job Made-Up Film' THEN 4 ELSE 99 END,
                   CASE work."CanonicalTitle" WHEN 'A Job Made-Up Film' THEN 2 ELSE 4 END, release."Id", 1, 40,
                   CASE work."CanonicalTitle" WHEN 'A Failed Job Made-Up Film' THEN 'downloads' END,
                   CASE WHEN work."CanonicalTitle" <> 'A Job Made-Up Film' THEN now() END
            FROM "AcquisitionReleases" AS release JOIN "WantedItems" AS item ON item."Id" = release."WantedItemId" JOIN "Works" AS work ON work."Id" = item."WorkId" WHERE release."ReleaseIdentity" LIKE 'o%';
        """;

    [Fact]
    public async Task OnlyWhatIsFetchedFromOutsideStandsOnDownloadsAndIsPausedByPauseAll()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(DownloadsPageTests.Seed);
        await db.ExecAsync(OtherTypes);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        foreach (var path in new[] { "/downloads", "/downloads/queue", "/downloads/queue?phase=loading", "/downloads/queue?phase=processing", "/downloads/history", "/downloads/history?status=failed" })
        {
            var (status, body) = await DownloadsPageTests.GetAsync(app, path, admin);
            Assert.Equal(HttpStatusCode.OK, status);
            foreach (var title in new[] { "A Job Made-Up Film", "A Later Made-Up Film", "A Failed Job Made-Up Film" }) Assert.DoesNotContain(title, body);
        }

        // the counts are those of the three downloads: the Usenet tile still counts one
        var (_, overview) = await DownloadsPageTests.GetAsync(app, "/downloads", admin);
        Assert.Contains("1 aktiv", overview);
        Assert.DoesNotContain("3 aktiv", overview);

        const string Others = """SELECT concat_ws(',', "OperationStatusTypeId", "DownloadStateTypeId", "QueuePosition", "DownloadPriorityTypeId") FROM "Operations" WHERE "OperationTypeId" <> 2 ORDER BY "Id" """;
        var before = await db.ColumnAsync(Others);
        Assert.Equal(3, before.Count);
        foreach (var path in new[] { "/downloads", "/downloads/queue" })
        {
            var (status, _, _) = await DownloadsPageTests.PostAsync(app, path, admin, ("do", "queue_pause"));
            Assert.Equal(HttpStatusCode.SeeOther, status);
        }

        Assert.Equal(["3", "3", "3"], await db.ColumnAsync("""SELECT "DownloadStateTypeId"::text FROM "Operations" WHERE "OperationTypeId" = 2 ORDER BY "Id" """));
        Assert.Equal(before, await db.ColumnAsync(Others));
        await app.StopAsync();
    }

    [Theory]
    [InlineData("/downloads", "queue_pause")]
    [InlineData("/downloads", "queue_resume")]
    [InlineData("/downloads/queue", "pause")]
    [InlineData("/downloads/queue", "resume")]
    [InlineData("/downloads/queue", "top")]
    [InlineData("/downloads/queue", "remove")]
    [InlineData("/downloads/queue", "retry_import")]
    [InlineData("/downloads/queue", "queue_pause")]
    [InlineData("/downloads/queue", "queue_resume")]
    [InlineData("/downloads/history", "retry")]
    [InlineData("/downloads/history", "retry_import")]
    [InlineData("/downloads/history", "remove")]
    public async Task EveryPostActionRefusesACallerWithoutThePermission(string path, string action)
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(DownloadsPageTests.Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        const string State = """SELECT concat_ws(',', "OperationStatusTypeId", "DownloadStateTypeId", "QueuePosition", "DownloadPriorityTypeId") FROM "Operations" ORDER BY "Id" """;
        var before = await db.ColumnAsync(State);

        var (status, _, _) = await DownloadsPageTests.PostAsync(app, path, member, ("do", action), ("id", "1"));

        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal(before, await db.ColumnAsync(State));
        await app.StopAsync();
    }
}
