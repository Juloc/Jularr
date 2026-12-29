using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class LibraryPageTests
{
    // a made-up film with a stored poster address and a made-up series, each with one present file
    internal const string Seed = """
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (801, 1, 'A Made-Up Film'), (802, 2, 'A Made-Up Series');
        INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "Value", "IsManual") VALUES
            (801, 'Poster', '/api/v1/covers/801/poster?v=ab12cd', TRUE), (802, 'Poster', '/api/v1/covers/802/poster?v=ab12cd', TRUE);
        INSERT INTO "WorkEditions" ("WorkId") SELECT "Id" FROM "Works";
        INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT "WorkId", "WorkId", "Id" FROM "WorkEditions";
        INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") SELECT "Id", "Id", "Id", 1 FROM "Works";
        INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('Made-Up Mount', 3, '/srv/made-up', FALSE);
        INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") SELECT 1, 'Made-Up Films', 1, "Id", 'films' FROM "StorageMounts";
        INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") SELECT 1, "Id" || '.mkv', 100, now(), now(), "Id" FROM "MediaAssets";
        """;

    internal static async Task<(WebApplication App, string Member)> StartAsync(TestDatabase db)
    {
        await JularrSchema.InstallAsync(db);
        var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        await db.ExecAsync(Seed);
        return (app, member);
    }

    [Fact]
    public async Task APersonSeesTheTitlesOfTheLibraryWithTheirCovers()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/library", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("A Made-Up Film", body);
        Assert.Contains("A Made-Up Series", body);
        Assert.Contains("/api/v1/covers/801/poster-500?v=ab12cd", body);
        Assert.Contains("/api/v1/covers/802/poster-500?v=ab12cd", body);
        await app.StopAsync();
    }

    [Fact]
    public async Task AMediumShowsOnlyItsTitles()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/library/filme", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("A Made-Up Film", body);
        Assert.DoesNotContain("A Made-Up Series", body);
        // a search without a hit offers the same list without the search
        var (_, none) = await DownloadsPageTests.GetAsync(app, "/library/filme?q=nowhere&view=liste", member);
        Assert.DoesNotContain("A Made-Up Film", none);
        Assert.Contains("href=\"/library/filme?view=liste\"", none);
        var (unknown, _) = await DownloadsPageTests.GetAsync(app, "/library/nothing", member);
        Assert.Equal(HttpStatusCode.NotFound, unknown);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheListViewShowsRows()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/library?view=liste", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("class=\"media-items\"", body);
        Assert.Contains("media-item", body);
        Assert.DoesNotContain("class=\"media-wrap\"", body);
        Assert.Contains("A Made-Up Series", body);
        // the part the pager asks: the same entries as one list, without a next pager on the last page
        var (rowsStatus, rows) = await DownloadsPageTests.GetAsync(app, "/library-rows?kind=serien&view=liste", member);
        Assert.Equal(HttpStatusCode.OK, rowsStatus);
        Assert.Contains("A Made-Up Series", rows);
        Assert.DoesNotContain("A Made-Up Film", rows);
        Assert.DoesNotContain("b-pager", rows);
        await app.StopAsync();
    }

    [Fact]
    public async Task ARowCarriesDescriptionGenresRuntimeAndTheKeyOfItsFile()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var owner = app;
        await db.ExecAsync("""
            UPDATE "Works" SET "RuntimeMinutes" = 101 WHERE "Id" = 801;
            INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "Value", "IsManual") VALUES (801, 'Overview', 'A made-up story', TRUE), (801, 'Genres', 'Drama', TRUE);
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (803, 3, 'A Made-Up Book');
            INSERT INTO "WorkEditions" ("WorkId") VALUES (803);
            INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT 803, 803, "Id" FROM "WorkEditions" WHERE "WorkId" = 803;
            INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (803, 803, 803, 3);
            INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") VALUES (1, '803.epub', 100, now(), now(), 803);
            """);

        var (_, body) = await DownloadsPageTests.GetAsync(app, "/library?view=liste", member);
        Assert.Contains("A made-up story", body);
        Assert.Contains("Drama", body);
        Assert.Contains("41 ", body);
        Assert.Contains("href=\"/watch/801\"", body);
        Assert.Contains("href=\"/reader/803\"", body);
        // the tiles carry none of the words, but their covers play and read
        var (_, tiles) = await DownloadsPageTests.GetAsync(app, "/library", member);
        Assert.DoesNotContain("A made-up story", tiles);
        Assert.Contains("href=\"/watch/801\"", tiles);
        Assert.Contains("href=\"/reader/803\"", tiles);
        await app.StopAsync();
    }

    // "continue" stands over every medium's own list too, as tiles and as rows, and only with that medium's titles
    [Fact]
    public async Task TheStartedTitlesStandOverEveryMedium()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var owner = app;
        await db.ExecAsync("""INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "ProgressPositionTypeId", "PositionMs", "DurationMs") SELECT profile."Id", work."Id", 1, 600000, 3600000 FROM "Profiles" AS profile CROSS JOIN "Works" AS work;""");
        foreach (var view in new[] { "", "?view=liste" })
        {
            var (_, films) = await DownloadsPageTests.GetAsync(app, "/library/filme" + view, member);
            Assert.Contains("Weiterschauen", films);
            Assert.DoesNotContain("A Made-Up Series", films);
            var (_, series) = await DownloadsPageTests.GetAsync(app, "/library/serien" + view, member);
            Assert.Contains("Weiterschauen", series);
            Assert.DoesNotContain("A Made-Up Film", series);
            var (_, every) = await DownloadsPageTests.GetAsync(app, "/library" + view, member);
            Assert.Contains("Weitermachen", every);
        }
        var (_, searched) = await DownloadsPageTests.GetAsync(app, "/library/filme?q=film", member);
        Assert.DoesNotContain("Weiterschauen", searched);
        await app.StopAsync();
    }

    // the filter sheet: the genres stand in the order of the person's language, and a quick pick of years keeps what is chosen
    [Fact]
    public async Task TheFilterOrdersTheGenresByTheirNamesAndItsQuickPicksKeepTheRest()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var owner = app;
        await db.ExecAsync("""INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "Value", "IsManual") VALUES (801, 'Genres', 'Comedy, Crime, Drama', TRUE), (802, 'Genres', 'Drama', TRUE);""");

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/library?genre=Drama&view=liste", member);
        Assert.Equal(HttpStatusCode.OK, status);
        var sheet = body[body.IndexOf("id=\"filter\"", StringComparison.Ordinal)..];
        int At(string word) => sheet.IndexOf(word, StringComparison.Ordinal);
        Assert.True(At("Drama") >= 0 && At("Drama") < At("Komödie") && At("Komödie") < At("Krimi"));
        Assert.Contains("href=\"/library?view=liste&amp;genre=Drama&amp;yfrom=2020\"", sheet);
        Assert.Contains("2020er", sheet);
        Assert.Contains("Ab 8", sheet);
        await app.StopAsync();
    }

    [Fact]
    public async Task AnAnonymousPersonSeesNoTitle()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, _) = await StartAsync(db);
        await using var owner = app;

        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/library");
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("Made-Up", await response.Content.ReadAsStringAsync());
        await app.StopAsync();
    }
}
