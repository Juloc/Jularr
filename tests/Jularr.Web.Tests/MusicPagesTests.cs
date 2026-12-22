using System.Net;
using Microsoft.AspNetCore.Builder;

namespace Jularr.Web.Tests;

/// <summary>The music pages: the start with its tabs, one artist and one album; what a stranger, an unknown id, another medium and a module that is off get.</summary>
public sealed class MusicPagesTests
{
    private static async Task<(WebApplication App, string Member)> StartAsync(TestDatabase db)
    {
        await JularrSchema.InstallAsync(db);
        var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        await db.ExecAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = TRUE WHERE \"Key\" IN ('Library', 'Playback')");
        // two made-up artists: one with two albums of two songs (the second song of the first without a file) and releases the library lacks; a book, to be refused
        await db.ExecAsync("""
            INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('test', 3, '/tmp/none', FALSE);
            INSERT INTO "LibraryRoots" ("Name", "MediaTypeId", "StorageMountId", "RelativePath") SELECT 'Music', 6, "Id", 'Music' FROM "StorageMounts";
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES
                (20, 6, 'Erstes Beispielalbum', 2003), (21, 6, 'Ein Album mit einem sehr langen Namen, der in keine Zeile passt und darum gekürzt wird', 2001), (30, 3, 'Ein Buch', NULL);
            INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (20, 20), (21, 21);
            INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (20, 20, 20), (21, 21, 21);
            INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number", "Title", "DiscNumber") VALUES (201, 20, 5, 1, 'Anfang', 1), (202, 20, 5, 2, 'Ohne Datei', 1), (211, 21, 5, 1, 'Anders', 1);
            INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (401, 20, 20, 201, 2), (411, 21, 21, 211, 2);
            INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "DurationMs", "MediaAssetId")
                SELECT "Id", file.path, 5, now(), now(), 65000, file.asset FROM "LibraryRoots", (VALUES ('a.m4a', 401), ('b.m4a', 411)) AS file(path, asset);
            INSERT INTO "People" ("Id", "Name") VALUES (900, 'Die Beispielband'), (901, 'Zweite Person');
            INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (20, 900, 9, 1), (21, 900, 9, 1);
            INSERT INTO "MusicArtists" ("PersonId", "ArtistKindId", "PictureSourceUrl", "PicturePageUrl", "PictureAuthor", "PictureLicense", "PictureLicenseUrl")
                VALUES (900, 2, 'https://upload.wikimedia.org/x.jpg', 'https://commons.wikimedia.org/wiki/File:x.jpg', 'Alex Beispiel', 'CC BY 4.0', 'https://creativecommons.org/licenses/by/4.0/');
            INSERT INTO "MusicArtistReleases" ("PersonId", "ReleaseGroupId", "Title", "AlbumKindId", "SecondaryKindIds", "FirstReleaseDate") VALUES
                (900, '11111111-1111-1111-1111-111111111111', 'Fehlt uns', 1, '{}', '2007-05-01'), (900, '22222222-2222-2222-2222-222222222222', 'Eine Single', 3, '{}', '2008');
            """);
        return (app, member);
    }

    [Fact]
    public async Task TheStartShowsNewAlbumsAndArtistsAndTheTabsListAll()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/music", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Neu bei uns", body);
        Assert.Contains("href=\"/music/albums/20\"", body);
        Assert.Contains("href=\"/music/artists/900\"", body);
        // nothing was played yet, so nothing is "recently played"
        Assert.DoesNotContain("Zuletzt gehört", body);
        Assert.DoesNotContain(" style=\"", body);

        var (_, albums) = await DownloadsPageTests.GetAsync(app, "/music?tab=albums", member);
        Assert.Contains("Erstes Beispielalbum", albums);
        Assert.DoesNotContain("href=\"/music/artists/900\"", albums);
        var (_, artists) = await DownloadsPageTests.GetAsync(app, "/music?tab=artists", member);
        Assert.Contains("Die Beispielband", artists);
        // a person without an album is no artist of this library
        Assert.DoesNotContain("Zweite Person", artists);
        var (_, past) = await DownloadsPageTests.GetAsync(app, "/music?tab=albums&p=9", member);
        Assert.Contains("Hier ist nichts mehr", past);
        await app.StopAsync();
    }

    [Fact]
    public async Task AnArtistShowsOurAlbumsAndWhatIsMissingByKind()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/music/artists/900", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("2 von 4 Alben bei uns", body);
        Assert.Contains("?tab=singles", body);
        Assert.DoesNotContain("?tab=live", body);
        Assert.Contains("Fehlt uns", body);
        Assert.Contains("/?type=music&amp;q=Fehlt%20uns", body);
        Assert.DoesNotContain("Eine Single", body);
        Assert.Contains("Alex Beispiel", body);
        Assert.Contains("CC BY 4.0", body);
        var (_, singles) = await DownloadsPageTests.GetAsync(app, "/music/artists/900?tab=singles", member);
        Assert.Contains("Eine Single", singles);
        Assert.DoesNotContain("Fehlt uns", singles);

        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/music/artists/901", member)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/music/artists/nonsense", member)).Status);
        await app.StopAsync();
    }

    [Fact]
    public async Task AnAlbumShowsItsSongsAndRefusesWhatIsNone()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/music/albums/20", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-song=\"201\"", body);
        Assert.Contains("Datei fehlt", body);
        Assert.Contains("Mehr von Die Beispielband", body);
        Assert.Contains("href=\"/music\"", body);

        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/music/albums/999", member)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/music/albums/30", member)).Status);
        await app.StopAsync();
    }

    [Fact]
    public async Task WithoutRightOrModuleNothingOfTheMusicIsShown()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;

        foreach (var path in new[] { "/music", "/music/artists/900", "/music/albums/20" })
        {
            Assert.NotEqual(HttpStatusCode.OK, (await DownloadsPageTests.GetAsync(app, path, "no-such-token")).Status);
        }

        await db.ExecAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'Library'");
        foreach (var path in new[] { "/music", "/music/artists/900", "/music/albums/20" })
        {
            var (status, body) = await DownloadsPageTests.GetAsync(app, path, member);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Contains("Musik ist aus", body);
            Assert.DoesNotContain("Beispielalbum", body);
        }
        await app.StopAsync();
    }
}
