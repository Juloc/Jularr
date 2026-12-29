using System.Net;
using Jularr.Web.Pages;
using Microsoft.AspNetCore.Builder;

namespace Jularr.Web.Tests;

public sealed class PlaylistPageTests
{
    // one made-up album with four songs; every profile gets a playlist with three of them, shared, so only ownership keeps the others out
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'Playback');
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (901, 6, 'A Made-Up Album');
        INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number", "Title") VALUES (911, 901, 5, 1, 'First Made-Up Song'), (912, 901, 5, 2, 'Second Made-Up Song'), (913, 901, 5, 3, 'Third Made-Up Song'), (914, 901, 5, 4, 'Fourth Made-Up Song');
        INSERT INTO "MusicPlaylists" ("Id", "ProfileId", "Name", "IsShared") OVERRIDING SYSTEM VALUE
            SELECT CASE WHEN p."Id" = (SELECT max("Id") FROM "Profiles") THEN 50 ELSE p."Id" END, p."Id", CASE WHEN p."Id" = (SELECT max("Id") FROM "Profiles") THEN 'My Made-Up Mix' ELSE 'Their Made-Up Mix' END, TRUE FROM "Profiles" AS p;
        INSERT INTO "MusicPlaylistSongs" ("Id", "PlaylistId", "WorkId", "WorkUnitId", "SortOrder") OVERRIDING SYSTEM VALUE
            SELECT l."Id" * 100 + u."Number", l."Id", 901, u."Id", u."Number" FROM "MusicPlaylists" AS l CROSS JOIN "WorkUnits" AS u WHERE u."Number" <= 3;
        """;

    private const string Mine = "/playlist/50";

    private static async Task<(WebApplication App, string Member, long Theirs)> StartAsync(TestDatabase db)
    {
        await JularrSchema.InstallAsync(db);
        var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        await db.ExecAsync(Seed);
        return (app, member, await NumberAsync(db, """SELECT min("Id") FROM "MusicPlaylists" """));
    }

    private static async Task<string> OrderAsync(TestDatabase db) => (await db.ColumnAsync("""SELECT string_agg("WorkUnitId"::text, ' ' ORDER BY "SortOrder", "Id") FROM "MusicPlaylistSongs" WHERE "PlaylistId" = 50"""))[0];

    private static async Task<long> NumberAsync(TestDatabase db, string sql) => long.Parse((await db.ColumnAsync("SELECT (" + sql + ")::text"))[0], System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task OnlyThePersonsOwnPlaylistHasAPageAlsoWhenAnotherOneIsShared()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member, theirs) = await StartAsync(db);
        await using var _app = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, Mine, member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("First Made-Up Song", PageContent.Of(body));
        foreach (var path in new[] { "/playlist/" + theirs, "/playlist-edit/" + theirs + "?do=rename", "/playlist-edit/" + theirs + "?do=add", "/playlist/999999" })
            Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, path, member)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.PostAsync(app, "/playlist/" + theirs, member, ("act", "remove"), ("item", (theirs * 100 + 1).ToString()))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.PostAsync(app, "/playlist-edit/" + theirs + "?do=delete", member)).Status);
        Assert.Equal(6, await NumberAsync(db, """SELECT count(*) FROM "MusicPlaylistSongs" """));

        var (_, home) = await DownloadsPageTests.GetAsync(app, MyLibraryPage.Path + "/musik", member);
        Assert.Contains("My Made-Up Mix", PageContent.Of(home));
        Assert.DoesNotContain("Their Made-Up Mix", PageContent.Of(home));
    }

    [Fact]
    public async Task AMovedSongStaysWhereItWasPutAndARemovedOneComesBackThere()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member, _) = await StartAsync(db);
        await using var _app = app;

        await DownloadsPageTests.PostAsync(app, Mine, member, ("act", "move"), ("item", "5003"), ("before", "5001"));
        Assert.Equal("913 911 912", await OrderAsync(db));
        // the last row in view names the row before it: the song goes behind that one
        await DownloadsPageTests.PostAsync(app, Mine, member, ("act", "move"), ("item", "5003"), ("after", "5001"));
        Assert.Equal("911 913 912", await OrderAsync(db));

        await DownloadsPageTests.PostAsync(app, Mine, member, ("act", "remove"), ("item", "5003"));
        Assert.Equal("911 912", await OrderAsync(db));
        var next = await NumberAsync(db, """SELECT "Id" FROM "MusicPlaylistSongs" WHERE "PlaylistId" = 50 AND "WorkUnitId" = 912""");
        await DownloadsPageTests.PostAsync(app, Mine + "?act=undo&unit=913&before=" + next, member);
        Assert.Equal("911 913 912", await OrderAsync(db));
    }

    [Fact]
    public async Task AWholeAlbumOrPlaylistGoesOnAPlaylistButNobodyElses()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member, theirs) = await StartAsync(db);
        await using var _app = app;
        const string Songs = "SELECT count(*) FROM \"MusicPlaylistSongs\" WHERE \"PlaylistId\" = 50";
        // only songs with a file go on a playlist by their album
        await db.ExecAsync("""
            INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (91, 901);
            INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (91, 901, 91);
            INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") SELECT "Id", 901, 91, "Id", 2 FROM "WorkUnits" WHERE "WorkId" = 901;
            INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (9, 'made-up', 3, '/made-up', FALSE);
            INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") OVERRIDING SYSTEM VALUE VALUES (9, 'Music', 6, 9, 'Music');
            INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt") SELECT 9, "Id" || '.flac', 4, now(), "Id", now() FROM "MediaAssets";
            SELECT setval(pg_get_serial_sequence('"MusicPlaylists"', 'Id'), 100), setval(pg_get_serial_sequence('"MusicPlaylistSongs"', 'Id'), 100000);
            """);

        await DownloadsPageTests.PostAsync(app, PlaylistAddPage.Album(901, "/"), member, ("playlist", "50"));
        Assert.Equal(4, await NumberAsync(db, Songs));
        await DownloadsPageTests.PostAsync(app, PlaylistAddPage.List(50, "/"), member, ("name", "A Made-Up Copy"));
        Assert.Equal(4, await NumberAsync(db, "SELECT count(*) FROM \"MusicPlaylistSongs\" AS s JOIN \"MusicPlaylists\" AS l ON l.\"Id\" = s.\"PlaylistId\" WHERE l.\"Name\" = 'A Made-Up Copy'"));

        var (status, _, _) = await DownloadsPageTests.PostAsync(app, PlaylistAddPage.Album(901, "/"), member, ("playlist", theirs.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.NotEqual(HttpStatusCode.SeeOther, status);
        Assert.Equal(3, await NumberAsync(db, "SELECT count(*) FROM \"MusicPlaylistSongs\" WHERE \"PlaylistId\" = " + theirs.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public async Task AnEmptyPlaylistSaysSoAndHasTheKeyThatFillsIt()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member, _) = await StartAsync(db);
        await using var _app = app;
        await db.ExecAsync("""DELETE FROM "MusicPlaylistSongs" WHERE "PlaylistId" = 50""");

        var (status, body) = await DownloadsPageTests.GetAsync(app, Mine, member);
        var page = PageContent.Of(body);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Die Playlist ist leer", page);
        Assert.Contains("href=\"/playlist-edit/50?do=add\"", page);
        Assert.DoesNotContain("value=\"play\"", page);
    }
}
