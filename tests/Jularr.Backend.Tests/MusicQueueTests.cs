using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Data.User.Playback.V1;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class MusicQueueTests
    {
        [TestMethod]
        public async Task Queue_StartsAnAlbum_AndIsChangedSongBySong()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage.Path);
            Assert.AreEqual(0, (await QueueAsync(host)).Items.Count);

            await SendAsync(host, HttpMethod.Put, "/queue", new StartPlayQueueDataV1(10, startWorkUnitId: 102));
            var queue = await QueueAsync(host);
            // The song without a file is not queued.
            Assert.AreEqual("101 102 103", Songs(queue));
            Assert.AreEqual(queue.Items[1].ItemId, queue.CurrentItemId);
            var song = queue.Items[0].Song;
            Assert.AreEqual(("One", "Album", 10L, "Band", 1, 1m, 100_000L, true), (song.Title, song.AlbumTitle, song.AlbumWorkId, song.Artists.Single(), song.DiscNumber, song.Number, song.DurationMs, song.IsPlayable));
            Assert.AreEqual("https://example.com/cover.jpg", song.CoverUrl);

            await SendAsync(host, HttpMethod.Post, "/queue/items", new AddPlayQueueDataV1(workUnitIds: [201], next: true));
            await SendAsync(host, HttpMethod.Post, "/queue/items", new AddPlayQueueDataV1(workUnitIds: [101]));
            Assert.AreEqual("101 102 201 103 101", Songs(await QueueAsync(host)));
            queue = await QueueAsync(host);
            await SendAsync(host, HttpMethod.Put, "/queue/items/" + queue.Items[4].ItemId, new MovePlayQueueItemDataV1(queue.Items[0].ItemId));
            Assert.AreEqual("101 101 102 201 103", Songs(await QueueAsync(host)));
            // Without the current song the queue goes on with the next one.
            await SendAsync(host, HttpMethod.Delete, "/queue/items/" + queue.CurrentItemId);
            queue = await QueueAsync(host);
            Assert.AreEqual("101 101 201 103", Songs(queue));
            Assert.AreEqual(201L, queue.Items.Single(item => item.ItemId == queue.CurrentItemId).Song.WorkUnitId);

            // A song whose file is gone stays.
            await host.Fixture.RunSqlAsync("""UPDATE "StoredFiles" SET "MissingSince" = now() WHERE "MediaAssetId" = 3""");
            queue = await QueueAsync(host);
            Assert.AreEqual("101 101 201 103", Songs(queue));
            Assert.IsFalse(queue.Items[3].Song.IsPlayable);

            using var albumSongs = await host.SendAsync(HttpMethod.Get, "/api/v1/music/albums/10/songs");
            var all = (await albumSongs.Content.ReadFromJsonAsync<BaseDataList<SongV1>>())!;
            Assert.AreEqual("101:True 102:True 103:False 104:False", string.Join(' ', all.Select(item => item.WorkUnitId + ":" + item.IsPlayable)));

            using var unknown = await host.SendAsync(HttpMethod.Put, "/api/v1/music/queue", new StartPlayQueueDataV1(workUnitIds: [101, 999]));
            Assert.AreEqual(HttpStatusCode.BadRequest, unknown.StatusCode);
            using var film = await host.SendAsync(HttpMethod.Put, "/api/v1/music/queue", new StartPlayQueueDataV1(40));
            Assert.AreEqual(HttpStatusCode.NotFound, film.StatusCode);
            await SendAsync(host, HttpMethod.Delete, "/queue");
            Assert.AreEqual(0, (await QueueAsync(host)).Items.Count);
        }

        [TestMethod]
        public async Task Queue_StartsAnArtist_ByTheAlbumsYear_AndAHiddenOrMissingArtistIsNone()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage.Path);
            await host.Fixture.RunSqlAsync("""
                UPDATE "Works" SET "ReleaseYear" = 2010 WHERE "Id" = 10;
                UPDATE "Works" SET "ReleaseYear" = 2001 WHERE "Id" = 20;
                INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (20, 1, 9, 1);
                """);

            await SendAsync(host, HttpMethod.Put, "/queue", new StartPlayQueueDataV1(artistId: 1));
            var queue = await QueueAsync(host);
            // The older album first; the song without a file is not queued.
            Assert.AreEqual("201 101 102 103", Songs(queue));
            Assert.AreEqual("2", await host.ScalarAsync("SELECT max(\"SourceId\")::text FROM \"PlayQueueItems\""));
            await SendAsync(host, HttpMethod.Put, "/queue", new StartPlayQueueDataV1(artistId: 1, startWorkUnitId: 102, shuffle: true));
            queue = await QueueAsync(host);
            Assert.AreEqual(102L, queue.Items[0].Song.WorkUnitId);
            CollectionAssert.AreEquivalent(new[] { 101L, 102L, 103L, 201L }, queue.Items.Select(item => item.Song.WorkUnitId).ToArray());

            using var both = await host.SendAsync(HttpMethod.Put, "/api/v1/music/queue", new StartPlayQueueDataV1(10, artistId: 1));
            Assert.AreEqual(HttpStatusCode.BadRequest, both.StatusCode);
            using var unknown = await host.SendAsync(HttpMethod.Put, "/api/v1/music/queue", new StartPlayQueueDataV1(artistId: 99));
            Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);
            await host.Fixture.RunSqlAsync("""INSERT INTO "ProfileMediaRules" ("ProfileId", "MediaTypeId", "IsBlocked") SELECT "Id", 6, TRUE FROM "Profiles" """);
            using var blocked = await host.SendAsync(HttpMethod.Put, "/api/v1/music/queue", new StartPlayQueueDataV1(artistId: 1));
            Assert.AreEqual(HttpStatusCode.NotFound, blocked.StatusCode);
        }

        [TestMethod]
        public async Task Song_OfAnAlbumWithOnlyAProviderCover_AnswersAnAddressOfJularrsOwn()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage.Path);
            await host.Fixture.RunSqlAsync("""UPDATE "Works" SET "ImageUrl" = 'https://coverartarchive.org/release-group/x/front-500' WHERE "Id" = 10""");

            await SendAsync(host, HttpMethod.Put, "/queue", new StartPlayQueueDataV1(10));
            StringAssert.StartsWith((await QueueAsync(host)).Items[0].Song.CoverUrl, "/api/v1/covers/external?");

            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/music/playlists", new CreatePlaylistDataV1("Mine"));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var id = (await created.Content.ReadFromJsonAsync<CreatePlaylistResultV1>())!.PlaylistId;
            await SendAsync(host, HttpMethod.Post, $"/playlists/{id}/songs", new AddPlaylistSongsDataV1(10));
            using var listed = await host.SendAsync(HttpMethod.Get, "/api/v1/music/playlists");
            StringAssert.StartsWith((await listed.Content.ReadFromJsonAsync<PageResult<PlaylistV1>>())!.Items.Single().CoverUrls.Single(), "/api/v1/covers/external?");
        }

        [TestMethod]
        public async Task CurrentSong_OfADeletedAlbum_IsNone_AndTheNextAddedOneTakesItsPlace()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage.Path);
            await SendAsync(host, HttpMethod.Put, "/queue", new StartPlayQueueDataV1(10));
            var started = await QueueAsync(host);
            await SendAsync(host, HttpMethod.Put, "/queue/state", new SavePlayQueueStateDataV1(started.Version, started.CurrentItemId, 30_000));
            await host.Fixture.RunSqlAsync("""
                DELETE FROM "StoredFiles" WHERE "MediaAssetId" IN (1, 2, 3);
                DELETE FROM "MediaAssets" WHERE "WorkId" = 10;
                DELETE FROM "Works" WHERE "Id" = 10;
                """);

            var emptied = await QueueAsync(host);
            Assert.AreEqual((0, (long?)null, 0L), (emptied.Items.Count, emptied.CurrentItemId, emptied.PositionMs));
            await SendAsync(host, HttpMethod.Post, "/queue/items", new AddPlayQueueDataV1(20));
            var added = await QueueAsync(host);
            Assert.AreEqual(((long?)added.Items[0].ItemId, 0L), (added.CurrentItemId, added.PositionMs));
        }

        [TestMethod]
        public async Task State_KeepsShuffleReversible_AndAnOlderDeviceCannotOverwriteAReplacedQueue()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage.Path);
            long[] list = [101, 102, 103, 201, 101, 102, 103, 201];
            await SendAsync(host, HttpMethod.Put, "/queue", new StartPlayQueueDataV1(workUnitIds: list, startWorkUnitId: 103));
            var started = await QueueAsync(host);
            var current = started.Items[2].ItemId;

            await SendAsync(host, HttpMethod.Put, "/queue/state", new SavePlayQueueStateDataV1(started.Version, current, 12_000, true, RepeatMode.All));
            var shuffled = await QueueAsync(host);
            Assert.AreEqual((12_000L, true, RepeatMode.All, current), (shuffled.PositionMs, shuffled.IsShuffled, shuffled.Repeat, shuffled.Items[2].ItemId));
            CollectionAssert.AreEquivalent(started.Items.Select(item => item.ItemId).ToArray(), shuffled.Items.Select(item => item.ItemId).ToArray());
            // A plain report of the same queue with an older version wins and leaves shuffle and repeat alone.
            await SendAsync(host, HttpMethod.Put, "/queue/state", new SavePlayQueueStateDataV1(started.Version, current, 13_000));
            var reported = await QueueAsync(host);
            Assert.AreEqual((13_000L, true, RepeatMode.All), (reported.PositionMs, reported.IsShuffled, reported.Repeat));
            await SendAsync(host, HttpMethod.Put, "/queue/state", new SavePlayQueueStateDataV1(reported.Version, current, 13_000, false));
            CollectionAssert.AreEqual(started.Items.Select(item => item.ItemId).ToArray(), (await QueueAsync(host)).Items.Select(item => item.ItemId).ToArray());

            await SendAsync(host, HttpMethod.Put, "/queue", new StartPlayQueueDataV1(workUnitIds: list, startWorkUnitId: 201, shuffle: true));
            var replaced = await QueueAsync(host);
            Assert.AreEqual(201L, replaced.Items[0].Song.WorkUnitId);
            Assert.AreEqual(replaced.Items[0].ItemId, replaced.CurrentItemId);
            using var stale = await host.SendAsync(HttpMethod.Put, "/api/v1/music/queue/state", new SavePlayQueueStateDataV1(reported.Version, replaced.CurrentItemId, 99_000));
            Assert.AreEqual(HttpStatusCode.BadRequest, stale.StatusCode);
            StringAssert.Contains(await stale.Content.ReadAsStringAsync(), "outdated_version");
            Assert.AreEqual(0L, (await QueueAsync(host)).PositionMs);

            // Another profile's queue is not this one's.
            await host.Fixture.RunSqlAsync("""
                BEGIN;
                INSERT INTO "Profiles" ("Id", "OwnerAccountId", "DisplayName", "UiLocaleId") SELECT 900, 41, 'Other', "UiLocaleId" FROM "Profiles" LIMIT 1;
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (41, 900);
                COMMIT;
                INSERT INTO "PlayQueues" ("ProfileId") VALUES (900);
                UPDATE "PlayQueueItems" SET "ProfileId" = 900;
                """);
            Assert.AreEqual(0, (await QueueAsync(host)).Items.Count);
            using var foreign = await host.SendAsync(HttpMethod.Delete, "/api/v1/music/queue/items/" + replaced.CurrentItemId);
            Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode);
        }

        [TestMethod]
        public async Task State_TakenOverByADevice_OutdatesTheOthersUntilTheyReadTheQueueAgain()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage.Path);
            await SendAsync(host, HttpMethod.Put, "/queue", new StartPlayQueueDataV1(10));
            var first = await QueueAsync(host);
            var current = first.CurrentItemId;

            await SendAsync(host, HttpMethod.Put, "/queue/state", new SavePlayQueueStateDataV1(first.Version, current, 20_000, takeOver: true));
            using var other = await host.SendAsync(HttpMethod.Put, "/api/v1/music/queue/state", new SavePlayQueueStateDataV1(first.Version, current, 90_000));
            Assert.AreEqual(HttpStatusCode.BadRequest, other.StatusCode);
            StringAssert.Contains(await other.Content.ReadAsStringAsync(), "outdated_version");
            using var takenBack = await host.SendAsync(HttpMethod.Put, "/api/v1/music/queue/state", new SavePlayQueueStateDataV1(first.Version, current, 90_000, takeOver: true));
            Assert.AreEqual(HttpStatusCode.BadRequest, takenBack.StatusCode);
            var taken = await QueueAsync(host);
            Assert.AreEqual(20_000L, taken.PositionMs);

            // Having read the queue again it saves and may take over in turn.
            await SendAsync(host, HttpMethod.Put, "/queue/state", new SavePlayQueueStateDataV1(taken.Version, current, 25_000, takeOver: true));
            Assert.AreEqual(25_000L, (await QueueAsync(host)).PositionMs);
        }

        [TestMethod]
        public async Task Play_CountsOncePerSessionFromWhatWasHeard_AndShowsTheAlbumAsRecentlyPlayed()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage.Path);
            await SendAsync(host, HttpMethod.Put, "/queue", new StartPlayQueueDataV1(workUnitIds: [101], source: MusicPlaySource.Playlist));
            var plan = await StartAsync(host, 1);

            await ReportAsync(host, plan, 30_000, 30);
            // Jumped over, not heard.
            await ReportAsync(host, plan, 90_000, 0);
            await ReportAsync(host, plan, 99_000, 10);
            Assert.AreEqual(0L, await host.ScalarAsync("""SELECT count(*) FROM "MusicPlays" """));
            await ReportAsync(host, plan, 0, 1);
            await ReportAsync(host, plan, 15_000, 15);
            await ReportAsync(host, plan, 30_000, 15);
            Assert.AreEqual("101 3", await host.ScalarAsync("""SELECT string_agg("WorkUnitId" || ' ' || "SourceId", ',') FROM "MusicPlays" """));
            // Half a song leaves no place behind.
            Assert.AreEqual(0L, await host.ScalarAsync("""SELECT count(*) FROM "MediaProgress" """));

            // A long song counts after four minutes, not after half of it.
            await host.Fixture.RunSqlAsync("""UPDATE "StoredFiles" SET "DurationMs" = 900000 WHERE "MediaAssetId" = 5""");
            var longSong = await StartAsync(host, 5);
            await host.Fixture.RunSqlAsync($"""UPDATE "PlaybackSessions" SET "HeardMs" = 225000 WHERE "PublicId" = '{longSong.PlaybackSessionId}'""");
            await ReportAsync(host, longSong, 15_000, 15);
            Assert.AreEqual(2L, await host.ScalarAsync("""SELECT count(*) FROM "MusicPlays" """));

            using var recent = await host.SendAsync(HttpMethod.Get, "/api/v1/music/recent?pageSize=1");
            var first = (await recent.Content.ReadFromJsonAsync<PageResult<RecentAlbumV1>>())!.Items.Single();
            Assert.AreEqual((20L, "Other Album"), (first.WorkId, first.Title));
            using var next = await host.SendAsync(HttpMethod.Get, "/api/v1/music/recent?page=2&pageSize=1");
            Assert.AreEqual(10L, (await next.Content.ReadFromJsonAsync<PageResult<RecentAlbumV1>>())!.Items.Single().WorkId);
        }

        [TestMethod]
        public async Task Continue_LeavesSongsOut_AndKeepsFilmsEpisodesAndBooks()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage.Path);
            // Places stored earlier: a song, a film, an episode and a book.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "IsCompleted")
                SELECT (SELECT min("Id") FROM "Profiles"), place."Work", place."Unit", 1, 40000, FALSE
                FROM (VALUES (10, 101), (40, NULL::bigint), (50, 502), (60, NULL)) AS place("Work", "Unit")
                """);

            using var continuing = await host.SendAsync(HttpMethod.Get, "/api/v1/continue");
            var items = (await continuing.Content.ReadFromJsonAsync<BaseDataList<ContinueItemV1>>())!;
            CollectionAssert.AreEquivalent(new[] { 40L, 50L, 60L }, items.Select(item => item.WorkId).ToArray());

            Assert.AreEqual(0L, (await StartAsync(host, 1)).ResumePositionMs);
            Assert.AreEqual(20_000L, (await StartAsync(host, 1, 20_000)).ResumePositionMs);
            Assert.AreEqual(40_000L, (await StartAsync(host, 6)).ResumePositionMs);
            using var item = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/assets/1");
            Assert.IsNull((await item.Content.ReadFromJsonAsync<PlaybackItemV1>())!.ResumePositionMs);
            using var availability = await host.SendAsync(HttpMethod.Get, "/api/v1/works/10/availability");
            Assert.DoesNotContain("40000", await availability.Content.ReadAsStringAsync());

            // Heard to its end a song is completed, still without a place.
            var plan = await StartAsync(host, 2);
            using var ended = await host.SendAsync(HttpMethod.Put, "/api/v1/playback/sessions/" + plan.PlaybackSessionId, new UpdatePlaybackDataV1(100_000, null, true, true));
            Assert.AreEqual(HttpStatusCode.OK, ended.StatusCode);
            Assert.AreEqual(0L, await host.ScalarAsync("""SELECT "PositionMs" FROM "MediaProgress" WHERE "WorkUnitId" = 102 AND "IsCompleted" """));
        }

        private static string Songs(PlayQueueV1 queue) => string.Join(' ', queue.Items.Select(item => item.Song.WorkUnitId));

        private static async Task<PlayQueueV1> QueueAsync(Host host)
        {
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/music/queue");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<PlayQueueV1>())!;
        }

        private static async Task SendAsync(Host host, HttpMethod method, string path, object? data = null)
        {
            using var response = await host.SendAsync(method, "/api/v1/music" + path, data);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        private static async Task<PlaybackPlanV1> StartAsync(Host host, long asset, long? position = null)
        {
            using var response = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/assets/" + asset + "/sessions", new StartPlaybackDataV1(["mp3", "mp4"], ["h264"], ["mp3", "aac"], positionMs: position));
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<PlaybackPlanV1>())!;
        }

        // A report that comes the given seconds after the one before.
        private static async Task ReportAsync(Host host, PlaybackPlanV1 plan, long position, int afterSeconds)
        {
            await host.Fixture.RunSqlAsync($"""UPDATE "PlaybackSessions" SET "LastSeenAt" = now() - make_interval(secs => {afterSeconds}) WHERE "PublicId" = '{plan.PlaybackSessionId}'""");
            using var response = await host.SendAsync(HttpMethod.Put, "/api/v1/playback/sessions/" + plan.PlaybackSessionId, new UpdatePlaybackDataV1(position, null, false, false));
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        // Album 10 with four songs (the last without a file), album 20 with one, film 40, series 50 with two episodes and book 60.
        internal static async Task<Host> CreateAsync(string storagePath, Action<IServiceCollection>? services = null)
        {
            var host = await LibraryTests.CreateHostAsync(storagePath, services: services);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ImageUrl") VALUES (10, 6, 'Album', 'https://example.com/cover.jpg'), (20, 6, 'Other Album', NULL),
                    (40, {(int)MediaType.Movie}, 'Film', NULL), (50, {(int)MediaType.Series}, 'Series', NULL), (60, {(int)MediaType.Book}, 'Book', NULL);
                INSERT INTO "People" ("Id", "Name") VALUES (1, 'Band');
                INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (10, 1, 9, 1);
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number", "Title", "DiscNumber") VALUES (101, 10, 5, 1, 'One', 1), (102, 10, 5, 2, 'Two', 1), (103, 10, 5, 3, 'Three', 1), (104, 10, 5, 4, 'Four', 1), (201, 20, 5, 1, 'Solo', 1);
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") VALUES (501, 50, 1, 1);
                INSERT INTO "WorkUnits" ("Id", "WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number") VALUES (502, 50, 501, 2, 1);
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (1, 10), (2, 20), (4, 40), (5, 50), (6, 60);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 10, 1), (2, 20, 2), (4, 40, 4), (5, 50, 5), (6, 60, 6);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (1, 10, 1, 101, 2), (2, 10, 1, 102, 2), (3, 10, 1, 103, 2), (5, 20, 2, 201, 2), (6, 40, 4, NULL, 1), (7, 50, 5, 502, 1), (8, 60, 6, NULL, 3);
                """);
            var mount = await LibraryTests.CreateMountAsync(host);
            var roots = new Dictionary<string, long>();
            foreach (var (folder, type, asset, name) in new[]
            {
                ("Music", MediaType.Music, 1, "1.mp3"), ("Music", MediaType.Music, 2, "2.mp3"), ("Music", MediaType.Music, 3, "3.mp3"), ("Music", MediaType.Music, 5, "5.mp3"),
                ("Movies", MediaType.Movie, 6, "film.mp4"), ("Series", MediaType.Series, 7, "episode.mp4"), ("Books", MediaType.Book, 8, "book.epub")
            })
            {
                if (!roots.TryGetValue(folder, out var root))
                {
                    roots[folder] = root = await LibraryTests.CreateRootAsync(host, mount, folder, type);
                }

                var directory = Path.Combine(storagePath, mount.ToString(), folder);
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, name), "media");
                await host.Fixture.RunSqlAsync($"""
                    INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "DurationMs", "MediaAssetId")
                    VALUES ({root}, '{name}', 5, now(), now(), 100000, {asset})
                    """);
            }

            return host;
        }
    }
}
