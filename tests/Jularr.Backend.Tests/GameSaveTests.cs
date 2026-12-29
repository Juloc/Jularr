using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Tests.Infrastructure;
using Jularr.Integrations.Logic.Igdb;
using Jularr.Integrations.Logic.Libretro;
using Microsoft.Extensions.DependencyInjection;
using static Jularr.Backend.Tests.DatabaseBaselineTests;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    // A save belongs to the person and the ROM, not to the file's asset: it survives the file, the game and the library folder and is found again.
    [TestClass]
    public sealed partial class GameSaveTests
    {
        private static readonly byte[] Rom = Encoding.ASCII.GetBytes("example quest cartridge");
        private static readonly byte[] Memory = [1, 2, 3, 4];

        [TestMethod]
        public async Task Save_FileTakenOffItsGameAndAssignedAgain_IsFoundAgain()
        {
            await using var games = await Games.StartAsync();
            var asset = await games.AssetAsync("eq.sfc");
            var workId = await games.WorkAsync(asset);
            var fileId = await games.FileAsync("eq.sfc");
            await games.SaveAsync(asset, Memory);
            Assert.AreEqual(Convert.ToHexStringLower(SHA1.HashData(Rom)), await games.Host.ScalarAsync("SELECT \"RomSha1\" FROM \"GameSaves\""));
            Assert.AreEqual("eq.sfc", await games.Host.ScalarAsync("SELECT \"FileName\" FROM \"GameSaves\""));

            using var released = await games.Host.SendAsync(HttpMethod.Delete, "/api/v1/admin/library/files/" + fileId + "/assignment");
            Assert.AreEqual(HttpStatusCode.OK, released.StatusCode, await released.Content.ReadAsStringAsync());
            Assert.AreEqual(1L, await games.Host.ScalarAsync("SELECT count(*) FROM \"GameSaves\" WHERE \"MediaAssetId\" IS NULL"));
            using var assigned = await games.Host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + fileId + "/assignment", new AssignLibraryFileDataV1(workId, null, null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, assigned.StatusCode, await assigned.Content.ReadAsStringAsync());

            var again = await games.AssetAsync("eq.sfc");
            Assert.AreNotEqual(asset, again);
            CollectionAssert.AreEqual(Memory, await games.ReadSaveAsync(again));
            await games.SaveAsync(again, [9]);
            Assert.AreEqual(1L, await games.Host.ScalarAsync("SELECT count(*) FROM \"GameSaves\" WHERE \"MediaAssetId\" = " + again));
            Assert.AreEqual(1L, await games.Host.ScalarAsync("SELECT count(*) FROM \"GameSaves\""));
        }

        [TestMethod]
        [DataRow("asset")]
        [DataRow("work")]
        [DataRow("folder")]
        public async Task Save_Deleted_TheSameRomBackUnderAnotherName_IsFoundByItsHash(string deleted)
        {
            await using var games = await Games.StartAsync();
            var asset = await games.AssetAsync("eq.sfc");
            await games.SaveAsync(asset, Memory);

            await games.DeleteAsync(deleted, asset);
            File.Delete(games.PathOf("eq.sfc"));
            File.WriteAllBytes(games.PathOf("Renamed Copy.sfc"), Rom);
            await games.ScanAsync();

            var back = await games.AssetAsync("Renamed Copy.sfc");
            CollectionAssert.AreEqual(Memory, await games.ReadSaveAsync(back));
            await games.SaveAsync(back, [9]);
            Assert.AreEqual(1L, await games.Host.ScalarAsync("SELECT count(*) FROM \"GameSaves\" WHERE \"FileName\" = 'Renamed Copy.sfc' AND \"MediaAssetId\" = " + back));
            Assert.AreEqual(1L, await games.Host.ScalarAsync("SELECT count(*) FROM \"GameSaves\""));
        }

        [TestMethod]
        [DataRow("asset")]
        [DataRow("work")]
        [DataRow("folder")]
        public async Task Save_WithoutAHash_Deleted_TheSameNameBack_IsFoundByItsName(string deleted)
        {
            await using var games = await Games.StartAsync();
            var asset = await games.AssetAsync("eq.sfc");
            await games.SaveAsync(asset, Memory);
            await games.Host.Fixture.RunSqlAsync("UPDATE \"GameSaves\" SET \"RomSha1\" = NULL, \"FileName\" = 'EQ.SFC'");

            await games.DeleteAsync(deleted, asset);
            await games.ScanAsync();

            CollectionAssert.AreEqual(Memory, await games.ReadSaveAsync(await games.AssetAsync("eq.sfc")));
        }

        [TestMethod]
        public async Task Save_AnotherRomUnderTheSameName_GetsNothing_AndKeepsTheOldSave()
        {
            await using var games = await Games.StartAsync();
            var asset = await games.AssetAsync("eq.sfc");
            await games.SaveAsync(asset, Memory);
            await games.DeleteAsync("asset", asset);
            File.WriteAllBytes(games.PathOf("eq.sfc"), Encoding.ASCII.GetBytes("another cartridge of the same name"));
            await games.ScanAsync();

            var other = await games.AssetAsync("eq.sfc");
            await games.AssertNoSaveAsync(other);
            await games.SaveAsync(other, [9]);
            Assert.AreEqual(2L, await games.Host.ScalarAsync("SELECT count(*) FROM \"GameSaves\""));
            Assert.AreEqual(1L, await games.Host.ScalarAsync("SELECT count(*) FROM \"GameSaves\" AS save JOIN \"GameSaveEntries\" AS entry ON entry.\"GameSaveId\" = save.\"Id\" WHERE entry.\"Data\" = '\\x01020304' AND save.\"MediaAssetId\" IS NULL"));
        }

        [TestMethod]
        public async Task Save_WithoutAHash_IsNotTakenByItsName_WhileItsOwnFileIsThere()
        {
            await using var games = await Games.StartAsync();
            File.WriteAllBytes(games.PathOf("Second.sfc"), Encoding.ASCII.GetBytes("another cartridge"));
            await games.ScanAsync();
            var asset = await games.AssetAsync("eq.sfc");
            await games.SaveAsync(asset, Memory);
            await games.Host.Fixture.RunSqlAsync("UPDATE \"GameSaves\" SET \"RomSha1\" = NULL, \"WorkId\" = NULL, \"FileName\" = 'Second.sfc'");

            var second = await games.AssetAsync("Second.sfc");
            await games.AssertNoSaveAsync(second);
            await games.Host.Fixture.RunSqlAsync("UPDATE \"StoredFiles\" SET \"MissingSince\" = now() WHERE \"MediaAssetId\" = " + asset);
            CollectionAssert.AreEqual(Memory, await games.ReadSaveAsync(second));
        }

        [TestMethod]
        public async Task Save_WithoutAHash_TheSameNameInAnotherGame_GetsNothing()
        {
            await using var games = await Games.StartAsync();
            var asset = await games.AssetAsync("eq.sfc");
            var fileId = await games.FileAsync("eq.sfc");
            await games.SaveAsync(asset, Memory);
            await games.Host.Fixture.RunSqlAsync("UPDATE \"GameSaves\" SET \"RomSha1\" = NULL");
            using var released = await games.Host.SendAsync(HttpMethod.Delete, "/api/v1/admin/library/files/" + fileId + "/assignment");
            using var assigned = await games.Host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + fileId + "/assignment", new AssignLibraryFileDataV1(null, "Another Game", null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, assigned.StatusCode, await assigned.Content.ReadAsStringAsync());

            await games.AssertNoSaveAsync(await games.AssetAsync("eq.sfc"));
        }

        [TestMethod]
        public async Task Save_OfAnotherProfile_IsNeverReadOrOverwritten_AndAHiddenGameReadsNothing()
        {
            await using var games = await Games.StartAsync();
            var asset = await games.AssetAsync("eq.sfc");
            await games.SaveAsync(asset, Memory);
            await games.Host.Fixture.RunSqlAsync("UPDATE \"GameSaves\" SET \"ProfileId\" = (SELECT profile.\"Id\" FROM \"Profiles\" AS profile WHERE profile.\"Id\" <> \"GameSaves\".\"ProfileId\" ORDER BY profile.\"Id\" LIMIT 1)");

            await games.AssertNoSaveAsync(asset);
            await games.SaveAsync(asset, [9]);
            CollectionAssert.AreEqual(new byte[] { 9 }, await games.ReadSaveAsync(asset));
            Assert.AreEqual(2L, await games.Host.ScalarAsync("SELECT count(DISTINCT \"ProfileId\") FROM \"GameSaves\""));
            Assert.AreEqual(1L, await games.Host.ScalarAsync("SELECT count(*) FROM \"GameSaveEntries\" WHERE \"Data\" = '\\x01020304'"));

            await games.Host.Fixture.RunSqlAsync("INSERT INTO \"ProfileMediaRules\" (\"ProfileId\", \"MediaTypeId\", \"IsBlocked\") SELECT \"Id\", 7, TRUE FROM \"Profiles\"");
            await games.AssertNoSaveAsync(asset);
        }

        [TestMethod]
        public async Task Save_TwoFirstWritesAtOnce_GiveOneRow()
        {
            await using var games = await Games.StartAsync();
            var asset = await games.AssetAsync("eq.sfc");

            for (var round = 0; round < 3; round++)
            {
                await games.Host.Fixture.RunSqlAsync("DELETE FROM \"GameSaves\"");
                await Task.WhenAll(Enumerable.Range(1, 4).Select(value => games.SaveAsync(asset, [(byte)value])));
                Assert.AreEqual(1L, await games.Host.ScalarAsync("SELECT count(*) FROM \"GameSaves\""));
                Assert.AreEqual(1L, await games.Host.ScalarAsync("SELECT count(*) FROM \"GameSaveEntries\" WHERE \"IsCurrent\""));
            }
        }

        [TestMethod]
        public async Task GameSavesMigration_KeepsEverySave_AndFillsWhatItBelongsTo()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(GameSavesMigration_KeepsEverySave_AndFillsWhatItBelongsTo));
            var backups = Directory.CreateDirectory(Path.Combine(folder.Path, "backups")).FullName;
            var keys = Directory.CreateDirectory(Path.Combine(folder.Path, "keys")).FullName;
            File.WriteAllText(Path.Combine(keys, "key-1.xml"), "<key/>");
            var options = new BackupOptions { Path = backups, KeyDirectory = keys };
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);

            // Asset 1 has its release, asset 2 only a known dump, asset 3 neither.
            var sha = new string('a', 40);
            await ExecuteAsync(cs, $"""
                BEGIN;
                INSERT INTO "Accounts" ("Id", "Username", "Email", "DisplayName", "AccountRoleTypeId") VALUES (41, 'player', 'player@example.test', 'Player', 1);
                INSERT INTO "Profiles" ("Id", "OwnerAccountId", "DisplayName", "UiLocaleId") VALUES (101, 41, 'Player', 1);
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (41, 101);
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (501, 7, 'Example Quest');
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (1, 501);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 501, 1), (2, 501, 1), (3, 501, 1);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (1, 501, 1, 5), (2, 501, 2, 5), (3, 501, 3, 5);
                INSERT INTO "GamePlatforms" ("Id", "Name", "IgdbId") VALUES (11, 'Super Nintendo', 19), (12, 'Game Boy Advance', 24);
                INSERT INTO "GameReleases" ("WorkVersionId", "GamePlatformId") VALUES (1, 11);
                INSERT INTO "GameRomCatalogs" ("Id", "Name", "GamePlatformId", "ImportedAt") VALUES (1, 'Example', 12, now());
                INSERT INTO "GameRoms" ("Sha1", "GameRomCatalogId", "Name") VALUES ('{sha}', 1, 'Example Quest');
                INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (1, 'media', 3, '/media', FALSE);
                INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES (1, 'Games', 7, 1, 'Games');
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "Sha1")
                VALUES (1, 'Retro/eq.sfc', 1, now(), 1, now(), NULL), (1, 'eq.gba', 1, now(), 2, now(), '{sha}'), (1, 'Retro/bare.bin', 1, now(), 3, now(), NULL);
                INSERT INTO "GameSaves" ("ProfileId", "MediaAssetId", "GameSaveTypeId", "Data") VALUES (101, 1, 1, '\x01'), (101, 1, 2, '\x02'), (101, 2, 1, '\x03'), (101, 3, 1, '\x04');
                COMMIT;
                """);

            var sql = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0092_game_saves_survive_file.sql"));
            await new DatabaseBaseline(cs, options, Tools(cs, DatabaseMigrationTests.FakeDump(folder.Path, true), null), [Probe(2, sql)]).StartAsync(CancellationToken.None);

            Assert.AreEqual("1:1:11:501::eq.sfc:01,1:2:11:501::eq.sfc:02,2:1:12:501:" + sha + ":eq.gba:03", await ScalarAsync(cs, """
                SELECT string_agg(concat_ws(':', "MediaAssetId", "GameSaveTypeId", "GamePlatformId", "WorkId", coalesce("RomSha1", ''), "FileName", encode("Data", 'hex')), ',' ORDER BY "MediaAssetId", "GameSaveTypeId")
                FROM "GameSaves" WHERE "MediaAssetId" < 3
                """));
            Assert.AreEqual("Unknown platform:bare.bin:04", await ScalarAsync(cs, """
                SELECT concat_ws(':', platform."Name", save."FileName", encode(save."Data", 'hex'))
                FROM "GameSaves" AS save JOIN "GamePlatforms" AS platform ON platform."Id" = save."GamePlatformId" WHERE save."MediaAssetId" = 3
                """));

            await ExecuteAsync(cs, "DELETE FROM \"Works\" WHERE \"Id\" = 501");
            Assert.AreEqual(4L, await ScalarAsync(cs, "SELECT count(*) FROM \"GameSaves\" WHERE \"MediaAssetId\" IS NULL AND \"WorkId\" IS NULL"));
        }

        private static string RepositoryRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Jularr.sln")))
            {
                directory = directory.Parent;
            }

            return directory?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
        }

        // A games library with one SNES ROM, "eq.sfc", which the scan made a game of its own.
        private sealed partial class Games : IAsyncDisposable
        {
            private readonly LibraryTests.TemporaryDirectory _storage;
            private long _mountId;
            private long _rootId;

            private Games(LibraryTests.TemporaryDirectory storage, Host host)
            {
                _storage = storage;
                Host = host;
            }

            public Host Host { get; }

            public static async Task<Games> StartAsync(HttpMessageHandler? igdb = null)
            {
                var storage = new LibraryTests.TemporaryDirectory();
                var host = await LibraryTests.CreateHostAsync(storage.Path,
                    services: services =>
                    {
                        services.AddHttpClient<LibretroClient>().ConfigurePrimaryHttpMessageHandler(() => new UnknownDumps());
                        if (igdb is not null)
                        {
                            services.AddHttpClient<IgdbClient>().ConfigurePrimaryHttpMessageHandler(() => igdb);
                        }
                    });
                var games = new Games(storage, host) { _mountId = await LibraryTests.CreateMountAsync(host) };
                Directory.CreateDirectory(Path.GetDirectoryName(games.PathOf("eq.sfc"))!);
                File.WriteAllBytes(games.PathOf("eq.sfc"), Rom);
                games._rootId = await LibraryTests.CreateRootAsync(host, games._mountId, "Games", MediaType.Game);
                await games.ScanAsync();
                return games;
            }

            public string PathOf(string fileName) => Path.Combine(_storage.Path, _mountId.ToString(CultureInfo.InvariantCulture), "Games", "Retro", fileName);

            public Task ScanAsync() => LibraryTests.ScanAsync(Host, _rootId);

            public async Task<long> FileAsync(string fileName) =>
                (long)(await Host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%" + fileName + "'"))!;

            public async Task<long> AssetAsync(string fileName) =>
                (long)(await Host.ScalarAsync("SELECT \"MediaAssetId\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%" + fileName + "'"))!;

            public async Task<long> WorkAsync(long asset) => (long)(await Host.ScalarAsync("SELECT \"WorkId\" FROM \"MediaAssets\" WHERE \"Id\" = " + asset))!;

            // The asset alone, its game, or the whole library folder; the save stays.
            public async Task DeleteAsync(string what, long asset)
            {
                if (what == "asset")
                {
                    await Host.Fixture.RunSqlAsync("DELETE FROM \"MediaAssets\" WHERE \"Id\" = " + asset);
                }
                else if (what == "work")
                {
                    using var deleted = await Host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/" + await WorkAsync(asset) + "/deletion", new DeleteWorkDataV1(false, false));
                    Assert.AreEqual(HttpStatusCode.OK, deleted.StatusCode, await deleted.Content.ReadAsStringAsync());
                }
                else
                {
                    using var deleted = await Host.SendAsync(HttpMethod.Delete, "/api/v1/admin/library/roots/" + _rootId + "?version=1");
                    Assert.AreEqual(HttpStatusCode.OK, deleted.StatusCode, await deleted.Content.ReadAsStringAsync());
                    _rootId = await LibraryTests.CreateRootAsync(Host, _mountId, "Games", MediaType.Game);
                }

                Assert.AreEqual(1L, await Host.ScalarAsync("SELECT count(*) FROM \"GameSaves\" WHERE \"MediaAssetId\" IS NULL"));
            }

            public async Task SaveAsync(long asset, byte[] data)
            {
                using var saved = await Host.SendAsync(HttpMethod.Put, "/api/v1/games/assets/" + asset + "/saves/Memory", new UpdateGameSaveDataV1(data));
                Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            }

            public async Task<byte[]> ReadSaveAsync(long asset)
            {
                using var response = await Host.SendAsync(HttpMethod.Get, "/api/v1/games/assets/" + asset + "/saves/Memory");
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                return (await response.Content.ReadFromJsonAsync<GameSaveV1>())!.Data;
            }

            public async Task AssertNoSaveAsync(long asset)
            {
                using var response = await Host.SendAsync(HttpMethod.Get, "/api/v1/games/assets/" + asset + "/saves/Memory");
                Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, await response.Content.ReadAsStringAsync());
            }

            public async ValueTask DisposeAsync()
            {
                await Host.DisposeAsync();
                _storage.Dispose();
            }
        }

        // Every platform's DAT names one unrelated dump, so a file is hashed and its game named by the file.
        private sealed class UnknownDumps : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var name = Path.GetFileNameWithoutExtension(Uri.UnescapeDataString(request.RequestUri!.AbsolutePath));
                var body = $"clrmamepro (\n\tname \"{name}\"\n)\n\ngame (\n\tname \"Placeholder (World)\"\n\trom ( name \"Placeholder (World).bin\" size 1 crc 00000000 md5 00 sha1 {new string('f', 40)} )\n)\n";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
            }
        }
    }
}
