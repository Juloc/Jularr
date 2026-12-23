using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Media;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class UnidentifiedTests
    {
        private const string Path = "/api/v1/admin/library/unidentified";

        [TestMethod]
        public async Task AFolderIsOneRow_AndItsNamesDecideTheLevel()
        {
            using var library = await Library.CreateAsync();
            var parts = new[]
            {
                await library.FileAsync("Jane Example/Night Train/CD 1/01.mp3", 60000),
                await library.FileAsync("Jane Example/Night Train/CD 2/01.mp3", 40000)
            };
            await library.FileAsync("Long Way/01.mp3");
            await library.FileAsync("Long Way/03.mp3");
            await library.FileAsync("Nothing Known.mp3");

            var rows = (await library.ReadAsync()).Items;
            CollectionAssert.AreEqual(new[] { UnidentifiedLevel.Sure, UnidentifiedLevel.Check, UnidentifiedLevel.Unknown }, rows.Select(row => row.Level).ToArray());
            var sure = rows[0];
            CollectionAssert.AreEqual(parts, sure.StoredFileIds.ToArray());
            Assert.AreEqual(2, sure.FileCount);
            Assert.AreEqual(100000L, sure.DurationMs);
            Assert.AreEqual(10L, sure.Suggestion!.WorkId);
            Assert.AreEqual(11L, rows[1].Suggestion!.WorkId);
            CollectionAssert.AreEqual(new[] { 2 }, rows[1].MissingPartNumbers.ToArray());
            Assert.IsNull(rows[2].Suggestion);
            Assert.AreEqual(1, (await library.ReadAsync("?level=2")).Items.Count);
            Assert.AreEqual(0, (await library.ReadAsync("?kind=1")).Items.Count);
            Assert.AreEqual(1, (await library.ReadAsync("?page=2&pageSize=2")).Items.Count);
        }

        [TestMethod]
        public async Task Accept_TakesTheGoodRows_AndNamesABadOneAndAForeignWork()
        {
            using var library = await Library.CreateAsync();
            var first = await library.FileAsync("Jane Example/Night Train/01.mp3");
            var second = await library.FileAsync("Jane Example/Night Train/02.mp3");
            var other = await library.FileAsync("Long Way/01.mp3");

            var rows = new[]
            {
                new UnidentifiedAcceptRowV1([first], 10),
                new UnidentifiedAcceptRowV1([other], 10),
                new UnidentifiedAcceptRowV1([first, second], 10)
            };
            using var response = await library.Host.SendAsync(HttpMethod.Post, Path + "/accept", new AcceptUnidentifiedDataV1(new BaseDataList<UnidentifiedAcceptRowV1>(rows)));
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            var result = (await response.Content.ReadFromJsonAsync<AcceptUnidentifiedResultV1>())!;

            Assert.AreEqual(1, result.AcceptedCount);
            CollectionAssert.AreEqual(new[] { "row_changed", "unknown_reference" }, result.Failed.Select(failure => failure.Reason).ToArray());
            Assert.AreEqual("10 1,10 2", await library.Host.ScalarAsync("""
                SELECT string_agg(asset."WorkId" || ' ' || file."PartNumber", ',' ORDER BY file."PartNumber")
                FROM "StoredFiles" AS file JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId"
                WHERE asset."IsProtected" AND file."TagsCheckedAt" IS NULL
                """));
            Assert.AreEqual(1, (await library.ReadAsync()).Items.Count);
        }

        [TestMethod]
        public async Task AnAlbumFolder_BindsItsFilesToTheSongs()
        {
            using var library = await Library.CreateAsync(MediaType.Music);
            var files = new[] { await library.FileAsync("Example Band/First Light/01 Dawn.mp3", 180000), await library.FileAsync("Example Band/First Light/02 Noon.mp3", 200000) };

            var row = (await library.ReadAsync()).Items.Single();
            Assert.AreEqual(UnidentifiedLevel.Sure, row.Level);
            using var response = await library.Host.SendAsync(HttpMethod.Post, Path + "/accept",
                new AcceptUnidentifiedDataV1(new BaseDataList<UnidentifiedAcceptRowV1>([new UnidentifiedAcceptRowV1(files, 20)])));
            Assert.AreEqual(1, (await response.Content.ReadFromJsonAsync<AcceptUnidentifiedResultV1>())!.AcceptedCount);
            Assert.AreEqual("1,2", await library.Host.ScalarAsync("""
                SELECT string_agg(unit."Number"::integer::text, ',' ORDER BY unit."Number")
                FROM "MediaAssets" AS asset JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId"
                """));
        }

        // A book library with "Night Train" and "Long Way" by Jane Example, or a music library with one album of two songs.
        private sealed class Library : IDisposable
        {
            private readonly TemporaryDirectory _storage = new();
            private long _rootId;

            public Host Host { get; private set; } = null!;

            public static async Task<Library> CreateAsync(MediaType type = MediaType.Book)
            {
                var library = new Library();
                library.Host = await LibraryTests.CreateHostAsync(library._storage.Path);
                var mountId = await LibraryTests.CreateMountAsync(library.Host);
                Directory.CreateDirectory(System.IO.Path.Combine(library._storage.Path, mountId.ToString(CultureInfo.InvariantCulture), "Files"));
                library._rootId = await LibraryTests.CreateRootAsync(library.Host, mountId, "Files", type);
                await library.Host.Fixture.RunSqlAsync(type == MediaType.Book
                    ? """
                      INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (10, 3, 'Night Train'), (11, 3, 'Long Way');
                      WITH person AS (INSERT INTO "People" ("Name") VALUES ('Jane Example') RETURNING "Id")
                      INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") SELECT work, "Id", 7, 1 FROM person, unnest(ARRAY[10, 11]) AS work
                      """
                    : """
                      INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (20, 6, 'First Light');
                      WITH person AS (INSERT INTO "People" ("Name") VALUES ('Example Band') RETURNING "Id")
                      INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") SELECT 20, "Id", 9, 1 FROM person;
                      INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number", "Title", "DurationMs") VALUES (20, 5, 1, 'Dawn', 181000), (20, 5, 2, 'Noon', 199000)
                      """);
                return library;
            }

            public async Task<long> FileAsync(string relativePath, long durationMs = 1000) => (long)(await Host.ScalarAsync($"""
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "DurationMs")
                VALUES ({_rootId}, '{relativePath}', 1, now(), now(), {durationMs}) RETURNING "Id"
                """))!;

            public async Task<PageResult<UnidentifiedRowV1>> ReadAsync(string query = "")
            {
                using var response = await Host.SendAsync(HttpMethod.Get, Path + query);
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                return (await response.Content.ReadFromJsonAsync<PageResult<UnidentifiedRowV1>>())!;
            }

            public void Dispose()
            {
                Host.DisposeAsync().AsTask().GetAwaiter().GetResult();
                _storage.Dispose();
            }
        }
    }
}
