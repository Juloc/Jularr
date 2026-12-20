using System.Net;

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
        Assert.Contains("href=\"/Details/501\"", body);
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
}
