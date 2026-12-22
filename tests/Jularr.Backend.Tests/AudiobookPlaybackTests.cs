using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class AudiobookPlaybackTests
    {
        internal static readonly StartPlaybackDataV1 Browser = Capabilities(null);

        [TestMethod]
        public void Timeline_PlacesBordersUnknownLengthsAndAddedParts()
        {
            var timeline = new AudiobookTimeline([100_000, 200_000, 300_000]);
            Assert.AreEqual((600_000L, 100_000L), (timeline.TotalMs!.Value, timeline.Offset(1)));
            // An exact border is the next part, and the end and beyond the last part's start.
            Assert.AreEqual((1, 0L), timeline.Locate(100_000));
            Assert.AreEqual((2, 299_999L), timeline.Locate(599_999));
            Assert.AreEqual((2, 0L), timeline.Locate(600_000));
            Assert.AreEqual((2, 0L), timeline.Locate(900_000));

            Assert.AreEqual((100_000L, false), timeline.Place(0, 100_000, true));
            Assert.AreEqual((600_000L, true), timeline.Place(2, 300_000, true));
            Assert.AreEqual((150_000L, false), timeline.Place(1, 50_000, false));

            // Completed starts over until a later part goes beyond the place.
            Assert.AreEqual((0, 0L), timeline.Resume(600_000, true));
            var grown = new AudiobookTimeline([100_000, 200_000, 300_000, 100_000]);
            Assert.AreEqual((3, 0L), grown.Resume(600_000, true));

            var unknown = new AudiobookTimeline([100_000, null, 300_000]);
            Assert.IsNull(unknown.TotalMs);
            Assert.AreEqual(100_000L, unknown.Offset(2));
            Assert.AreEqual((1, 500_000L), unknown.Locate(600_000));
        }

        [TestMethod]
        public async Task Start_OpensThePartTheAccountIsIn_WithThePlaceInThatPart()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (asset, _) = await AudiobookAsync(host, storage.Path);

            var first = await StartAsync(host, asset);
            Assert.AreEqual((1, 3, 0L, 600_000L), (first.PartNumber, first.PartCount, first.PartOffsetMs, first.TotalDurationMs));
            Assert.AreEqual((0L, 100_000L), (first.ResumePositionMs, first.DurationMs));

            var second = await StartAsync(host, asset, 2);
            await UpdateAsync(host, second, 50_000);
            Assert.AreEqual("150000 600000 False", await PlaceAsync(host));
            Assert.AreEqual(0L, await host.ScalarAsync("""SELECT count(*) FROM "MediaProgress" """));

            var resumed = await StartAsync(host, asset);
            Assert.AreEqual((2, 100_000L, 50_000L, 200_000L), (resumed.PartNumber, resumed.PartOffsetMs, resumed.ResumePositionMs, resumed.DurationMs));
            Assert.AreEqual(50_000L, (await StartAsync(host, asset, 2)).ResumePositionMs);
            Assert.AreEqual(0L, (await StartAsync(host, asset, 3)).ResumePositionMs);

            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/assets/" + asset);
            var item = (await response.Content.ReadFromJsonAsync<PlaybackItemV1>())!;
            Assert.AreEqual((150_000L, 600_000L), (item.ResumePositionMs, item.DurationMs));

            using var wrong = await host.SendAsync(HttpMethod.Post, Sessions(asset), Capabilities(4));
            Assert.AreEqual(HttpStatusCode.BadRequest, wrong.StatusCode);
            StringAssert.Contains(await wrong.Content.ReadAsStringAsync(), "unknown_reference");
            using var zero = await host.SendAsync(HttpMethod.Post, Sessions(asset), Capabilities(0));
            Assert.AreEqual(HttpStatusCode.BadRequest, zero.StatusCode);
        }

        [TestMethod]
        public async Task Completion_GoesPartByPart_AndALaterPartReopensTheAudiobook()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (asset, files) = await AudiobookAsync(host, storage.Path);

            await UpdateAsync(host, await StartAsync(host, asset), 100_000, true);
            Assert.AreEqual("100000 600000 False", await PlaceAsync(host));
            Assert.AreEqual(2, (await StartAsync(host, asset)).PartNumber);

            await UpdateAsync(host, await StartAsync(host, asset, 3), 300_000, true);
            Assert.AreEqual("600000 600000 True", await PlaceAsync(host));
            var again = await StartAsync(host, asset);
            Assert.AreEqual((1, 0L), (again.PartNumber, again.ResumePositionMs));
            // Trying it again within the first minute forgets nothing.
            await UpdateAsync(host, again, 30_000);
            Assert.AreEqual("600000 600000 True", await PlaceAsync(host));

            await AddPartAsync(host, storage.Path, files, 100_000);
            var added = await StartAsync(host, asset);
            Assert.AreEqual((4, 0L, 700_000L), (added.PartNumber, added.ResumePositionMs, added.TotalDurationMs));
            await UpdateAsync(host, added, 5_000);
            Assert.AreEqual("605000 700000 False", await PlaceAsync(host));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "ListeningProgress" WHERE "CompletedAt" IS NULL"""));

            // A completed audiobook played past its first minute is unfinished again.
            await host.Fixture.RunSqlAsync("""UPDATE "ListeningProgress" SET "PositionMs" = 700000, "IsCompleted" = TRUE, "CompletedAt" = now()""");
            await UpdateAsync(host, await StartAsync(host, asset), 70_000);
            Assert.AreEqual("70000 700000 False", await PlaceAsync(host));

            await host.Fixture.RunSqlAsync($"""UPDATE "StoredFiles" SET "DurationMs" = NULL WHERE "Id" = {files[1]}""");
            await UpdateAsync(host, await StartAsync(host, asset, 1), 80_000);
            Assert.AreEqual("80000  False", await PlaceAsync(host));
        }

        [TestMethod]
        public async Task ThePlace_IsTheProfilesOwn_AndLeavesReadingProgressAndContinueAlone()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (asset, _) = await AudiobookAsync(host, storage.Path);
            // The same book was read a little.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "ProgressPositionTypeId", "PositionMs", "IsCompleted")
                SELECT min("Id"), 10, 1, 1234, FALSE FROM "Profiles"
                """);
            using var continuing = await host.SendAsync(HttpMethod.Get, "/api/v1/continue");
            Assert.AreEqual(HttpStatusCode.OK, continuing.StatusCode, await continuing.Content.ReadAsStringAsync());
            Assert.AreEqual(0, (await continuing.Content.ReadFromJsonAsync<BaseDataList<Data.User.Discover.V1.ContinueItemV1>>())!.Count);

            var plan = await StartAsync(host, asset, 2);
            await UpdateAsync(host, plan, 10_000);
            Assert.AreEqual(1234L, await host.ScalarAsync("""SELECT "PositionMs" FROM "MediaProgress" """));

            // Another profile's place is neither seen nor moved through this one's session.
            await host.Fixture.RunSqlAsync("""
                BEGIN;
                INSERT INTO "Profiles" ("Id", "OwnerAccountId", "DisplayName", "UiLocaleId") SELECT 900, 41, 'Other', "UiLocaleId" FROM "Profiles" LIMIT 1;
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (41, 900);
                COMMIT;
                UPDATE "ListeningProgress" SET "ProfileId" = 900;
                """);
            Assert.AreEqual(1, (await StartAsync(host, asset)).PartNumber);
            await host.Fixture.RunSqlAsync($"""UPDATE "PlaybackSessions" SET "ProfileId" = 900 WHERE "PublicId" = '{plan.PlaybackSessionId}'""");
            using var foreign = await host.SendAsync(HttpMethod.Put, "/api/v1/playback/sessions/" + plan.PlaybackSessionId, new UpdatePlaybackDataV1(90_000, null, false, false));
            Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode);
            Assert.AreEqual(110_000L, await host.ScalarAsync("""SELECT "PositionMs" FROM "ListeningProgress" """));
        }

        [TestMethod]
        public async Task FilmsAndMusic_PlayAsBefore()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var mount = await LibraryTests.CreateMountAsync(host);
            var film = await SingleAsync(host, storage.Path, mount, 20, MediaType.Movie, "Movies", "film.mp4");
            var song = await SingleAsync(host, storage.Path, mount, 30, MediaType.Music, "Music", "song.mp3");

            foreach (var asset in new[] { film, song })
            {
                using var refused = await host.SendAsync(HttpMethod.Post, Sessions(asset), Capabilities(1));
                Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode, await refused.Content.ReadAsStringAsync());
                var plan = await StartAsync(host, asset);
                Assert.IsNull(plan.PartNumber);
                Assert.IsNull(plan.TotalDurationMs);
                await UpdateAsync(host, plan, 5_000);
                // A song starts at its beginning and keeps no place (MusicQueueTests).
                Assert.AreEqual(asset == film ? 5_000L : 0L, (await StartAsync(host, asset)).ResumePositionMs);
            }

            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "MediaProgress" """));
            Assert.AreEqual(0L, await host.ScalarAsync("""SELECT count(*) FROM "ListeningProgress" """));
        }

        private static StartPlaybackDataV1 Capabilities(int? part) => new(["mp3", "mp4"], ["h264"], ["mp3", "aac"], partNumber: part);

        private static string Sessions(long asset) => "/api/v1/playback/assets/" + asset + "/sessions";

        private static async Task<PlaybackPlanV1> StartAsync(Host host, long asset, int? part = null)
        {
            using var started = await host.SendAsync(HttpMethod.Post, Sessions(asset), part is null ? Browser : Capabilities(part));
            Assert.AreEqual(HttpStatusCode.OK, started.StatusCode, await started.Content.ReadAsStringAsync());
            return (await started.Content.ReadFromJsonAsync<PlaybackPlanV1>())!;
        }

        private static async Task UpdateAsync(Host host, PlaybackPlanV1 plan, long position, bool isCompleted = false)
        {
            using var updated = await host.SendAsync(HttpMethod.Put, "/api/v1/playback/sessions/" + plan.PlaybackSessionId, new UpdatePlaybackDataV1(position, null, isCompleted, isCompleted));
            Assert.AreEqual(HttpStatusCode.OK, updated.StatusCode, await updated.Content.ReadAsStringAsync());
        }

        private static async Task<string> PlaceAsync(Host host) => (string)(await host.ScalarAsync("""SELECT concat_ws(' ', "PositionMs", coalesce("DurationMs"::text, ''), CASE WHEN "IsCompleted" THEN 'True' ELSE 'False' END) FROM "ListeningProgress" """))!;

        // Work 10 with an audiobook of three parts of 100, 200 and 300 seconds.
        private static async Task<(long Asset, long[] Files)> AudiobookAsync(Host host, string storagePath)
        {
            var mount = await LibraryTests.CreateMountAsync(host);
            await host.Fixture.RunSqlAsync($"""INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (10, {(int)MediaType.Book}, 'Example Book')""");
            var root = await LibraryTests.CreateRootAsync(host, mount, "Books", MediaType.Book);
            var files = new List<long>();
            for (var part = 1; part <= 3; part++)
            {
                files.Add(await FileAsync(host, storagePath, mount, root, "Books", part + ".mp3", part * 100_000));
            }

            return (await SaveAsync(host, [.. files]), [.. files]);
        }

        private static async Task AddPartAsync(Host host, string storagePath, long[] files, long duration)
        {
            var mount = (long)(await host.ScalarAsync("""SELECT min("Id") FROM "StorageMounts" """))!;
            var root = (long)(await host.ScalarAsync("""SELECT min("Id") FROM "LibraryRoots" """))!;
            var added = await FileAsync(host, storagePath, mount, root, "Books", "4.mp3", duration);
            await SaveAsync(host, [.. files, added]);
        }

        private static Task<long> SaveAsync(Host host, long[] files) => InTransactionAsync(host, ctx => ctx.SaveAudiobookAsync(
            new AudiobookData(10, null, EditionFormat.Audiobook, "de", null, null, null, null, [], files.Select((file, index) => new AudiobookPartData(file, index + 1, null)).ToArray()), default));

        private static async Task<long> SingleAsync(Host host, string storagePath, long mount, long work, MediaType type, string folder, string name)
        {
            await host.Fixture.RunSqlAsync($"""INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES ({work}, {(int)type}, 'Example {work}')""");
            var root = await LibraryTests.CreateRootAsync(host, mount, folder, type);
            var file = await FileAsync(host, storagePath, mount, root, folder, name, 100_000);
            await InTransactionAsync(host, ctx => ctx.AssignStoredFileAsync(new StoredFileAssignmentData(file, work, null, null, null, null, null, false), default));
            return (long)(await host.ScalarAsync($"""SELECT "MediaAssetId" FROM "StoredFiles" WHERE "Id" = {file}"""))!;
        }

        private static async Task<long> FileAsync(Host host, string storagePath, long mount, long root, string folder, string name, long duration)
        {
            var directory = Path.Combine(storagePath, mount.ToString(), folder);
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, name), "audio");
            return (long)(await host.ScalarAsync($"""
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "DurationMs")
                VALUES ({root}, '{name}', 5, now(), now(), {duration}) RETURNING "Id"
                """))!;
        }

        private static async Task<T> InTransactionAsync<T>(Host host, Func<LogicContext, Task<T>> action)
        {
            await using var sql = new SqlContext(host.Fixture.Database);
            await sql.BeginAsync(SqlAccessMode.ReadWrite);
            var result = await action(new LogicContext(sql));
            await sql.CommitAsync();
            return result;
        }
    }
}
