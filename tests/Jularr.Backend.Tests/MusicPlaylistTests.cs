using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Music.V1;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class MusicPlaylistTests
    {
        [TestMethod]
        public async Task Likes_AreListedLatestFirst_MarkEverySong_AndCanBePlayed()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await MusicQueueTests.CreateAsync(storage.Path);
            foreach (var song in new[] { 102, 104, 201, 102 })
            {
                await SendAsync(host, HttpMethod.Put, $"/songs/{song}/like");
                await host.Fixture.RunSqlAsync($"""UPDATE "MusicLikes" SET "LikedAt" = "LikedAt" - make_interval(mins => {(song == 201 ? 0 : 1)}) WHERE "WorkUnitId" = {song}""");
            }

            using var unknown = await host.SendAsync(HttpMethod.Put, "/api/v1/music/songs/501/like");
            Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);

            var liked = await ReadAsync<PageResult<SongV1>>(host, "/liked");
            Assert.AreEqual("201 104 102", string.Join(' ', liked.Items.Select(song => song.WorkUnitId)));
            Assert.IsTrue(liked.Items.All(song => song.IsLiked));
            Assert.AreEqual(104L, (await ReadAsync<PageResult<SongV1>>(host, "/liked?page=2&pageSize=1")).Items.Single().WorkUnitId);
            var album = await ReadAsync<BaseDataList<SongV1>>(host, "/albums/10/songs");
            Assert.AreEqual("101:False 102:True 103:False 104:True", string.Join(' ', album.Select(song => song.WorkUnitId + ":" + song.IsLiked)));

            // Only songs with a file play.
            await SendAsync(host, HttpMethod.Put, "/queue", new StartPlayQueueDataV1(liked: true));
            var queue = await ReadAsync<PlayQueueV1>(host, "/queue");
            Assert.AreEqual("201 102", string.Join(' ', queue.Items.Select(item => item.Song.WorkUnitId)));
            Assert.IsTrue(queue.Items[0].Song.IsLiked);
            Assert.AreEqual(3L, await host.ScalarAsync("""SELECT DISTINCT "SourceId"::bigint FROM "PlayQueueItems" """));
            using var both = await host.SendAsync(HttpMethod.Put, "/api/v1/music/queue", new StartPlayQueueDataV1(10, liked: true));
            Assert.AreEqual(HttpStatusCode.BadRequest, both.StatusCode);

            await SendAsync(host, HttpMethod.Delete, "/songs/102/like");
            Assert.AreEqual(2, (await ReadAsync<PageResult<SongV1>>(host, "/liked")).Items.Count);

            // More liked songs than a queue holds: it takes a stretch with the start song.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") SELECT 1000 + n, 10, 5, 10 + n FROM generate_series(1, 2005) AS n;
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") SELECT 1000 + n, 10, 1, 1000 + n, 2 FROM generate_series(1, 2005) AS n;
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId")
                SELECT "LibraryRootId", 'many-' || n, 5, now(), now(), 1000 + n FROM "StoredFiles", generate_series(1, 2005) AS n WHERE "MediaAssetId" = 1;
                INSERT INTO "MusicLikes" ("ProfileId", "WorkId", "WorkUnitId", "LikedAt") SELECT "Id", 10, 1000 + n, now() - make_interval(hours => n) FROM "Profiles", generate_series(1, 2005) AS n;
                """);
            await SendAsync(host, HttpMethod.Put, "/queue", new StartPlayQueueDataV1(liked: true, startWorkUnitId: 3005));
            queue = await ReadAsync<PlayQueueV1>(host, "/queue");
            Assert.AreEqual((2000, 3005L), (queue.Items.Count, queue.Items.Single(item => item.ItemId == queue.CurrentItemId).Song.WorkUnitId));
        }

        [TestMethod]
        public async Task Playlist_IsCreatedFilledOrderedRenamedPlayedAndDeleted()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await MusicQueueTests.CreateAsync(storage.Path);
            var id = await CreateAsync(host, " Road ");

            Assert.AreEqual(3, (await AddAsync(host, id, new AddPlaylistSongsDataV1(10))).Added);
            var again = await AddAsync(host, id, new AddPlaylistSongsDataV1(workUnitIds: [201, 101, 104, 201]));
            Assert.AreEqual((2, 3L), (again.Added, again.Version));
            Assert.AreEqual((0, 3L), ((await AddAsync(host, id, new AddPlaylistSongsDataV1(workUnitIds: [101]))).Added, 3L));

            var detail = await ReadAsync<PlaylistDetailV1>(host, "/playlists/" + id);
            Assert.AreEqual("101 102 103 201 104", Songs(detail));
            var summary = detail.Playlist;
            Assert.AreEqual(("Road", false, true, 5, 400_000L), (summary.Name, summary.IsShared, summary.IsOwn, summary.SongCount, summary.DurationMs));
            Assert.AreEqual("https://example.com/cover.jpg", summary.CoverUrls.Single());

            await SendAsync(host, HttpMethod.Put, $"/playlists/{id}/songs/{detail.Items[3].ItemId}", new MovePlayQueueItemDataV1(detail.Items[0].ItemId));
            await SendAsync(host, HttpMethod.Delete, $"/playlists/{id}/songs/{detail.Items[1].ItemId}");
            detail = await ReadAsync<PlaylistDetailV1>(host, "/playlists/" + id);
            Assert.AreEqual("201 101 103 104", Songs(detail));

            using var stale = await host.SendAsync(HttpMethod.Put, "/api/v1/music/playlists/" + id, new UpdatePlaylistDataV1("Trip", true, 1));
            Assert.AreEqual(HttpStatusCode.BadRequest, stale.StatusCode);
            StringAssert.Contains(await stale.Content.ReadAsStringAsync(), "outdated_version");
            await SendAsync(host, HttpMethod.Put, "/playlists/" + id, new UpdatePlaylistDataV1("Trip", true, detail.Playlist.Version));
            var listed = (await ReadAsync<PageResult<PlaylistV1>>(host, "/playlists")).Items.Single();
            Assert.AreEqual(("Trip", true, 4), (listed.Name, listed.IsShared, listed.SongCount));

            await SendAsync(host, HttpMethod.Put, "/queue", new StartPlayQueueDataV1(playlistId: id, startWorkUnitId: 103));
            var queue = await ReadAsync<PlayQueueV1>(host, "/queue");
            Assert.AreEqual("201 101 103", string.Join(' ', queue.Items.Select(item => item.Song.WorkUnitId)));
            Assert.AreEqual(queue.Items[2].ItemId, queue.CurrentItemId);

            await SendAsync(host, HttpMethod.Delete, "/playlists/" + id);
            Assert.AreEqual(0, (await ReadAsync<PageResult<PlaylistV1>>(host, "/playlists")).Items.Count);
            Assert.AreEqual(0L, await host.ScalarAsync("""SELECT count(*) FROM "MusicPlaylistSongs" """));
        }

        [TestMethod]
        public async Task ForeignPlaylists_AreHiddenUntilShared_AndOnlyTheOwnerChangesThem()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await MusicQueueTests.CreateAsync(storage.Path);
            var theirs = await CreateAsync(host, "Theirs");
            await AddAsync(host, theirs, new AddPlaylistSongsDataV1(workUnitIds: [101, 201]));
            await host.Fixture.RunSqlAsync($"""
                BEGIN;
                INSERT INTO "Profiles" ("Id", "OwnerAccountId", "DisplayName", "UiLocaleId") SELECT 900, 41, 'Other', "UiLocaleId" FROM "Profiles" LIMIT 1;
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (41, 900);
                COMMIT;
                UPDATE "MusicPlaylists" SET "ProfileId" = 900;
                """);
            var mine = await CreateAsync(host, "Zebra");

            Assert.AreEqual(mine, (await ReadAsync<PageResult<PlaylistV1>>(host, "/playlists")).Items.Single().Id);
            foreach (var (method, path, data) in Changes(theirs).Append((HttpMethod.Get, $"/playlists/{theirs}", null)))
            {
                using var hidden = await host.SendAsync(method, "/api/v1/music" + path, data);
                Assert.AreEqual(HttpStatusCode.NotFound, hidden.StatusCode, method + " " + path);
            }

            using var unplayable = await host.SendAsync(HttpMethod.Put, "/api/v1/music/queue", new StartPlayQueueDataV1(playlistId: theirs));
            Assert.AreEqual(HttpStatusCode.NotFound, unplayable.StatusCode);

            await host.Fixture.RunSqlAsync($"""UPDATE "MusicPlaylists" SET "IsShared" = TRUE WHERE "Id" = {theirs}""");
            var list = (await ReadAsync<PageResult<PlaylistV1>>(host, "/playlists")).Items;
            Assert.AreEqual($"{mine}:True {theirs}:False", string.Join(' ', list.Select(item => item.Id + ":" + item.IsOwn)));
            Assert.AreEqual("Other", list[1].OwnerName);
            foreach (var (method, path, data) in Changes(theirs))
            {
                using var refused = await host.SendAsync(method, "/api/v1/music" + path, data);
                Assert.AreEqual(HttpStatusCode.Forbidden, refused.StatusCode, method + " " + path);
            }

            // An album the reader's library does not show is left out.
            await host.Fixture.RunSqlAsync($"""
                UPDATE "Works" SET "MediaTypeId" = {(int)MediaType.Movie} WHERE "Id" = 20;
                INSERT INTO "ProfileMediaRules" ("ProfileId", "MediaTypeId", "IsBlocked") SELECT "Id", {(int)MediaType.Movie}, TRUE FROM "Profiles" WHERE "Id" <> 900;
                """);
            var detail = await ReadAsync<PlaylistDetailV1>(host, "/playlists/" + theirs);
            Assert.AreEqual("101", Songs(detail));
            Assert.AreEqual((1, 100_000L), (detail.Playlist.SongCount, detail.Playlist.DurationMs));
            await SendAsync(host, HttpMethod.Put, "/queue", new StartPlayQueueDataV1(playlistId: theirs));
            Assert.AreEqual(1, (await ReadAsync<PlayQueueV1>(host, "/queue")).Items.Count);
        }

        [TestMethod]
        public async Task Playlist_HoldsAtMost5000Songs_AndALongerOneThanAQueuePlaysAStretchWithTheStartSong()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await MusicQueueTests.CreateAsync(storage.Path);
            var id = await CreateAsync(host, "Long");
            // 4999 songs with a file in the playlist, two more outside it. Without ANALYZE the foreign keys to the new songs are checked by reading the whole album for each one.
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") SELECT 1000 + n, 10, 5, 10 + n FROM generate_series(1, 5001) AS n;
                ANALYZE "WorkUnits";
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") SELECT 1000 + n, 10, 1, 1000 + n, 2 FROM generate_series(1, 5001) AS n;
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId")
                SELECT "LibraryRootId", 'many-' || n, 5, now(), now(), 1000 + n FROM "StoredFiles", generate_series(1, 5001) AS n WHERE "MediaAssetId" = 1;
                INSERT INTO "MusicPlaylistSongs" ("PlaylistId", "WorkId", "WorkUnitId", "SortOrder") SELECT {id}, 10, 1000 + n, n FROM generate_series(1, 4999) AS n;
                """);

            using var full = await host.SendAsync(HttpMethod.Post, $"/api/v1/music/playlists/{id}/songs", new AddPlaylistSongsDataV1(workUnitIds: [6000, 6001]));
            Assert.AreEqual(HttpStatusCode.BadRequest, full.StatusCode);
            StringAssert.Contains(await full.Content.ReadAsStringAsync(), "out_of_range");
            // The 5000th fits, and one already there is no further one.
            Assert.AreEqual(1, (await AddAsync(host, id, new AddPlaylistSongsDataV1(workUnitIds: [6000, 1001]))).Added);

            foreach (var (start, isShuffled) in new[] { (1001L, false), (5990L, false), (5990L, true) })
            {
                await SendAsync(host, HttpMethod.Put, "/queue", new StartPlayQueueDataV1(playlistId: id, startWorkUnitId: start, shuffle: isShuffled));
                var queue = await ReadAsync<PlayQueueV1>(host, "/queue");
                Assert.AreEqual(2000, queue.Items.Select(item => item.Song.WorkUnitId).Distinct().Count());
                var current = queue.Items.Single(item => item.ItemId == queue.CurrentItemId);
                Assert.AreEqual(start, current.Song.WorkUnitId);
                if (isShuffled)
                {
                    Assert.AreEqual(queue.Items[0].ItemId, current.ItemId);
                }
                else
                {
                    // In the playlist's order: from the start, or the last stretch when the start song is near the end.
                    Assert.AreEqual(start == 1001 ? 1001L : 4001L, queue.Items[0].Song.WorkUnitId);
                }
            }
        }

        private static (HttpMethod Method, string Path, object? Data)[] Changes(long id) =>
        [
            (HttpMethod.Put, $"/playlists/{id}", new UpdatePlaylistDataV1("Taken", false, 1)),
            (HttpMethod.Post, $"/playlists/{id}/songs", new AddPlaylistSongsDataV1(workUnitIds: [102])),
            (HttpMethod.Put, $"/playlists/{id}/songs/1", new MovePlayQueueItemDataV1()),
            (HttpMethod.Delete, $"/playlists/{id}/songs/1", null),
            (HttpMethod.Delete, $"/playlists/{id}", null)
        ];

        private static string Songs(PlaylistDetailV1 detail) => string.Join(' ', detail.Items.Select(item => item.Song.WorkUnitId));

        private static async Task<long> CreateAsync(Host host, string name)
        {
            using var response = await host.SendAsync(HttpMethod.Post, "/api/v1/music/playlists", new CreatePlaylistDataV1(name));
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<CreatePlaylistResultV1>())!.PlaylistId;
        }

        private static async Task<AddPlaylistSongsResultV1> AddAsync(Host host, long id, AddPlaylistSongsDataV1 data)
        {
            using var response = await host.SendAsync(HttpMethod.Post, $"/api/v1/music/playlists/{id}/songs", data);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<AddPlaylistSongsResultV1>())!;
        }

        private static async Task<T> ReadAsync<T>(Host host, string path)
        {
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/music" + path);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }

        private static async Task SendAsync(Host host, HttpMethod method, string path, object? data = null)
        {
            using var response = await host.SendAsync(method, "/api/v1/music" + path, data);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        }
    }
}
