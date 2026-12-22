using System.Net;

namespace Jularr.Web.Tests;

public sealed class WorksPageTests
{
    // two made-up titles of different types (a film and a series), each wanted so that the library list holds it
    private const string Seed = """
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (701, 1, 'A Made-Up Film', 2019), (702, 2, 'Another Made-Up Series', 2021);
        INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (801, 701), (802, 702);
        """;

    [Fact]
    public async Task AdminSeesBothTitlesWithTheirLinksAndTheTypeChipsAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/works", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("A Made-Up Film", body);
        Assert.Contains("Another Made-Up Series", body);
        Assert.Contains("href=\"/works/701\"", body);
        Assert.Contains("href=\"/Details/702\"", body);
        // "View" is an icon button of the row, not an entry of a menu
        Assert.Contains("aria-label=\"Ansehen\"", body);
        Assert.DoesNotContain("Weitere Aktionen für diese Zeile", body);
        Assert.Contains("href=\"/works?type=movie\"", body);
        Assert.Contains("href=\"/works?type=series\"", body);
        // only the types that hold titles get a chip
        Assert.DoesNotContain("type=game", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/works", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("A Made-Up Film", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheTypeChipAndTheSearchNarrowTheList()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (_, movies) = await DownloadsPageTests.GetAsync(app, "/works?type=movie", admin);
        Assert.Contains("A Made-Up Film", movies);
        Assert.DoesNotContain("Another Made-Up Series", movies);

        var (_, found) = await DownloadsPageTests.GetAsync(app, "/works?q=series", admin);
        Assert.Contains("Another Made-Up Series", found);
        Assert.DoesNotContain("A Made-Up Film", found);

        var (_, none) = await DownloadsPageTests.GetAsync(app, "/works?q=nothing-like-it", admin);
        Assert.DoesNotContain("href=\"/works/70", none);
        await app.StopAsync();
    }
}
