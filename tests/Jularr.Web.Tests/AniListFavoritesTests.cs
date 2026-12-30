using System.Net;

namespace Jularr.Web.Tests;

// The lists of a connected AniList account beside the collections of the favourites.
public sealed class AniListFavoritesTests
{
    private const string Connected = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'AniList');
        INSERT INTO "AniListConnections" ("ProfileId", "ViewerId", "ViewerName", "ProtectedToken") SELECT "Id", "Id"::integer, 'viewer', '\x00' FROM "Profiles";
        INSERT INTO "AniListEntries" ("ProfileId", "MediaId", "ListEntryId", "IsManga", "Title", "Status", "Progress", "RemoteUpdatedAt")
            SELECT "Id", number, number, FALSE, 'Planned Show ' || number, 'PLANNING', 0, now() - number * interval '1 minute' FROM "Profiles" CROSS JOIN generate_series(1, 50) AS number;
        """;

    private static async Task<string> Page(Microsoft.AspNetCore.Builder.WebApplication app, string token, string path, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var (status, body) = await DownloadsPageTests.GetAsync(app, path, token);
        Assert.True(status == expected, path + ": " + status);
        return WebUtility.HtmlDecode(body);
    }

    [Fact]
    public async Task AConnectedPersonSeesTheListsWithTheirCountsPageByPage()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await LibraryPageTests.StartAsync(db);
        await using var owner = app;
        // nothing new without a connected account
        Assert.DoesNotContain("anilist=", await Page(app, member, "/favorites"));
        Assert.DoesNotContain("Geplant (", await Page(app, member, "/favorites?anilist=PLANNING"));

        await db.ExecAsync(Connected);
        var page = await Page(app, member, "/favorites");
        Assert.Contains("Geplant (50)", page);
        Assert.Contains("Schaue ich / Lese ich (0)", page);
        Assert.DoesNotContain("REPEATING", page);

        var planned = await Page(app, member, "/favorites?anilist=PLANNING");
        Assert.Contains("Planned Show 1<", planned);
        Assert.DoesNotContain("Planned Show 49<", planned);
        Assert.Contains("Nicht in der Bibliothek", planned);
        Assert.Contains("href=\"/discover/anime?q=Planned%20Show%201\"", planned);
        Assert.Contains("href=\"/favorites?anilist=PLANNING&p=2\"", planned);
        Assert.Contains("Planned Show 49<", await Page(app, member, "/favorites?anilist=PLANNING&p=2"));
        Assert.Contains("Planned Show 1<", await Page(app, member, "/favorites?anilist=PLANNING&view=liste"));
        Assert.Contains("Auf dieser Liste steht nichts", await Page(app, member, "/favorites?anilist=DROPPED"));
        await Page(app, member, "/favorites?anilist=NOTHING", HttpStatusCode.NotFound);

        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = FALSE WHERE "Key" = 'AniList'""");
        Assert.DoesNotContain("anilist=", await Page(app, member, "/favorites"));
        await app.StopAsync();
    }
}
