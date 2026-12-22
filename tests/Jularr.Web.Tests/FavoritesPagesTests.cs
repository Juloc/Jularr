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
        Assert.Contains("/favorites/heart/801", list);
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
        Assert.Equal(HttpStatusCode.OK, (await DownloadsPageTests.GetAsync(app, "/favorites?page=999999", member)).Status);
        var (_, none) = await DownloadsPageTests.GetAsync(app, "/favorites?progress=finished", member);
        Assert.Contains("Keine Treffer", none);
        Assert.Contains("Filter zurücksetzen", none);
        await app.StopAsync();
    }
}
