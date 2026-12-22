using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Tests.Infrastructure;
using static Jularr.Backend.Tests.DatabaseBaselineTests;

namespace Jularr.Backend.Tests
{
    // A save set holds the current save memory, its earlier versions and several save states.
    public sealed partial class GameSaveTests
    {
        private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

        [TestMethod]
        public async Task Entries_OfAnotherProfileOrAssetOrAHiddenGame_AreNotFound()
        {
            await using var games = await Games.StartAsync();
            File.WriteAllBytes(games.PathOf("Second.sfc"), Encoding.ASCII.GetBytes("another cartridge"));
            await games.ScanAsync();
            var asset = await games.AssetAsync("eq.sfc");
            var second = await games.AssetAsync("Second.sfc");
            var memory = await games.WriteAsync(asset, [1]);
            await games.WriteAsync(asset, [2]);
            var state = await games.StateAsync(asset, [3], "one", Png);
            var version = (await games.EntriesAsync(asset)).Single(entry => entry.GetProperty("gameSaveTypeId").ToString() is "1" or "Memory" && !entry.GetProperty("isCurrent").GetBoolean())
                .GetProperty("id").GetInt64();
            await games.WriteAsync(second, [4]);

            // The entry of one asset under another one.
            await games.AssertEntryNotFoundAsync(second, state.EntryId, version);
            Assert.AreEqual(1, (await games.EntriesAsync(second)).Length);

            await games.Host.Fixture.RunSqlAsync("UPDATE \"GameSaves\" SET \"ProfileId\" = (SELECT profile.\"Id\" FROM \"Profiles\" AS profile WHERE profile.\"Id\" <> \"GameSaves\".\"ProfileId\" ORDER BY profile.\"Id\" LIMIT 1)");
            await games.AssertEntryNotFoundAsync(asset, state.EntryId, version);
            await games.AssertEntryNotFoundAsync(asset, memory.EntryId, version);
            Assert.AreEqual(0, (await games.EntriesAsync(asset)).Length);
            Assert.AreEqual(3L, await games.Host.ScalarAsync("SELECT count(*) FROM \"GameSaveEntries\" WHERE \"GameSaveId\" IN (SELECT \"Id\" FROM \"GameSaves\" WHERE \"MediaAssetId\" = " + asset + ")"));

            await games.Host.Fixture.RunSqlAsync("INSERT INTO \"ProfileMediaRules\" (\"ProfileId\", \"MediaTypeId\", \"IsBlocked\") SELECT \"Id\", 7, TRUE FROM \"Profiles\"");
            using var list = await games.Host.SendAsync(HttpMethod.Get, Saves(asset));
            Assert.AreEqual(HttpStatusCode.NotFound, list.StatusCode);
            using var created = await games.Host.SendAsync(HttpMethod.Post, Saves(asset) + "/states", new CreateGameSaveStateDataV1([5]));
            Assert.AreEqual(HttpStatusCode.NotFound, created.StatusCode);
            await games.AssertEntryNotFoundAsync(asset, state.EntryId, version);
        }

        [TestMethod]
        public async Task Memory_WrittenFromTheCurrentRevision_Updates_AndIdenticalContentWritesNothing()
        {
            await using var games = await Games.StartAsync();
            var asset = await games.AssetAsync("eq.sfc");
            var first = await games.WriteAsync(asset, [1]);

            var next = await games.WriteAsync(asset, [2], first.Revision);
            Assert.IsTrue(next.IsCurrent);
            Assert.AreEqual(first.EntryId, next.EntryId);
            Assert.AreEqual(first.Revision + 1, next.Revision);
            CollectionAssert.AreEqual(new byte[] { 2 }, await games.ReadSaveAsync(asset));

            var same = await games.WriteAsync(asset, [2], first.Revision);
            Assert.IsTrue(same.IsCurrent);
            Assert.AreEqual(next.Revision, same.Revision);
            Assert.AreEqual(2L, await games.Host.ScalarAsync("SELECT count(*) FROM \"GameSaveEntries\""));
        }

        [TestMethod]
        public async Task Memory_WrittenFromAnOlderRevision_KeepsTheCurrentOne_AndStoresTheIncomingOne()
        {
            await using var games = await Games.StartAsync();
            var asset = await games.AssetAsync("eq.sfc");
            var first = await games.WriteAsync(asset, [1]);
            var next = await games.WriteAsync(asset, [2], first.Revision);

            var stale = await games.WriteAsync(asset, [9], first.Revision);
            Assert.IsFalse(stale.IsCurrent);
            Assert.AreEqual(next.Revision, stale.Revision);
            Assert.AreNotEqual(next.EntryId, stale.EntryId);
            CollectionAssert.AreEqual(new byte[] { 2 }, await games.ReadSaveAsync(asset));
            CollectionAssert.AreEqual(new byte[] { 9 }, (await games.ReadEntryAsync(asset, stale.EntryId)).Data);

            var again = await games.WriteAsync(asset, [9], first.Revision);
            Assert.AreEqual(stale.EntryId, again.EntryId);
            Assert.AreEqual(3L, await games.Host.ScalarAsync("SELECT count(*) FROM \"GameSaveEntries\""));

            // The person chooses the other one; the replaced content stays.
            using var restored = await games.Host.SendAsync(HttpMethod.Post, Saves(asset) + "/entries/" + stale.EntryId + "/current");
            Assert.AreEqual(HttpStatusCode.OK, restored.StatusCode, await restored.Content.ReadAsStringAsync());
            var result = (await restored.Content.ReadFromJsonAsync<GameSaveWriteResultV1>())!;
            Assert.AreEqual(next.Revision + 1, result.Revision);
            CollectionAssert.AreEqual(new byte[] { 9 }, await games.ReadSaveAsync(asset));
            Assert.AreEqual(1L, await games.Host.ScalarAsync("SELECT count(*) FROM \"GameSaveEntries\" WHERE NOT \"IsCurrent\" AND \"Data\" = '\\x02'"));
        }

        [TestMethod]
        public async Task Memory_TwoWritesFromOneRevisionAtOnce_OneWins_TheOtherIsKept()
        {
            await using var games = await Games.StartAsync();
            var asset = await games.AssetAsync("eq.sfc");
            var first = await games.WriteAsync(asset, [1]);

            var results = await Task.WhenAll(games.WriteAsync(asset, [2], first.Revision), games.WriteAsync(asset, [3], first.Revision));

            var winner = Array.FindIndex(results, result => result.IsCurrent);
            Assert.AreEqual(1, results.Count(result => result.IsCurrent));
            CollectionAssert.AreEqual(new[] { (byte)(winner + 2) }, await games.ReadSaveAsync(asset));
            CollectionAssert.AreEqual(new[] { (byte)(3 - winner) }, (await games.ReadEntryAsync(asset, results[1 - winner].EntryId)).Data);
        }

        [TestMethod]
        public async Task Memory_KeepsAnEarlierVersionEveryTenMinutes_AndTheNewestTen()
        {
            await using var games = await Games.StartAsync();
            var asset = await games.AssetAsync("eq.sfc");
            const string kept = "SELECT string_agg(encode(\"Data\", 'hex'), ',' ORDER BY \"Id\") FROM \"GameSaveEntries\" WHERE NOT \"IsCurrent\"";
            await games.WriteAsync(asset, [1]);
            await games.WriteAsync(asset, [2]);
            await games.WriteAsync(asset, [3]);
            Assert.AreEqual("01", await games.Host.ScalarAsync(kept));

            for (byte value = 4; value <= 14; value++)
            {
                await games.Host.Fixture.RunSqlAsync("UPDATE \"GameSaveEntries\" SET \"CreatedAt\" = \"CreatedAt\" - interval '11 minutes' WHERE NOT \"IsCurrent\"");
                await games.WriteAsync(asset, [value]);
            }

            Assert.AreEqual("04,05,06,07,08,09,0a,0b,0c,0d", await games.Host.ScalarAsync(kept));
            CollectionAssert.AreEqual(new byte[] { 14 }, await games.ReadSaveAsync(asset));
        }

        [TestMethod]
        public async Task States_TheAutomaticOneIsReplaced_AndOthersAreRenamedAndDeleted()
        {
            await using var games = await Games.StartAsync();
            var asset = await games.AssetAsync("eq.sfc");
            var automatic = await games.StateAsync(asset, [1], "auto", Png, automatic: true);
            using var old = await games.Host.SendAsync(HttpMethod.Put, Saves(asset) + "/State", new UpdateGameSaveDataV1([2]));
            Assert.AreEqual(HttpStatusCode.OK, old.StatusCode, await old.Content.ReadAsStringAsync());
            var replaced = await games.StateAsync(asset, [3], automatic: true);
            Assert.AreEqual(automatic.EntryId, replaced.EntryId);
            using var read = await games.Host.SendAsync(HttpMethod.Get, Saves(asset) + "/State");
            CollectionAssert.AreEqual(new byte[] { 3 }, (await read.Content.ReadFromJsonAsync<GameSaveV1>())!.Data);

            var manual = await games.StateAsync(asset, [4], "  Before the boss  ", Png);
            var entries = await games.EntriesAsync(asset);
            Assert.AreEqual(2, entries.Length);
            Assert.AreEqual(manual.EntryId, entries[0].GetProperty("id").GetInt64());
            Assert.AreEqual("Before the boss", entries[0].GetProperty("name").GetString());
            Assert.IsTrue(entries[0].GetProperty("hasPicture").GetBoolean());

            var address = Saves(asset) + "/entries/" + manual.EntryId;
            using var picture = await games.Host.SendAsync(HttpMethod.Get, address + "/picture");
            Assert.AreEqual(HttpStatusCode.OK, picture.StatusCode);
            Assert.AreEqual("image/png", picture.Content.Headers.ContentType!.MediaType);
            Assert.AreEqual("nosniff", picture.Headers.GetValues("X-Content-Type-Options").Single());
            CollectionAssert.AreEqual(Png, await picture.Content.ReadAsByteArrayAsync());
            using var renamed = await games.Host.SendAsync(HttpMethod.Put, address, new RenameGameSaveStateDataV1("After"));
            Assert.AreEqual(HttpStatusCode.OK, renamed.StatusCode, await renamed.Content.ReadAsStringAsync());
            Assert.AreEqual("After", (await games.EntriesAsync(asset))[0].GetProperty("name").GetString());
            using var deleted = await games.Host.SendAsync(HttpMethod.Delete, address);
            Assert.AreEqual(HttpStatusCode.OK, deleted.StatusCode, await deleted.Content.ReadAsStringAsync());
            Assert.AreEqual(1, (await games.EntriesAsync(asset)).Length);
        }

        [TestMethod]
        public async Task States_TheThirtyFirstIsRefused_AndNothingIsRemoved()
        {
            await using var games = await Games.StartAsync();
            var asset = await games.AssetAsync("eq.sfc");
            for (byte value = 1; value <= 30; value++)
            {
                await games.StateAsync(asset, [value]);
            }

            using var refused = await games.Host.SendAsync(HttpMethod.Post, Saves(asset) + "/states", new CreateGameSaveStateDataV1([31]));
            Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode);
            StringAssert.Contains(await refused.Content.ReadAsStringAsync(), "save_state_limit");
            await games.StateAsync(asset, [32], automatic: true);
            Assert.AreEqual(31, (await games.EntriesAsync(asset)).Length);
        }

        [TestMethod]
        public async Task States_APictureThatIsNoPngOrTooLarge_OrALongName_IsRefused()
        {
            await using var games = await Games.StartAsync();
            var asset = await games.AssetAsync("eq.sfc");
            var large = new byte[512 * 1024 + 1];
            Png.CopyTo(large, 0);

            foreach (var data in new[]
            {
                new CreateGameSaveStateDataV1([1], picture: Encoding.ASCII.GetBytes("<svg onload=alert(1)>")),
                new CreateGameSaveStateDataV1([1], picture: large),
                new CreateGameSaveStateDataV1([1], name: new string('n', 81))
            })
            {
                using var refused = await games.Host.SendAsync(HttpMethod.Post, Saves(asset) + "/states", data);
                Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode, await refused.Content.ReadAsStringAsync());
            }

            Assert.AreEqual(0L, await games.Host.ScalarAsync("SELECT count(*) FROM \"GameSaveEntries\""));
        }

        [TestMethod]
        public async Task Entries_SurviveTheDeletedFile_AndComeBackWithTheRom()
        {
            await using var games = await Games.StartAsync();
            var asset = await games.AssetAsync("eq.sfc");
            await games.WriteAsync(asset, [1]);
            await games.WriteAsync(asset, [2]);
            await games.StateAsync(asset, [3], "kept", Png);

            await games.DeleteAsync("work", asset);
            await games.ScanAsync();

            var back = await games.AssetAsync("eq.sfc");
            Assert.AreEqual(3, (await games.EntriesAsync(back)).Length);
            CollectionAssert.AreEqual(new byte[] { 2 }, await games.ReadSaveAsync(back));
        }

        [TestMethod]
        public async Task GameSaveEntriesMigration_KeepsEveryRow()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(GameSaveEntriesMigration_KeepsEveryRow));
            var backups = Directory.CreateDirectory(Path.Combine(folder.Path, "backups")).FullName;
            var keys = Directory.CreateDirectory(Path.Combine(folder.Path, "keys")).FullName;
            File.WriteAllText(Path.Combine(keys, "key-1.xml"), "<key/>");
            var migrations = Path.Combine(RepositoryRoot(), "database", "migrations");
            var before = Probe(2, await File.ReadAllTextAsync(Path.Combine(migrations, "0089_game_saves_survive_file.sql")));
            var entries = Probe(3, await File.ReadAllTextAsync(Path.Combine(migrations, "0090_game_save_entries.sql")));
            await new DatabaseBaseline(cs, migrations: [before]).StartAsync(CancellationToken.None);

            // Data 01 and 02: one asset. 03 lost its file and belongs to the asset of 04. 05 to 07: one ROM without a file. 08: another profile.
            // 09: no hash, the name of asset 2's ROM, whose own hash match stays current. 0a: no hash and a name of its own.
            var rows = new (int Profile, int? Asset, int Type, int Data, char? Rom, int Day)[]
            {
                (101, 1, 1, 1, 'a', 1), (101, 1, 2, 2, 'a', 2), (101, null, 1, 3, 'b', 3), (101, 2, 2, 4, 'b', 4), (101, null, 1, 5, 'c', 5),
                (101, null, 1, 6, 'c', 6), (101, null, 2, 7, 'c', 7), (102, 1, 1, 8, 'a', 8), (101, null, 1, 9, null, 9), (101, null, 1, 10, null, 9)
            };
            var values = string.Join(',', rows.Select(row => string.Create(CultureInfo.InvariantCulture,
                $"({row.Profile}, {row.Asset?.ToString(CultureInfo.InvariantCulture) ?? "NULL"}, {row.Type}, '\\x{row.Data:x2}', 11, {(row.Rom is { } rom ? "'" + new string(rom, 40) + "'" : "NULL")}, '{(row.Data == 10 ? "bare.bin" : "eq.sfc")}', '2026-01-0{row.Day}')")));
            await ExecuteAsync(cs, $"""
                BEGIN;
                INSERT INTO "Accounts" ("Id", "Username", "Email", "DisplayName", "AccountRoleTypeId") VALUES (41, 'player', 'player@example.test', 'Player', 1);
                INSERT INTO "Profiles" ("Id", "OwnerAccountId", "DisplayName", "UiLocaleId") VALUES (101, 41, 'Player', 1), (102, 41, 'Second', 1);
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (41, 101), (41, 102);
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (501, 7, 'Example Quest');
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (1, 501);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 501, 1), (2, 501, 1);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (1, 501, 1, 5), (2, 501, 2, 5);
                INSERT INTO "GamePlatforms" ("Id", "Name", "IgdbId") VALUES (11, 'Super Nintendo', 19);
                INSERT INTO "GameSaves" ("ProfileId", "MediaAssetId", "GameSaveTypeId", "Data", "GamePlatformId", "RomSha1", "FileName", "UpdatedAt") VALUES {values};
                COMMIT;
                """);

            var options = new BackupOptions { Path = backups, KeyDirectory = keys };
            await new DatabaseBaseline(cs, options, Tools(cs, DatabaseMigrationTests.FakeDump(folder.Path, true), null), [before, entries]).StartAsync(CancellationToken.None);

            Assert.AreEqual("101:1:1:t:f:01,101:1:2:f:t:02,101:2:1:t:f:03,101:2:2:f:t:04,101:0:1:f:f:05,101:0:1:t:f:06,101:0:2:f:t:07,102:1:1:t:f:08,101:2:1:f:f:09,101:0:1:t:f:0a", await ScalarAsync(cs, """
                SELECT string_agg(concat_ws(':', save."ProfileId", coalesce(save."MediaAssetId", 0), entry."GameSaveTypeId", entry."IsCurrent", entry."IsAutomatic", encode(entry."Data", 'hex')), ',' ORDER BY entry."Data")
                FROM "GameSaves" AS save JOIN "GameSaveEntries" AS entry ON entry."GameSaveId" = save."Id"
                """));
            Assert.AreEqual(5L, await ScalarAsync(cs, "SELECT count(*) FROM \"GameSaves\""));
        }

        private static string Saves(long asset) => "/api/v1/games/assets/" + asset.ToString(CultureInfo.InvariantCulture) + "/saves";

        private sealed partial class Games
        {
            public async Task<GameSaveWriteResultV1> WriteAsync(long asset, byte[] data, long? basedOn = null)
            {
                using var response = await Host.SendAsync(HttpMethod.Put, Saves(asset) + "/Memory", new UpdateGameSaveDataV1(data, basedOn));
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                return (await response.Content.ReadFromJsonAsync<GameSaveWriteResultV1>())!;
            }

            public async Task<GameSaveWriteResultV1> StateAsync(long asset, byte[] data, string? name = null, byte[]? picture = null, bool automatic = false)
            {
                using var response = await Host.SendAsync(HttpMethod.Post, Saves(asset) + "/states", new CreateGameSaveStateDataV1(data, name, picture, automatic));
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                return (await response.Content.ReadFromJsonAsync<GameSaveWriteResultV1>())!;
            }

            public async Task<JsonElement[]> EntriesAsync(long asset)
            {
                using var response = await Host.SendAsync(HttpMethod.Get, Saves(asset));
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                return (await response.Content.ReadFromJsonAsync<JsonElement[]>())!;
            }

            public async Task<GameSaveV1> ReadEntryAsync(long asset, long entryId)
            {
                using var response = await Host.SendAsync(HttpMethod.Get, Saves(asset) + "/entries/" + entryId + "/data");
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                return (await response.Content.ReadFromJsonAsync<GameSaveV1>())!;
            }

            // Every service that takes an entry: a state for rename, delete and picture, a kept version for restore.
            public async Task AssertEntryNotFoundAsync(long asset, long stateId, long versionId)
            {
                var state = Saves(asset) + "/entries/" + stateId;
                foreach (var (method, address, body) in new (HttpMethod, string, object?)[]
                {
                    (HttpMethod.Get, state + "/data", null),
                    (HttpMethod.Get, state + "/picture", null),
                    (HttpMethod.Put, state, new RenameGameSaveStateDataV1("x")),
                    (HttpMethod.Delete, state, null),
                    (HttpMethod.Post, Saves(asset) + "/entries/" + versionId + "/current", null)
                })
                {
                    using var response = body is null ? await Host.SendAsync(method, address) : await Host.SendAsync(method, address, (RenameGameSaveStateDataV1)body);
                    Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, method + " " + address);
                }
            }
        }
    }
}
