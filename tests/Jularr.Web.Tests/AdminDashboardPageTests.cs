using System.Net;

namespace Jularr.Web.Tests;

public sealed class AdminDashboardPageTests
{
    private const string Modules = """
        UPDATE "InstanceModules" SET "IsEnabled" = ("Key" = 'Acquisition') WHERE "Key" IN ('Acquisition', 'Requests');
        """;

    // one failed backup: a task that needs help
    private const string Failed = """INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "FinishedAt") VALUES (3, 4, now());""";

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
    public async Task NeedsHelpShowsAFailedTaskWithRetryAndIsAbsentWithoutOne()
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
        Assert.Contains("/activity/retry/1", body);
        await app.StopAsync();
    }
}
