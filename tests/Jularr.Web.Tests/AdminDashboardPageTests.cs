using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class AdminDashboardPageTests
{
    private const string Modules = """
        UPDATE "InstanceModules" SET "IsEnabled" = ("Key" = 'Acquisition') WHERE "Key" IN ('Acquisition', 'Requests');
        """;

    // one failed backup: a task that needs help
    private const string Failed = """INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "FinishedAt") VALUES (3, 4, now());""";

    private static async Task<HttpStatusCode> PostAsync(WebApplication app, string session, params (string Name, string Value)[] fields)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/admin");
        request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + session);
        request.Headers.Add("Origin", "http://localhost");
        request.Headers.Host = "localhost";
        request.Headers.Add(RequestChecks.Header, "1");
        request.Content = new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    [Fact]
    public async Task AdminSeesTheTilesOfTheModulesThatAreOnAndNotOfOneThatIsOffAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Modules);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        // Acquisition is on: its tile is there; Requests is off: no tile (the menu links to the same pages, so the labels tell)
        Assert.Contains("Downloads laufen", body);
        Assert.DoesNotContain("Anfragen warten", body);
        Assert.DoesNotContain("<style", body);

        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = ("Key" = 'Requests') WHERE "Key" IN ('Acquisition', 'Requests');""");
        var (_, other) = await DownloadsPageTests.GetAsync(app, "/admin", admin);
        Assert.Contains("Anfragen warten", other);
        Assert.DoesNotContain("Downloads laufen", other);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Anfragen warten", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task NeedsHelpShowsAFailedTaskWithRunAgainAndIsAbsentWithoutOne()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (_, none) = await DownloadsPageTests.GetAsync(app, "/admin", admin);
        Assert.DoesNotContain("Braucht Hilfe", none);

        await db.ExecAsync(Failed);
        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Braucht Hilfe", body);
        Assert.Contains("Neu starten", body);
        Assert.Contains("name=\"ids\" value=\"1\"", body);
        await app.StopAsync();
    }

    // two jobs that failed for the same reason are one row; a queue that cannot be run by hand gets no "run again", and running it anyway is refused instead of answered with "it runs"
    [Fact]
    public async Task NeedsHelpSaysTheCauseOnceForAllItHitAndOffersNoRunWhereNoneIsPossible()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await db.ExecAsync("""
            INSERT INTO "WorkerJobs" ("Key") VALUES ('downloads'), ('discoverFeeds'), ('backupQueue') ON CONFLICT DO NOTHING;
            INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "WorkerJobKey", "ErrorKey", "FinishedAt")
                VALUES (11, 4, 4, 'downloads', 'internal_error', now()), (12, 4, 4, 'discoverFeeds', 'internal_error', now()), (13, 4, 4, 'backupQueue', 'database_busy', now());
            """);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(2, body.Split("Unerwarteter Fehler in Jularr").Length);
        Assert.Contains("Datenbank war überlastet", body);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(body, "name=\"do\" value=\"run\""));

        Assert.Equal(HttpStatusCode.SeeOther, await PostAsync(app, admin, ("do", "run"), ("ids", "11,12")));
        Assert.NotEqual(HttpStatusCode.SeeOther, await PostAsync(app, admin, ("do", "run"), ("ids", "13")));
        Assert.NotEqual(HttpStatusCode.SeeOther, await PostAsync(app, member, ("do", "dismiss"), ("ids", "13")));
        Assert.Equal(["1"], await db.ColumnAsync("""SELECT count(*)::text FROM "Operations" WHERE "Id" = 13 AND "DismissedAt" IS NULL"""));
        Assert.Equal(HttpStatusCode.SeeOther, await PostAsync(app, admin, ("do", "dismiss"), ("ids", "13")));
        Assert.Equal(["0"], await db.ColumnAsync("""SELECT count(*)::text FROM "Operations" WHERE "Id" = 13 AND "DismissedAt" IS NULL"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task StreamsNowTileCountsLivePlaybackAndItsTranscodesOnlyWithThePlaybackModuleAndLinksToActivity()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        // the films are not what the tile reads: the media columns may stay empty in this test database
        await db.ExecAsync("ALTER TABLE \"PlaybackSessions\" ALTER COLUMN \"MediaAssetId\" DROP NOT NULL, ALTER COLUMN \"StoredFileId\" DROP NOT NULL");
        // two live sessions (one transcodes), one that stopped reporting and one that ended: only the first two count
        await db.ExecAsync("""
            INSERT INTO "PlaybackSessions" ("PublicId", "ProfileId", "PlaybackModeTypeId", "LastSeenAt", "EndedAt")
                SELECT gen_random_uuid(), (SELECT min("Id") FROM "Profiles"), mode, seen, ended
                FROM (VALUES (1, now(), NULL::timestamptz), (3, now(), NULL), (3, now() - interval '10 minutes', NULL), (1, now(), now())) AS s (mode, seen, ended);
            """);

        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = FALSE WHERE "Key" = 'Playback';""");
        var (_, off) = await DownloadsPageTests.GetAsync(app, "/admin", admin);
        Assert.DoesNotContain("Streams jetzt", off);

        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Playback';""");
        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Streams jetzt", body);
        Assert.Contains("1 transcodiert", body);
        Assert.Matches("""href="/activity"[^>]*>[^<]*(<[^>]*>[^<]*)*Streams jetzt""", body);
        await app.StopAsync();
    }
}
