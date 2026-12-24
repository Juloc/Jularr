using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.System.Acquisition.V1;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Backend.Service.System.Acquisition.V1;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    // Games of several files: imported, scanned, assigned and deleted as one.
    public sealed partial class GameTests
    {
        [TestMethod]
        public async Task GameFileSet_DownloadOfTwoDiscsWithTracks_IsOneGameThatStartsWithDiscOne()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            using var downloads = new LibraryTests.TemporaryDirectory();
            // Its own application: a Twitch token is kept for the whole test run, and another test counts its request.
            var igdb = new FakeIgdb("twitch-set-client", "twitch-set-secret");
            await using var host = await CreateDownloadHostAsync(storage, downloads, igdb);
            var job = await GrabPcGameAsync(host, igdb, downloads, "twitch-set-client", "twitch-set-secret");
            foreach (var (disc, size) in new[] { (1, 300), (2, 5000) })
            {
                File.WriteAllBytes(Path.Combine(job, $"Quest (Disc {disc}).bin"), new byte[size]);
                File.WriteAllText(Path.Combine(job, $"Quest (Disc {disc}).cue"), $"FILE \"Quest (Disc {disc}).bin\" BINARY\n  TRACK 01 MODE2/2352\n");
            }

            await RunAsync<MonitorDownloadsV1>(host);

            const string files = """
                SELECT string_agg(substring(file."RelativePath" from '[^/]*$') || ':' || coalesce(file."PartNumber"::text, '-'), ', ' ORDER BY file."RelativePath" COLLATE "C")
                FROM "StoredFiles" AS file WHERE file."MediaAssetId" IS NOT NULL AND file."MissingSince" IS NULL
                """;
            const string expected = "Quest (Disc 1).bin:-, Quest (Disc 1).cue:1, Quest (Disc 2).bin:-, Quest (Disc 2).cue:2";
            Assert.AreEqual(expected, await host.ScalarAsync(files));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"MediaAssets\""));
            await LibraryTests.ScanAsync(host, (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"LibraryRoots\""))!);
            Assert.AreEqual(expected, await host.ScalarAsync(files));

            // The track has the lower id; the version is still the sheet of disc one.
            var workId = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"MediaAssets\""))!;
            var versions = await ReadAsync<BaseDataList<GameVersionV1>>(host, "/api/v1/games/works/" + workId + "/versions");
            Assert.AreEqual("Quest (Disc 1).cue", versions.Single().FileName);
        }

        [TestMethod]
        public async Task GameFileSet_Scan_ShowsOneUnidentifiedEntryThenAssignsUnassignsAndDeletesTheWholeSet()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var workId = await CreateGameShelfAsync(host, storage);
            await host.Fixture.RunSqlAsync("UPDATE \"StorageMounts\" SET \"IsReadOnly\" = FALSE");
            var rootId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"LibraryRoots\""))!;
            var folder = Path.Combine(storage.Path, "1", "Games", "PlayStation");
            Directory.CreateDirectory(folder);
            foreach (var name in new[] { "Quest (Track 1).bin", "Quest (Track 2).bin", "Other.iso", "stray.bin" })
            {
                File.WriteAllBytes(Path.Combine(folder, name), new byte[20]);
            }

            File.WriteAllText(Path.Combine(folder, "Quest.cue"), "FILE \"Quest (Track 1).bin\" BINARY\nFILE \"Quest (Track 2).bin\" BINARY\n");
            await LibraryTests.ScanAsync(host, rootId);

            // The tracks wait with their sheet; a file of no set stays out.
            Assert.AreEqual(4L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\""));
            var listed = await ReadAsync<PageResult<GameLibraryFileV1>>(host, "/api/v1/games/files");
            CollectionAssert.AreEqual(new[] { "Other.iso", "Quest.cue" }, listed.Items.Select(file => file.FileName).ToArray());
            var unmatched = await ReadAsync<PageResult<LibraryFileDetailsV1>>(host, "/api/v1/admin/library/files?onlyUnmatched=true");
            Assert.AreEqual(2, unmatched.Items.Count);

            // Assigning the sheet takes the whole set, with the scan it queues.
            var cue = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%Quest.cue'"))!;
            await AssignAsync(host, cue, workId);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Operations\" WHERE \"OperationTypeId\" = 1 AND \"OperationStatusTypeId\" = 1"));
            await LibraryTests.ScanAsync(host, rootId);
            const string assigned = "SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL";
            Assert.AreEqual(3L, await host.ScalarAsync(assigned));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(DISTINCT \"MediaAssetId\") FROM \"StoredFiles\""));

            // Taking one file off takes the set off, so a wrong game can be undone.
            var track = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%(Track 2).bin'"))!;
            await UnassignAsync(host, track);
            await LibraryTests.ScanAsync(host, rootId);
            Assert.AreEqual(0L, await host.ScalarAsync(assigned));
            await AssignAsync(host, cue, workId);
            await LibraryTests.ScanAsync(host, rootId);

            // Deleting one file of the game takes all of them and leaves the neighbour.
            var other = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%Other.iso'"))!;
            await AssignAsync(host, other, workId);
            using var deleted = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/library/files/deletion", new DeleteLibraryFilesDataV1([track]));
            Assert.AreEqual(HttpStatusCode.OK, deleted.StatusCode, await deleted.Content.ReadAsStringAsync());
            Assert.AreEqual(3, (await deleted.Content.ReadFromJsonAsync<DeleteLibraryFilesResultV1>())!.DeletedCount);
            CollectionAssert.AreEquivalent(new[] { "Other.iso", "stray.bin" }, Directory.GetFiles(folder).Select(Path.GetFileName).ToArray());
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\""));
        }

        [TestMethod]
        public async Task GameFileSet_Scan_GivesTheRestToTheOneGameAndNeverMergesTwo()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var workId = await CreateGameShelfAsync(host, storage);
            var rootId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"LibraryRoots\""))!;
            var folder = Path.Combine(storage.Path, "1", "Games", "PlayStation");
            Directory.CreateDirectory(folder);
            foreach (var name in new[] { "Quest (Disc 1).iso", "Quest (Disc 2).iso", "Tale (Disc 1).iso", "Tale (Disc 2).iso" })
            {
                File.WriteAllBytes(Path.Combine(folder, name), new byte[20]);
            }

            await LibraryTests.ScanAsync(host, rootId);
            async Task<long> IdAsync(string name) => (long)(await host.ScalarAsync($"SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%{name}'"))!;
            await AssignAsync(host, await IdAsync("Quest (Disc 1).iso"), workId);
            await AssignAsync(host, await IdAsync("Quest (Disc 2).iso"), workId);
            await AssignAsync(host, await IdAsync("Tale (Disc 2).iso"), workId);
            await LibraryTests.ScanAsync(host, rootId);

            // Quest's two discs stay two versions; Tale's first disc joins the second.
            Assert.AreEqual(3L, await host.ScalarAsync("SELECT count(DISTINCT \"MediaAssetId\") FROM \"StoredFiles\""));
            Assert.AreEqual(4L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"));
        }
    }
}
