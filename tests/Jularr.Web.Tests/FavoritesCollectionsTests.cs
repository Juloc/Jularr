using System.Net;
using Jularr.Web.Pages;
using Microsoft.AspNetCore.Builder;

namespace Jularr.Web.Tests;

public sealed class FavoritesCollectionsTests
{
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'Collections');
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (801, 1, 'A Made-Up Film'), (802, 1, 'Another Invented Film'), (803, 1, 'A Third Film');
        INSERT INTO "WorkTitles" ("WorkId", "Title", "IsManual") SELECT "Id", "CanonicalTitle", TRUE FROM "Works";
        """;

    private static async Task<(TestDatabase Db, WebApplication App, string Admin, string Member)> StartAsync()
    {
        var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        return (db, app, admin, member);
    }

    private static async Task<long> CreateAsync(WebApplication app, string session, string name)
    {
        var made = await FavoritesPagesTests.PostAsync(app, "/favorites?list=new", session, ("do", "create"), ("name", name));
        Assert.Equal(HttpStatusCode.SeeOther, made.Status);
        Assert.StartsWith("/favorites?list=", made.Location);
        return long.Parse(made.Location!["/favorites?list=".Length..], System.Globalization.CultureInfo.InvariantCulture);
    }

    // the address of the toast's undo, as the cookie holds it
    private static string UndoOf(string cookies) => System.Text.RegularExpressions.Regex.Match(cookies, "/favorites/undo/[0-9a-f]{32}").Value;

    private static async Task<string> RowsAsync(TestDatabase db, string table) =>
        string.Join(",", await db.ColumnAsync($"""SELECT "WorkId"::text FROM "{table}" ORDER BY "WorkId" """));

    [Fact]
    public async Task ACollectionIsCreatedRenamedAndDeleted()
    {
        var (db, app, _, member) = await StartAsync();
        await using var disposeDb = db;
        await using var disposeApp = app;

        var (status, form) = await DownloadsPageTests.GetAsync(app, "/favorites?list=new", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Name der Sammlung", form);
        var id = await CreateAsync(app, member, "Holidays");

        var taken = await FavoritesPagesTests.PostAsync(app, "/favorites?list=new", member, ("do", "create"), ("name", "Holidays"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, taken.Status);
        Assert.Contains("Diesen Namen gibt es schon", taken.Body);
        var blank = await FavoritesPagesTests.PostAsync(app, "/favorites?list=new", member, ("do", "create"), ("name", " "));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blank.Status);

        var renamed = await FavoritesPagesTests.PostAsync(app, $"/favorites?list={id}&rename=1", member, ("do", "rename"), ("name", "Winter"), ("version", "1"));
        Assert.Equal($"/favorites?list={id}", renamed.Location);
        var old = await FavoritesPagesTests.PostAsync(app, $"/favorites?list={id}&rename=1", member, ("do", "rename"), ("name", "Spring"), ("version", "1"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, old.Status);
        var (_, page) = await DownloadsPageTests.GetAsync(app, $"/favorites?list={id}", member);
        Assert.Contains("Winter", page);
        Assert.Contains("Diese Sammlung ist leer", page);

        var (_, question) = await DownloadsPageTests.GetAsync(app, FavoriteCollectionDeletePage.Door(id), member);
        Assert.Contains("Winter", question);
        var deleted = await FavoritesPagesTests.PostAsync(app, FavoriteCollectionDeletePage.Door(id), member);
        Assert.Equal("/favorites", deleted.Location);
        Assert.Contains("favorites.collection.deleted", deleted.Cookies);
        Assert.Empty(await db.ColumnAsync("""SELECT "Id"::text FROM "Collections" """));
        await app.StopAsync();
    }

    [Fact]
    public async Task AForeignCollectionIsNotFound()
    {
        var (db, app, admin, member) = await StartAsync();
        await using var disposeDb = db;
        await using var disposeApp = app;
        var id = await CreateAsync(app, admin, "Theirs");

        foreach (var path in new[] { $"/favorites?list={id}", "/favorites?list=999999", "/favorites?list=abc", FavoriteCollectionDeletePage.Door(id) })
            Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, path, member)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await FavoritesPagesTests.PostAsync(app, $"/favorites?list={id}&rename=1", member, ("do", "rename"), ("name", "Mine"), ("version", "1"))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await FavoritesPagesTests.PostAsync(app, FavoriteCollectionDeletePage.Door(id), member)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await FavoritesPagesTests.PostAsync(app, "/favorites?sel=1", member, ("do", "add"), ("collection", id.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("id", "801"))).Status);
        Assert.Equal("Theirs", (await db.ColumnAsync("""SELECT "Name" FROM "Collections" """)).Single());
        Assert.Equal("", await RowsAsync(db, "CollectionWorks"));
        await app.StopAsync();
    }

    [Fact]
    public async Task TheTickedTitlesGoIntoACollectionAndOutAgain()
    {
        var (db, app, admin, member) = await StartAsync();
        await using var disposeDb = db;
        await using var disposeApp = app;
        foreach (var work in new[] { "801", "802", "803" }) await FavoritesPagesTests.PostAsync(app, "/favorites/heart/" + work, member, ("liked", "true"));
        var id = await CreateAsync(app, member, "Holidays");
        var target = id.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var (_, select) = await DownloadsPageTests.GetAsync(app, "/favorites?sel=1", member);
        Assert.Contains("name=\"id\" value=\"801\"", select);
        var chooser = await FavoritesPagesTests.PostAsync(app, "/favorites?sel=1", member, ("do", "set"), ("id", "801"), ("id", "802"));
        Assert.Equal(HttpStatusCode.OK, chooser.Status);
        Assert.Contains("Holidays", chooser.Body);
        Assert.Contains("name=\"id\" value=\"802\"", chooser.Body);
        Assert.DoesNotContain("name=\"id\" value=\"803\"", chooser.Body);

        var added = await FavoritesPagesTests.PostAsync(app, "/favorites?sel=1", member, ("do", "add"), ("collection", target), ("id", "801"), ("id", "802"));
        Assert.Equal("/favorites", added.Location);
        Assert.Equal("801,802", await RowsAsync(db, "CollectionWorks"));

        var (_, found) = await DownloadsPageTests.GetAsync(app, $"/favorites?list={id}&q=invented", member);
        Assert.Contains("Another Invented Film", found);
        Assert.DoesNotContain("A Made-Up Film", found);
        var (_, missed) = await DownloadsPageTests.GetAsync(app, $"/favorites?list={id}&q=third", member);
        Assert.Contains("Keine Treffer", missed);

        // the right click on a title of the favourites has the two steps, elsewhere it has none of them
        var (_, inCollection) = await DownloadsPageTests.GetAsync(app, "/title-menu/801?back=" + Uri.EscapeDataString($"/favorites?list={id}"), member);
        Assert.Contains("name=\"do\" value=\"set\"", inCollection);
        Assert.Contains("name=\"do\" value=\"remove\"", inCollection);
        var (_, inFavorites) = await DownloadsPageTests.GetAsync(app, "/title-menu/801?back=%2Ffavorites%2Ffilme", member);
        Assert.Contains("name=\"do\" value=\"set\"", inFavorites);
        Assert.DoesNotContain("name=\"do\" value=\"remove\"", inFavorites);
        var (_, elsewhere) = await DownloadsPageTests.GetAsync(app, "/title-menu/801?back=%2Flibrary", member);
        Assert.DoesNotContain("name=\"do\"", elsewhere);

        var out1 = await FavoritesPagesTests.PostAsync(app, $"/favorites?list={id}&sel=1", member, ("do", "remove"), ("id", "801"));
        Assert.Equal($"/favorites?list={id}", out1.Location);
        Assert.Equal("802", await RowsAsync(db, "CollectionWorks"));
        Assert.Equal("801,802,803", await RowsAsync(db, "WatchlistEntries"));

        // out of the collection and back again by the undo
        Assert.Contains("|post", out1.Cookies);
        var undone = await FavoritesPagesTests.PostAsync(app, UndoOf(out1.Cookies), member);
        Assert.Equal($"/favorites?list={id}", undone.Location);
        Assert.Equal("801,802", await RowsAsync(db, "CollectionWorks"));

        // several out of the favourites and back: the undo works once, and never for another person
        var several = await FavoritesPagesTests.PostAsync(app, "/favorites?sel=1", member, ("do", "remove"), ("id", "801"), ("id", "803"));
        Assert.Equal("802", await RowsAsync(db, "WatchlistEntries"));
        await FavoritesPagesTests.PostAsync(app, UndoOf(several.Cookies), admin);
        Assert.Equal("802", await RowsAsync(db, "WatchlistEntries"));
        await FavoritesPagesTests.PostAsync(app, UndoOf(several.Cookies), member);
        Assert.Equal("801,802,803", await RowsAsync(db, "WatchlistEntries"));
        await FavoritesPagesTests.PostAsync(app, "/favorites?sel=1", member, ("do", "remove"), ("id", "803"));
        var late = await FavoritesPagesTests.PostAsync(app, UndoOf(several.Cookies), member);
        Assert.Contains("favorites.undo_late", late.Cookies);
        Assert.Equal("801,802", await RowsAsync(db, "WatchlistEntries"));

        // a new collection right where the titles are put
        var made = await FavoritesPagesTests.PostAsync(app, "/favorites?sel=1", member, ("do", "add"), ("name", "Spring"), ("id", "802"));
        Assert.Contains("favorites.collection.added", made.Cookies);
        Assert.Equal("Spring", (await db.ColumnAsync("""SELECT collection."Name" FROM "Collections" AS collection JOIN "CollectionWorks" AS item ON item."CollectionId" = collection."Id" WHERE item."WorkId" = 802 AND collection."Name" <> 'Holidays'""")).Single());

        var wrong = await FavoritesPagesTests.PostAsync(app, "/favorites?sel=1", member, ("do", "remove"), ("id", "801"), ("id", "abc"));
        Assert.Equal(HttpStatusCode.BadRequest, wrong.Status);
        var many = await FavoritesPagesTests.PostAsync(app, "/favorites?sel=1", member,
            [("do", "remove"), .. Enumerable.Range(801, FavoritesPageBase.MaxSelected + 1).Select(i => ("id", i.ToString(System.Globalization.CultureInfo.InvariantCulture)))]);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, many.Status);
        Assert.Equal("801,802", await RowsAsync(db, "WatchlistEntries"));
        await app.StopAsync();
    }
}
