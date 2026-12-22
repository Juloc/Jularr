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
        // the artist stands under an album; search, order and all songs
        Assert.Contains("Die Beispielband", albums);
        var (_, searched) = await DownloadsPageTests.GetAsync(app, "/music?tab=albums&q=Erstes&sort=title", member);
        Assert.Contains("href=\"/music/albums/20\"", searched);
        Assert.DoesNotContain("href=\"/music/albums/21\"", searched);
        var (_, none) = await DownloadsPageTests.GetAsync(app, "/music?tab=albums&q=nichts", member);
        Assert.Contains("Keine Treffer", none);
        var (_, songs) = await DownloadsPageTests.GetAsync(app, "/music?tab=songs", member);
        Assert.Contains("data-listen-songs", songs);
        Assert.Contains("data-song=\"211\"", songs);
        Assert.DoesNotContain("data-song=\"202\"", songs);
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

        // the head counts albums proper: one of ours is known as one, the other as none
        await db.ExecAsync("INSERT INTO \"MusicAlbums\" (\"WorkId\", \"AlbumKindId\", \"SecondaryKindIds\") VALUES (20, 1, '{}')");
        var (status, body) = await DownloadsPageTests.GetAsync(app, "/music/artists/900", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("1 von 2 Alben bei uns", body);
        Assert.Contains("?tab=singles", body);
        Assert.DoesNotContain("?tab=live", body);
        Assert.Contains("Fehlt uns", body);
        Assert.Contains("href=\"/music/artists/900/missing/11111111-1111-1111-1111-111111111111\"", body);
        Assert.Contains("data-listen-artist=\"900\"", body);
        Assert.DoesNotContain("Eine Single", body);
        Assert.Contains("Alex Beispiel", body);
        Assert.Contains("CC BY 4.0", body);
        var (_, singles) = await DownloadsPageTests.GetAsync(app, "/music/artists/900?tab=singles", member);
        Assert.Contains("Eine Single", singles);
        Assert.DoesNotContain("Fehlt uns", singles);

        var (_, ask) = await DownloadsPageTests.GetAsync(app, "/music/artists/900/missing/11111111-1111-1111-1111-111111111111", member);
        Assert.Contains("Wünschen", ask);
        await DownloadsPageTests.PostAsync(app, "/music/artists/900/missing/11111111-1111-1111-1111-111111111111", member, ("back", "/music/artists/900"));
        Assert.Equal("Fehlt uns", (await db.ColumnAsync("SELECT work.\"CanonicalTitle\" FROM \"AcquisitionRequests\" request JOIN \"Works\" work ON work.\"Id\" = request.\"WorkId\"")).Single());
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/music/artists/900/missing/33333333-3333-3333-3333-333333333333", member)).Status);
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

    [Fact]
    public async Task ABookIsRequestedAsEbookAudiobookOrBoth()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/title/30/wish", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("value=\"ebook\" checked", body);
        Assert.Contains("value=\"audio\"", body);
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/title/20/wish", member)).Status);
        await DownloadsPageTests.PostAsync(app, "/title/30/wish", member);
        Assert.Equal("0", (await db.ColumnAsync("SELECT count(*)::text FROM \"AcquisitionRequests\"")).Single());
        await DownloadsPageTests.PostAsync(app, "/title/30/wish", member, ("want", "ebook"), ("want", "audio"));
        Assert.NotEqual("0", (await db.ColumnAsync("SELECT count(*)::text FROM \"AcquisitionRequests\"")).Single());
        await app.StopAsync();
    }

    // the member's own playlist (two songs), one another person shares and one that person keeps; one liked song
    private const string Playlists = """
        INSERT INTO "MusicPlaylists" ("Id", "ProfileId", "Name", "IsShared")
            SELECT 700, link."ProfileId", 'Abends', FALSE FROM "Accounts" account JOIN "AccountProfiles" link ON link."AccountId" = account."Id" WHERE account."Username" = 'ulrich';
        INSERT INTO "MusicPlaylists" ("Id", "ProfileId", "Name", "IsShared")
            SELECT list.id, link."ProfileId", list.name, list.shared FROM "Accounts" account JOIN "AccountProfiles" link ON link."AccountId" = account."Id",
            (VALUES (701, 'Von nebenan', TRUE), (702, 'Nur für sich', FALSE)) AS list(id, name, shared) WHERE account."Username" <> 'ulrich';
        INSERT INTO "MusicPlaylistSongs" ("Id", "PlaylistId", "WorkId", "WorkUnitId", "SortOrder") VALUES (801, 700, 20, 201, 1), (802, 700, 21, 211, 2), (803, 701, 20, 201, 1);
        INSERT INTO "MusicLikes" ("ProfileId", "WorkId", "WorkUnitId")
            SELECT link."ProfileId", 21, 211 FROM "Accounts" account JOIN "AccountProfiles" link ON link."AccountId" = account."Id" WHERE account."Username" = 'ulrich';
        """;

    [Fact]
    public async Task PlaylistsAreTheOwnersToChangeAndSharedOnesAreOnlyHeard()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;
        await db.ExecAsync(Playlists);

        var (_, list) = await DownloadsPageTests.GetAsync(app, "/music?tab=playlists", member);
        Assert.Contains("href=\"/music/liked\"", list);
        Assert.Contains("Abends", list);
        Assert.Contains("Von nebenan", list);
        Assert.DoesNotContain("Nur für sich", list);

        var (_, liked) = await DownloadsPageTests.GetAsync(app, "/music/liked", member);
        Assert.Contains("data-song=\"211\"", liked);
        Assert.DoesNotContain("data-song=\"201\"", liked);

        var (status, own) = await DownloadsPageTests.GetAsync(app, "/music/playlists/700", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-listen-playlist=\"700\"", own);
        Assert.Contains("href=\"/music/playlists/700/delete\"", own);
        var (_, shared) = await DownloadsPageTests.GetAsync(app, "/music/playlists/701?edit=1", member);
        Assert.Contains("Von nebenan", shared);
        Assert.DoesNotContain("/music/playlists/701/delete", shared);
        Assert.DoesNotContain("name=\"op\"", shared);
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/music/playlists/702", member)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await DownloadsPageTests.GetAsync(app, "/music/playlists/701/delete", member)).Status);
        var (forbidden, _, _) = await DownloadsPageTests.PostAsync(app, "/music/playlists/701", member, ("item", "803"), ("op", "remove"));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden);

        // move the second song up, then take it out; rename and share; delete
        await DownloadsPageTests.PostAsync(app, "/music/playlists/700", member, ("item", "802"), ("op", "up"));
        Assert.Equal("802,801", (await db.ColumnAsync("SELECT string_agg(\"Id\"::text, ',' ORDER BY \"SortOrder\", \"Id\") FROM \"MusicPlaylistSongs\" WHERE \"PlaylistId\" = 700")).Single());
        await DownloadsPageTests.PostAsync(app, "/music/playlists/700", member, ("item", "802"), ("op", "remove"));
        Assert.Equal("1", (await db.ColumnAsync("SELECT count(*)::text FROM \"MusicPlaylistSongs\" WHERE \"PlaylistId\" = 700")).Single());
        var version = (await db.ColumnAsync("SELECT \"Version\"::text FROM \"MusicPlaylists\" WHERE \"Id\" = 700")).Single();
        await DownloadsPageTests.PostAsync(app, "/music/playlists/700/edit", member, ("version", version), ("name", "Morgens"), ("shared", "on"));
        Assert.Equal("Morgens True", (await db.ColumnAsync("SELECT \"Name\" || ' ' || initcap(\"IsShared\"::text) FROM \"MusicPlaylists\" WHERE \"Id\" = 700")).Single());
        await DownloadsPageTests.PostAsync(app, "/music/playlists/700/delete", member);
        Assert.Equal("0", (await db.ColumnAsync("SELECT count(*)::text FROM \"MusicPlaylists\" WHERE \"Id\" = 700")).Single());
        await app.StopAsync();
    }

    [Fact]
    public async Task TheAudiobooksShowWhatWasStartedWhatIsNewAndTheNarrators()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;

        var (_, empty) = await DownloadsPageTests.GetAsync(app, "/audiobooks", member);
        Assert.Contains("Noch keine Hörbücher", empty);

        await db.ExecAsync("""
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (31, 3, 'Das Hörbeispiel');
            INSERT INTO "LibraryRoots" ("Name", "MediaTypeId", "StorageMountId", "RelativePath") SELECT 'Books', 3, "Id", 'Books' FROM "StorageMounts";
            INSERT INTO "WorkEditions" ("Id", "WorkId", "EditionFormatId") VALUES (31, 31, 3);
            INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (31, 31, 31);
            INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (431, 31, 31, 2);
            INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "DurationMs", "MediaAssetId", "PartNumber")
                SELECT "Id", 'c.mp3', 5, now(), now(), 600000, 431, 1 FROM "LibraryRoots" WHERE "Name" = 'Books';
            INSERT INTO "People" ("Id", "Name") VALUES (910, 'Sam Sprecher');
            INSERT INTO "WorkPeople" ("WorkId", "WorkEditionId", "PersonId", "PersonRoleId", "Position") VALUES (31, 31, 910, 11, 1);
            INSERT INTO "ListeningProgress" ("ProfileId", "WorkId", "WorkEditionId", "PositionMs")
                SELECT link."ProfileId", 31, 31, 300000 FROM "Accounts" account JOIN "AccountProfiles" link ON link."AccountId" = account."Id" WHERE account."Username" = 'ulrich';
            """);
        var (_, start) = await DownloadsPageTests.GetAsync(app, "/audiobooks", member);
        Assert.Contains("Weiterhören", start);
        Assert.Contains("noch 5 Min.", start);
        Assert.Contains("data-listen=\"431\"", start);
        Assert.Contains("href=\"/audiobooks/431\"", start);
        var (_, narrators) = await DownloadsPageTests.GetAsync(app, "/audiobooks?tab=narrators", member);
        Assert.Contains("href=\"/audiobooks?narrator=910\"", narrators);
        var (_, his) = await DownloadsPageTests.GetAsync(app, "/audiobooks?narrator=910", member);
        Assert.Contains("Sam Sprecher</h2>", his);
        var (_, plays) = await DownloadsPageTests.GetAsync(app, "/audiobooks?tab=plays", member);
        Assert.DoesNotContain("Das Hörbeispiel", plays);

        await db.ExecAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'Playback'");
        var (_, off) = await DownloadsPageTests.GetAsync(app, "/audiobooks", member);
        Assert.Contains("Hörbücher sind aus", off);
        Assert.DoesNotContain("Das Hörbeispiel", off);
        await app.StopAsync();
    }
}
