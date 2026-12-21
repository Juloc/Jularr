using System.Net;

namespace Jularr.Web.Tests;

public sealed class ServerPageTests
{
    // one failed task, so the figure has something to link to
    private const string Seed = """
        INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "FinishedAt") VALUES (3, 4, now());
        """;

    [Fact]
    public async Task AdminSeesTheFiguresToolsAndTabsAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/system", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Datenbank", body);
        Assert.Contains("Aufgaben fehlgeschlagen", body);
        Assert.Contains("href=\"/activity\"", body);
        Assert.Contains("Werkzeuge", body);
        Assert.Contains("pg_dump (sichert die Datenbank)", body);
        // the tab row of Maintenance, with the pages still on the old host
        Assert.Contains("href=\"/admin/system/schedule\"", body);
        Assert.Contains("href=\"/admin/system/backup\"", body);
        Assert.Contains("Noch keine Dateien in der Bibliothek.", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/system", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Werkzeuge", memberBody);
        await app.StopAsync();
    }
}
