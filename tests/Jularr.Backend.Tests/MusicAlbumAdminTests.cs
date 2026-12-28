using System.Net;
using System.Net.Http.Json;
using System.Text;
using Jularr.Backend.Data.Admin.Music.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Integrations.Logic.MusicBrainz;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class MusicAlbumAdminTests
    {
        private const string Group = "0f1e2d3c-4b5a-6978-8a9b-0c1d2e3f4a5b";
        private const string Edition = "bbbbbbbb-0000-0000-0000-000000000002";
        private const string Recording = "cccccccc-0000-0000-0000-000000000001";
        private const string Albums = "/api/v1/admin/music/albums/10";

        [TestMethod]
        public async Task Editions_AreListed_AndAnotherOne_KeepsWhatHangsOnTheSongs()
        {
            var musicBrainz = new FakeReleases();
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage.Path, musicBrainz);

            // A provider failure is an error, never an empty list.
            musicBrainz.Fails = true;
            using var failed = await host.SendAsync(HttpMethod.Get, Albums + "/editions");
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, failed.StatusCode, await failed.Content.ReadAsStringAsync());
            musicBrainz.Fails = false;

            using var listed = await host.SendAsync(HttpMethod.Get, Albums + "/editions");
            Assert.AreEqual(HttpStatusCode.OK, listed.StatusCode, await listed.Content.ReadAsStringAsync());
            var edition = (await listed.Content.ReadFromJsonAsync<BaseDataList<MusicAlbumEditionV1>>())!.Single();
            // Files 1 and 2 fit by their number, "Five" by its name; this edition has no third song on the first disc.
            Assert.AreEqual((Edition, "2x CD", "JP", (int?)2004, 4, 3, false),
                (edition.ReleaseId, edition.Format, edition.Country, edition.Year, edition.SongCount, edition.FittingFiles, edition.IsChosen));

            // A like on a song without file, a playlist entry, a play and a queue hang on the songs; song 105 has nothing.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "MusicLikes" ("ProfileId", "WorkId", "WorkUnitId") SELECT "Id", 10, 104 FROM "Profiles" LIMIT 1;
                INSERT INTO "MusicPlaylists" ("Id", "ProfileId", "Name") OVERRIDING SYSTEM VALUE SELECT 1, "Id", 'Mine' FROM "Profiles" LIMIT 1;
                INSERT INTO "MusicPlaylistSongs" ("PlaylistId", "WorkId", "WorkUnitId", "SortOrder") VALUES (1, 10, 102, 0);
                INSERT INTO "MusicPlays" ("ProfileId", "WorkId", "WorkUnitId", "SourceId") SELECT "Id", 10, 103, 1 FROM "Profiles" LIMIT 1;
                """);
            using var queued = await host.SendAsync(HttpMethod.Put, "/api/v1/music/queue", new StartPlayQueueDataV1(10));
            Assert.AreEqual(HttpStatusCode.OK, queued.StatusCode, await queued.Content.ReadAsStringAsync());

            using var foreign = await host.SendAsync(HttpMethod.Put, Albums + "/edition", new ChangeMusicEditionDataV1(FakeReleases.OtherGroups));
            Assert.AreEqual(HttpStatusCode.BadRequest, foreign.StatusCode, await foreign.Content.ReadAsStringAsync());

            using var changed = await host.SendAsync(HttpMethod.Put, Albums + "/edition", new ChangeMusicEditionDataV1(Edition));
            Assert.AreEqual(HttpStatusCode.OK, changed.StatusCode, await changed.Content.ReadAsStringAsync());
            var result = (await changed.Content.ReadFromJsonAsync<MusicEditionChangeV1>())!;
            Assert.AreEqual((1, 104L, 1), (result.RemovedSongCount, result.KeptSongs.Single().WorkUnitId, result.BoundFileCount));
            Assert.AreEqual(Edition, result.Album.ReleaseId);
            // Two (by title), One (by recording), a new song, Three, and behind the edition the liked one.
            await AssertSongsAsync(host, "1:102:Two,2:101:Uno,3:new:Five,4:103:Three,1001:104:Four");
            Assert.AreEqual(false, result.Album.Songs.Single(song => song.WorkUnitId == 104).IsInEdition);
            Assert.AreEqual("Five.mp3", result.Album.Songs.Single(song => song.Title == "Five").File!.Name);
            Assert.AreEqual("1.mp3", result.Album.Songs.Single(song => song.WorkUnitId == 101).File!.Name);
            Assert.AreEqual("104 102 103 101 102 103", await host.ScalarAsync("""
                SELECT (SELECT string_agg("WorkUnitId"::text, ' ') FROM "MusicLikes") || ' ' || (SELECT string_agg("WorkUnitId"::text, ' ') FROM "MusicPlaylistSongs") || ' '
                    || (SELECT string_agg("WorkUnitId"::text, ' ') FROM "MusicPlays") || ' ' || (SELECT string_agg("WorkUnitId"::text, ' ' ORDER BY "SortOrder") FROM "PlayQueueItems")
                """));

            // Who listens does not see the kept song as a gap of the album.
            using var heard = await host.SendAsync(HttpMethod.Get, "/api/v1/music/albums/10/songs");
            Assert.AreEqual(HttpStatusCode.OK, heard.StatusCode, await heard.Content.ReadAsStringAsync());
            var titles = (await heard.Content.ReadFromJsonAsync<BaseDataList<SongV1>>())!.Select(song => song.Title).ToArray();
            Assert.AreEqual(4, titles.Length);
            CollectionAssert.DoesNotContain(titles, "Four");

            // A refresh reads the chosen edition again and takes no kept song.
            using var refreshed = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/10/metadata");
            Assert.AreEqual(HttpStatusCode.OK, refreshed.StatusCode, await refreshed.Content.ReadAsStringAsync());
            await AssertSongsAsync(host, "1:102:Two,2:101:Uno,3:new:Five,4:103:Three,1001:104:Four");
        }

        [TestMethod]
        public async Task SongFile_IsPutByHand_TheOldOneStaysLoose_AndForeignIdsAreRefused()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage.Path, new FakeReleases());

            // A lossless file of song One is better than the one there; "Five" fits a song without file.
            await host.Fixture.RunSqlAsync("""
                UPDATE "WorkUnits" SET "Title" = 'Five' WHERE "Id" = 105;
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (11, 10, 1);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (11, 10, 11, 2);
                """);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId")
                SELECT "LibraryRootId", '01 One.flac', 5, now(), now(), 11 FROM "StoredFiles" WHERE "MediaAssetId" = 1
                """);

            var album = await ReadAsync(host);
            Assert.AreEqual((5, 3, 5), (album.SongCount, album.PresentCount, (int)(album.SizeBytes / 5)));
            Assert.AreEqual("01 One.flac:101:True Five.mp3:105:False",
                string.Join(' ', album.LooseFiles.Select(entry => entry.File.Name + ":" + entry.BestWorkUnitId + ":" + entry.IsBetter)));
            var loose = album.LooseFiles[1];

            var first = album.Songs.Single(song => song.WorkUnitId == 101).File!.StoredFileId;
            using var put = await host.SendAsync(HttpMethod.Put, Albums + "/songs/104/file", new SetMusicSongFileDataV1(loose.File.StoredFileId));
            Assert.AreEqual(HttpStatusCode.OK, put.StatusCode, await put.Content.ReadAsStringAsync());
            using var again = await host.SendAsync(HttpMethod.Put, Albums + "/songs/104/file", new SetMusicSongFileDataV1(first));
            Assert.AreEqual(HttpStatusCode.OK, again.StatusCode, await again.Content.ReadAsStringAsync());
            album = (await again.Content.ReadFromJsonAsync<MusicAlbumAdminV1>())!;
            Assert.AreEqual(first, album.Songs.Single(song => song.WorkUnitId == 104).File!.StoredFileId);
            Assert.IsNull(album.Songs.Single(song => song.WorkUnitId == 101).File);
            Assert.AreEqual("01 One.flac Five.mp3", string.Join(' ', album.LooseFiles.Select(entry => entry.File.Name)));

            using var removed = await host.SendAsync(HttpMethod.Delete, Albums + "/songs/104/file");
            Assert.AreEqual(HttpStatusCode.OK, removed.StatusCode, await removed.Content.ReadAsStringAsync());
            Assert.AreEqual(3, (await ReadAsync(host)).LooseFiles.Count);
            Assert.AreEqual(5L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" AS file JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId" WHERE asset."WorkId" = 10"""));

            // Song 201 and file 5.mp3 of album 20 are another album's; 101 is not of album 20.
            var other = (long)(await host.ScalarAsync("""SELECT file."Id" FROM "StoredFiles" AS file JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId" WHERE asset."WorkId" = 20"""))!;
            using var foreignFile = await host.SendAsync(HttpMethod.Put, Albums + "/songs/101/file", new SetMusicSongFileDataV1(other));
            Assert.AreEqual(HttpStatusCode.BadRequest, foreignFile.StatusCode);
            using var foreignSong = await host.SendAsync(HttpMethod.Put, Albums + "/songs/201/file", new SetMusicSongFileDataV1(first));
            Assert.AreEqual(HttpStatusCode.NotFound, foreignSong.StatusCode);
            using var film = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/music/albums/40");
            Assert.AreEqual(HttpStatusCode.NotFound, film.StatusCode);
        }

        [TestMethod]
        public async Task Refresh_OfAnEditionMusicBrainzNoLongerHas_TakesTheEarliestOne()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage.Path, new FakeReleases());
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "MusicAlbums" ("WorkId", "ReleaseId") VALUES (10, 'dddddddd-0000-0000-0000-000000000009');
                INSERT INTO "MusicLikes" ("ProfileId", "WorkId", "WorkUnitId") SELECT "Id", 10, 104 FROM "Profiles" LIMIT 1;
                """);

            using var refreshed = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/10/metadata");
            Assert.AreEqual(HttpStatusCode.OK, refreshed.StatusCode, await refreshed.Content.ReadAsStringAsync());
            Assert.AreEqual(Edition, await host.ScalarAsync("""SELECT "ReleaseId" FROM "MusicAlbums" WHERE "WorkId" = 10"""));
            await AssertSongsAsync(host, "1:102:Two,2:101:Uno,3:new:Five,4:103:Three,1001:104:Four");
        }

        private static async Task<MusicAlbumAdminV1> ReadAsync(Host host)
        {
            using var response = await host.SendAsync(HttpMethod.Get, Albums);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<MusicAlbumAdminV1>())!;
        }

        private static async Task AssertSongsAsync(Host host, string expected) => Assert.AreEqual(expected, await host.ScalarAsync("""
            SELECT string_agg("Number"::integer || ':' || CASE WHEN "Id" IN (101, 102, 103, 104, 105) THEN "Id"::text ELSE 'new' END || ':' || "Title", ',' ORDER BY "Number")
            FROM "WorkUnits" WHERE "WorkId" = 10
            """));

        // The queue tests' albums, album 10 with a fifth song (nothing hangs on it) and a loose file, and its MusicBrainz id.
        private static async Task<Host> CreateAsync(string storagePath, FakeReleases musicBrainz)
        {
            var host = await MusicQueueTests.CreateAsync(storagePath, services => services.AddHttpClient<MusicBrainzClient>().ConfigurePrimaryHttpMessageHandler(() => musicBrainz));
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (10, 'musicbrainz', '{Group}');
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number", "Title", "DiscNumber") VALUES (105, 10, 5, 5, 'Six', 1);
                UPDATE "WorkUnits" SET "RecordingId" = '{Recording}' WHERE "Id" = 101;
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (9, 10, 1, 2);
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId")
                SELECT "LibraryRootId", 'Five.mp3', 5, now(), now(), 9 FROM "StoredFiles" WHERE "MediaAssetId" = 1;
                -- What the app adds must not meet the ids given above.
                ALTER TABLE "WorkEditions" ALTER COLUMN "Id" RESTART WITH 1000;
                ALTER TABLE "WorkVersions" ALTER COLUMN "Id" RESTART WITH 1000;
                ALTER TABLE "MediaAssets" ALTER COLUMN "Id" RESTART WITH 1000;
                ALTER TABLE "WorkUnits" ALTER COLUMN "Id" RESTART WITH 1000;
                """);
            return host;
        }

        private sealed class FakeReleases : HttpMessageHandler
        {
            public const string OtherGroups = "eeeeeeee-0000-0000-0000-000000000005";

            public bool Fails { get; set; }

            private static readonly string Media = $$"""
                [{"position":1,"format":"CD","tracks":[{"title":"Two"},{"title":"Uno","recording":{"id":"{{Recording}}"} } ] },
                 {"position":2,"format":"CD","tracks":[{"title":"Five"},{"title":"Three"}]}]
                """;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var path = request.RequestUri!.AbsolutePath;
                var group = $$"""{"id":"{{Group}}","title":"Album","artist-credit":[{"name":"Band"}]}""";
                var json = Fails ? null
                    : path == "/ws/2/release-group/" + Group ? group
                    : path == "/ws/2/release" ? $$"""{"release-count":1,"releases":[{"id":"{{Edition}}","title":"Album","date":"2004-03-01","country":"JP","media":{{Media}}}]}"""
                    : path == "/ws/2/release/" + Edition ? $$"""{"id":"{{Edition}}","release-group":{"id":"{{Group}}"},"media":{{Media}}}"""
                    : path == "/ws/2/release/" + OtherGroups ? """{"release-group":{"id":"eeeeeeee-0000-0000-0000-000000000005"},"media":[]}"""
                    : null;
                return Task.FromResult(json is null ? new HttpResponseMessage(Fails ? HttpStatusCode.InternalServerError : HttpStatusCode.NotFound)
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            }
        }
    }
}
