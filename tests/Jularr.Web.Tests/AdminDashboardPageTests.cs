using System.Net;
using Base.Accounts;
using Base.Service;
using Jularr.Backend.Data.Admin.System.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Instance;
using Jularr.Backend.Data.System.Worker.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.System.Worker.V1;
using Jularr.Web.Pages;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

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
        Assert.DoesNotContain("Offene Anfragen", body);
        Assert.DoesNotContain("<style", body);

        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = ("Key" = 'Requests') WHERE "Key" IN ('Acquisition', 'Requests');""");
        var (_, other) = await DownloadsPageTests.GetAsync(app, "/admin", admin);
        Assert.Contains("Offene Anfragen", other);
        Assert.DoesNotContain("Downloads laufen", other);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Offene Anfragen", memberBody);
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

    // the workers' own load of what they keep: from then on this process counts as the one that runs the jobs
    private static async Task WorkerAsync(WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<LoadWorkerJobsV1>().ExecuteAsync<UpdateResult>(new LoadWorkerJobsParametersV1(), default, CancellationToken.None);
    }

    // two jobs that failed for the same reason are one row, each name leading to its job; a job this process cannot run gets no "run again", and running it anyway is refused instead of answered with "it runs"
    [Fact]
    public async Task NeedsHelpSaysTheCauseOnceForAllItHitAndOffersNoRunWhereNoneIsPossible()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await db.ExecAsync("""
            INSERT INTO "WorkerJobs" ("Key", "LastFinishedAt", "LastResultTypeId", "LastErrorKey", "NextRunAt") VALUES
                ('providerSync', now(), 2, 'internal_error', now() + interval '30 minutes'), ('backup', now(), 2, 'internal_error', now() + interval '30 minutes'), ('backupQueue', now(), 2, 'database_busy', NULL)
                ON CONFLICT ("Key") DO UPDATE SET "LastFinishedAt" = EXCLUDED."LastFinishedAt", "LastResultTypeId" = 2, "LastErrorKey" = EXCLUDED."LastErrorKey", "NextRunAt" = EXCLUDED."NextRunAt";
            INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "WorkerJobKey", "ErrorKey", "FinishedAt")
                VALUES (11, 4, 4, 'providerSync', 'internal_error', now()), (12, 4, 4, 'backup', 'internal_error', now()), (13, 4, 4, 'backupQueue', 'database_busy', now());
            """);

        // no worker here: the time comes from what the last pass kept, and nothing offers to run or claims to wait
        var (status, away) = await DownloadsPageTests.GetAsync(app, "/admin", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Neuer Versuch in 30 Min.", away);
        Assert.DoesNotContain("name=\"do\" value=\"run\"", away);
        Assert.DoesNotContain("Wartet", away);
        Assert.Contains("href=\"/admin/system/schedule#job-providersync\"", away);
        Assert.Contains("href=\"/admin/system/schedule#job-backupqueue\"", away);
        Assert.NotEqual(HttpStatusCode.SeeOther, await PostAsync(app, admin, ("do", "run"), ("ids", "11,12")));
        var (_, schedule) = await DownloadsPageTests.GetAsync(app, "/admin/system/schedule", admin);
        Assert.Contains("id=\"job-providersync\"", schedule);

        // the workers' process: the second load counts the interval from the last pass, as a change of the interval does
        await WorkerAsync(app);
        await WorkerAsync(app);
        var (_, body) = await DownloadsPageTests.GetAsync(app, "/admin", admin);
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

    // a job that tries again within minutes needs nobody: the time in words, and the whole row leads to it
    [Fact]
    public async Task AJobThatTriesAgainSoonSaysWhenAndItsRowLeadsToItInTheSchedule()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        await db.ExecAsync("""
            INSERT INTO "WorkerJobs" ("Key", "LastFinishedAt", "LastResultTypeId", "LastErrorKey", "NextRunAt") VALUES ('downloads', now(), 2, 'internal_error', now() + interval '5 minutes')
                ON CONFLICT ("Key") DO UPDATE SET "LastFinishedAt" = now(), "LastResultTypeId" = 2, "LastErrorKey" = 'internal_error', "NextRunAt" = now() + interval '5 minutes';
            INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "WorkerJobKey", "ErrorKey", "FinishedAt") VALUES (11, 4, 4, 'downloads', 'internal_error', now());
            """);

        var (_, body) = await DownloadsPageTests.GetAsync(app, "/admin", admin);
        Assert.Contains("Neuer Versuch in 5 Min.", body);
        Assert.Matches("<a class=\"row[^>]*href=\"/admin/system/schedule#job-downloads\"", body);
        Assert.DoesNotContain("name=\"do\" value=\"run\"", body);

        await db.ExecAsync("""UPDATE "WorkerJobs" SET "NextRunAt" = now() + interval '20 seconds' WHERE "Key" = 'downloads'""");
        Assert.Contains("Neuer Versuch gleich", (await DownloadsPageTests.GetAsync(app, "/admin", admin)).Body);

        // its time passed long ago: no worker runs anywhere, so no new try is promised
        await db.ExecAsync("""UPDATE "WorkerJobs" SET "NextRunAt" = now() - interval '2 hours' WHERE "Key" = 'downloads'""");
        var (_, dead) = await DownloadsPageTests.GetAsync(app, "/admin", admin);
        Assert.DoesNotContain("Neuer Versuch", dead);
        Assert.Contains("Zum Zeitplan", dead);
        await app.StopAsync();
    }

    // the title names the service, and the button leads to where exactly that one is set up
    [Fact]
    public async Task AServiceThatDoesNotAnswerIsNamedAndItsButtonLeadsToItsSetup()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Modules);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        await db.ExecAsync("""
            INSERT INTO "WorkerJobs" ("Key") VALUES ('health') ON CONFLICT DO NOTHING;
            INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "WorkerJobKey", "ErrorKey", "FinishedAt") VALUES (11, 4, 4, 'health', 'health_degraded', now());
            """);
        var (_, over) = await DownloadsPageTests.GetAsync(app, "/admin", admin);
        Assert.Contains("Ein Dienst war nicht erreichbar", over);
        Assert.Contains("href=\"/admin/system\"", over);

        await db.ExecAsync("""
            INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (5, 'Made-Up NAS', 3, '/srv/made-up', FALSE);
            INSERT INTO "StorageMountStates" ("StorageMountId", "StorageAvailabilityTypeId", "DiagnosticCode", "CheckedAt") VALUES (5, 2, 'probe_timeout', now());
            INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "Host", "UseSsl", "CheckedAt", "LastErrorKey")
                VALUES (7, 'Made-Up News', 6, 'news.example.com', TRUE, now(), 'acquisition_authentication_failed');
            """);
        var (_, body) = await DownloadsPageTests.GetAsync(app, "/admin", admin);
        Assert.Contains("Made-Up NAS ist nicht erreichbar", body);
        Assert.Contains("href=\"/admin/storage/5\"", body);
        Assert.Contains("Speicher prüfen", body);
        Assert.Contains("Made-Up News ist nicht erreichbar", body);
        Assert.Contains("href=\"/Admin/Downloads/Servers\"", body);
        Assert.Contains("Verbindung prüfen", body);
        await app.StopAsync();
    }

    [Theory]
    [InlineData(HealthServiceType.Storage, "mount:5", "/admin/storage/5")]
    [InlineData(HealthServiceType.Indexer, "connection:7", "/admin/sources/7")]
    [InlineData(HealthServiceType.DownloadClient, "connection:7", "/Admin/Downloads/Servers")]
    [InlineData(HealthServiceType.MediaServer, "mediaserver:plex", "/admin/integrations/servers")]
    [InlineData(HealthServiceType.Provider, "provider:tmdb", "/admin/integrations")]
    [InlineData(HealthServiceType.Database, "database", "/admin/system")]
    public void EveryKindOfServiceHasItsPage(HealthServiceType type, string key, string href) =>
        Assert.Equal(href, ServiceHelp.Of(new HealthServiceV1(type, key, null, HealthStateType.Unavailable, null, null), []).Href);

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
        Assert.DoesNotContain("Laufende Wiedergaben", off);

        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Playback';""");
        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Laufende Wiedergaben", body);
        Assert.Contains("1 mit Umwandlung", body);
        Assert.Matches("""href="/activity"[^>]*>[^<]*(<[^>]*>[^<]*)*Laufende Wiedergaben""", body);
        await app.StopAsync();
    }
}
