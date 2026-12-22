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
    public async Task AdminSeesBothTitlesWithTheirLinksAndTheTypeFilterAndAMemberIsRefused()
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
        // one dropdown with the types that hold titles, each with its count; no chip row
        Assert.Contains("Filme (1)", body);
        Assert.Contains("Serien (1)", body);
        Assert.DoesNotContain("Spiele (", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/works", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("A Made-Up Film", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task OneAddressValueAndTheSearchNarrowTheList()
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
        // the bar stays, with "no matches" and the way back
        Assert.Contains("name=\"type\"", none);
        Assert.Contains("Keine Treffer", none);
        Assert.Contains("Filter zurücksetzen", none);

        var (_, unknown) = await DownloadsPageTests.GetAsync(app, "/works?type=nothing", admin);
        Assert.Contains("A Made-Up Film", unknown);
        Assert.Contains("Another Made-Up Series", unknown);
        await app.StopAsync();
    }

    [Fact]
    public async Task TwoTypesListTheirUnionAndTheCrossesDropOnlyTheirOwnFilter()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        // an anime film is anime, not a film
        await db.ExecAsync("""
            INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle") VALUES (703, 1, 1, 'A Made-Up Anime Film');
            INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (803, 703);
            """);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (_, movies) = await DownloadsPageTests.GetAsync(app, "/works?type=movie", admin);
        Assert.DoesNotContain("href=\"/works/703\"", movies);

        var (_, both) = await DownloadsPageTests.GetAsync(app, "/works?type=movie&type=anime&q=made", admin);
        Assert.Contains("href=\"/works/701\"", both);
        Assert.Contains("href=\"/works/703\"", both);
        Assert.DoesNotContain("href=\"/works/702\"", both);
        // the x of the type keeps the search, the x of the search keeps both types
        Assert.Contains("href=\"/works?q=made\"", both);
        Assert.Contains("href=\"/works?type=movie&amp;type=anime\"", both);

        // a second page: the pager and the part keep both types
        await db.ExecAsync("""
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") SELECT 1000 + n, 1, 'B Film ' || lpad(n::text, 2, '0') FROM generate_series(1, 40) AS n;
            INSERT INTO "WantedItems" ("Id", "WorkId") SELECT 2000 + n, 1000 + n FROM generate_series(1, 40) AS n;
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (704, 2, 'Z Made-Up Series');
            INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (804, 704);
            """);
        var (_, first) = await DownloadsPageTests.GetAsync(app, "/works?type=movie&type=anime", admin);
        Assert.Contains("/works-more?type=movie&amp;type=anime&amp;page=2", first);
        var (_, part) = await DownloadsPageTests.GetAsync(app, "/works-more?type=movie&type=anime&page=2", admin);
        Assert.Contains("B Film 40", part);
        Assert.DoesNotContain("Z Made-Up Series", part);
        await app.StopAsync();
    }
}
