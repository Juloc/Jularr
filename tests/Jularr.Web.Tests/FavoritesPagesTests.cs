using System.Net;
using Base.Accounts;
using Base.Service;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Web.Pages;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class FavoritesPagesTests
{
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Library';
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (801, 1, 'A Made-Up Film', 2019);
        INSERT INTO "WorkTitles" ("WorkId", "Title", "IsManual") VALUES (801, 'A Made-Up Film', TRUE);
        """;

    // the film's file, so it is available
    private const string Present = """
        INSERT INTO "WorkEditions" ("WorkId") VALUES (801);
        INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT "WorkId", "WorkId", "Id" FROM "WorkEditions";
        INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (801, 801, 801, 1);
        INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('Made-Up Mount', 3, '/srv/made-up', FALSE);
        INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") SELECT 1, 'Made-Up Films', 1, "Id", 'films' FROM "StorageMounts";
        INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") VALUES (1, '801.mkv', 100, now(), now(), 801);
        """;

    [Fact]
    public void EveryMediumHasAWordThatReadsBack()
    {
        foreach (var kind in LibraryKind.All)
        {
            Assert.True(LibraryKind.TryRead(kind.Key, out var back));
            Assert.Same(kind, back);
        }
        Assert.True(LibraryKind.TryRead(LibraryKind.Everything, out var all));
        Assert.Null(all);
        Assert.False(LibraryKind.TryRead("heart", out _));
        Assert.False(LibraryKind.TryRead(null, out _));
    }

    [Theory]
    [InlineData("//evil.example")]
    [InlineData("https://example.com")]
    [InlineData("/\\evil.example")]
    [InlineData("")]
    [InlineData(null)]
    public void ANonLocalBackFallsBackToTheFavorites(string? back) => Assert.Equal("/favorites", FavoriteHeartPage.Back(back));

    [Fact]
    public void ALocalBackIsKept() => Assert.Equal("/favorites/filme?sort=title", FavoriteHeartPage.Back("/favorites/filme?sort=title"));

    internal static async Task<(HttpStatusCode Status, string? Location, string Cookies, string Body)> PostAsync(WebApplication app, string path, string session, params (string Name, string Value)[] fields)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + session);
        request.Headers.Add("Origin", "http://localhost");
        request.Headers.Host = "localhost";
        request.Headers.Add(RequestChecks.Header, "1");
        request.Headers.Add("Accept-Language", "de");
        request.Content = new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));
        using var response = await client.SendAsync(request);
        return (response.StatusCode, response.Headers.Location?.ToString(), Uri.UnescapeDataString(string.Join("; ", response.Headers.TryGetValues("Set-Cookie", out var set) ? set : [])), await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TheDoorTakesATitleInAndOutAndOffersTheUndoAsAPost()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);

        var added = await PostAsync(app, "/favorites/heart/801", member, ("liked", "true"), ("back", "/favorites/filme?sort=title"));
        Assert.Equal(HttpStatusCode.SeeOther, added.Status);
        Assert.Equal("/favorites/filme?sort=title", added.Location);
        Assert.Contains("favorites.added", added.Cookies);
        Assert.Equal("1", (await db.ColumnAsync("""SELECT count(*)::text FROM "WatchlistEntries" WHERE "WorkId" = 801""")).Single());

        // a back that leaves the server falls back to the list; the removal offers the undo as a post with liked=true
        var removed = await PostAsync(app, "/favorites/heart/801", member, ("liked", "false"), ("back", "//evil.example"));
        Assert.Equal("/favorites", removed.Location);
        Assert.Contains("favorites.removed", removed.Cookies);
        Assert.Contains("/favorites/heart/801?liked=true&back=/favorites", Uri.UnescapeDataString(removed.Cookies));     // the back is escaped inside the link
        Assert.Contains("favorites.undo", removed.Cookies);
        Assert.Contains("|post", removed.Cookies);
        Assert.Equal("0", (await db.ColumnAsync("""SELECT count(*)::text FROM "WatchlistEntries" WHERE "WorkId" = 801""")).Single());

        // the undo: no form field, the query says liked=true
        var undone = await PostAsync(app, "/favorites/heart/801?liked=true&back=https%3A%2F%2Fexample.com", member);
        Assert.Equal("/favorites", undone.Location);
        Assert.Equal("1", (await db.ColumnAsync("""SELECT count(*)::text FROM "WatchlistEntries" WHERE "WorkId" = 801""")).Single());

        // the undo goes back to the list it came from
        await PostAsync(app, "/favorites/heart/801", member, ("liked", "false"));
        var back = await PostAsync(app, "/favorites/heart/801?liked=true&back=%2Ffavorites%2Ffilme%3Fsort%3Dtitle", member);
        Assert.Equal("/favorites/filme?sort=title", back.Location);
        Assert.Equal("1", (await db.ColumnAsync("""SELECT count(*)::text FROM "WatchlistEntries" WHERE "WorkId" = 801""")).Single());
        await app.StopAsync();
    }

    // the hearts of Discover, Library and Favorites are one part: the same door, the state of the person, the script that keeps the person on the page
    [Fact]
    public async Task TheHeartStandsOnEveryCardAndRowOfLibraryAndDiscoverAndKnowsItsState()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await LibraryPageTests.StartAsync(db);
        await using var owner = app;
        // the script's own post: saved, and no toast is kept for the next page
        var quiet = await PostAsync(app, "/favorites/heart/801", member, ("liked", "true"), ("back", "/library"), ("quiet", "1"));
        Assert.Equal((HttpStatusCode.SeeOther, "/library"), (quiet.Status, quiet.Location));
        Assert.DoesNotContain("favorites.added", quiet.Cookies);
        Assert.Equal("1", (await db.ColumnAsync("""SELECT count(*)::text FROM "WatchlistEntries" WHERE "WorkId" = 801""")).Single());

        foreach (var path in new[] { "/library", "/library?view=liste", "/discover", "/discover?view=liste" })
        {
            var (status, body) = await DownloadsPageTests.GetAsync(app, path, member);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Contains("heart.js", body);
            Assert.Contains("A Made-Up Film aus den Favoriten nehmen", body);
            Assert.Contains("name=\"back\" value=\"" + path + "\"", body);
            Assert.Contains("action=\"/favorites/heart/802\"", body);
            Assert.Contains("A Made-Up Series zu den Favoriten", body);
        }
        // the favourites page has no heart: a title leaves by its menu, which posts to the page itself
        foreach (var path in new[] { "/favorites", "/favorites?view=liste" })
        {
            var (_, favorites) = await DownloadsPageTests.GetAsync(app, path, member);
            Assert.Contains("A Made-Up Film", favorites);
            Assert.DoesNotContain("media-heart", favorites);
            Assert.Contains("name=\"do\" value=\"remove\"", favorites);
        }
        // the titles the pager adds have it too, and lead back to the page they are of, not to the part
        var (_, rows) = await DownloadsPageTests.GetAsync(app, "/library-rows?kind=filme", member);
        Assert.Contains("action=\"/favorites/heart/801\"", rows);
        Assert.Contains("name=\"back\" value=\"/library/filme\"", rows);
        await app.StopAsync();
    }

    [Fact]
    public async Task AnUnknownKindIsNotFoundAndTheKnownOnesOpen()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);

        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/favorites/nothing", member)).Status);
        var (status, body) = await DownloadsPageTests.GetAsync(app, "/favorites", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Noch keine Favoriten", body);
        foreach (var kind in LibraryKind.All) Assert.Equal(HttpStatusCode.OK, (await DownloadsPageTests.GetAsync(app, "/favorites/" + kind.Key, member)).Status);

        await PostAsync(app, "/favorites/heart/801", member, ("liked", "true"));
        var (_, list) = await DownloadsPageTests.GetAsync(app, "/favorites", member);
        Assert.Contains("A Made-Up Film", list);
        // an anime series is under Anime, not under Serien
        await db.ExecAsync($"""
            INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle") VALUES (802, 2, {(int)MediaSubtype.Anime}, 'An Invented Anime');
            INSERT INTO "WorkTitles" ("WorkId", "Title", "IsManual") VALUES (802, 'An Invented Anime', TRUE);
            """);
        await PostAsync(app, "/favorites/heart/802", member, ("liked", "true"));
        Assert.Contains("An Invented Anime", (await DownloadsPageTests.GetAsync(app, "/favorites/anime", member)).Body);
        Assert.DoesNotContain("An Invented Anime", (await DownloadsPageTests.GetAsync(app, "/favorites/serien", member)).Body);
        Assert.DoesNotContain("A Made-Up Film", (await DownloadsPageTests.GetAsync(app, "/favorites/anime", member)).Body);
        var (_, found) = await DownloadsPageTests.GetAsync(app, "/favorites?q=made-up", member);
        Assert.Contains("A Made-Up Film", found);
        var (_, missed) = await DownloadsPageTests.GetAsync(app, "/favorites?q=50%25_off", member);
        Assert.DoesNotContain("A Made-Up Film", missed);
        Assert.Contains("Keine Treffer", missed);
        // a page far past the end is empty, not an error of the service
        Assert.Equal(HttpStatusCode.OK, (await DownloadsPageTests.GetAsync(app, "/favorites?p=999999", member)).Status);
        var (_, none) = await DownloadsPageTests.GetAsync(app, "/favorites?progress=fertig", member);
        Assert.Contains("Keine Treffer", none);
        Assert.Contains("Filter zurücksetzen", none);
        // the filter of the library: the film has no file, so it is not among the available ones
        Assert.Contains("Verfügbar", list);
        Assert.Contains("Keine Treffer", (await DownloadsPageTests.GetAsync(app, "/favorites?have=da", member)).Body);
        await db.ExecAsync(Present);
        Assert.Contains("A Made-Up Film", (await DownloadsPageTests.GetAsync(app, "/favorites?have=da", member)).Body);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheSizeOfTheCardsIsKeptWithTheAccountAndTheMenuKeepsTheMedium()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        await PostAsync(app, "/favorites/heart/801", member, ("liked", "true"));

        await PostAsync(app, "/media-size", member, ("zoom", "73"));
        var (_, list) = await DownloadsPageTests.GetAsync(app, "/favorites/filme", member);     // a device without the cookie
        Assert.Contains("sized pt-7 po-3", list);
        // the three drafts of the medium on a phone: the key with its sheet, the row of icons, the heading
        Assert.Contains("class=\"media-place-kind\"", list);
        Assert.Contains("class=\"media-kinds\"", list);
        Assert.Contains("class=\"capsule swipe\"", (await DownloadsPageTests.GetAsync(app, "/favorites/filme?d_medium=b", member)).Body);
        Assert.Contains("class=\"media-place-head\"", (await DownloadsPageTests.GetAsync(app, "/favorites/filme?d_medium=c", member)).Body);
        // the medium stays when one changes the group: the closed heads lead to the same medium
        Assert.Contains("ng-link\" href=\"/library/filme\"", list);
        Assert.Contains("ng-link\" href=\"/discover/filme\"", list);
        await app.StopAsync();
    }

    // the next favourites come in place, as in the library; "page 1 of 3" leads to another place of the list
    [Fact]
    public async Task ALongListGoesOnInPlaceAndSaysItsPages()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        await PostAsync(app, "/favorites/heart/801", member, ("liked", "true"));
        await db.ExecAsync("""
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") SELECT 1000 + n, 1, 'Film ' || lpad(n::text, 3, '0') || '.' FROM generate_series(1, 60) AS n;
            INSERT INTO "WorkTitles" ("WorkId", "Title", "IsManual") SELECT "Id", "CanonicalTitle", TRUE FROM "Works" WHERE "Id" > 1000;
            INSERT INTO "WatchlistEntries" ("ProfileId", "WorkId") SELECT entry."ProfileId", work."Id" FROM "WatchlistEntries" AS entry, "Works" AS work WHERE work."Id" > 1000;
            """);

        var (_, first) = await DownloadsPageTests.GetAsync(app, "/favorites/filme?sort=title&per=25", member);
        Assert.Contains("Seite 1 von 3", first);
        Assert.Contains("1 bis 25 von 61", first);
        Assert.Contains("/favorites-rows?kind=filme&amp;sort=title&amp;per=25&amp;p=2", first);
        Assert.Contains("Film 024.", first);
        Assert.DoesNotContain("Film 025.", first);
        var (status, more) = await DownloadsPageTests.GetAsync(app, "/favorites-rows?kind=filme&sort=title&per=25&p=2", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Film 025.", more);
        Assert.Contains("p=3", more);
        Assert.DoesNotContain("p=4", (await DownloadsPageTests.GetAsync(app, "/favorites-rows?kind=filme&sort=title&per=25&p=3", member)).Body);
        // in the select mode the next ones have their check boxes too
        Assert.Contains("name=\"id\" value=\"1025\"", (await DownloadsPageTests.GetAsync(app, "/favorites-rows?kind=filme&sel=1&sort=title&per=25&p=2", member)).Body);
        await app.StopAsync();
    }
}
