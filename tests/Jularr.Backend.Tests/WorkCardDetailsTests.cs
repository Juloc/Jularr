using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Library.V1;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class WorkCardDetailsTests
    {
        private const string Library = "/api/v1/library?includeDetails=true&";
        private const string Watchlist = "/api/v1/watchlist?includeDetails=true&";

        // 901 Alpha: a film left at a tenth. 903 Gamma: a series with a special, S1 (two episodes, the first watched) and S2. 907 Delta: a book read and heard.
        // 908 Bare: a favorite without file and facts. All but Bare are favorites too.
        private static async Task SeedAsync(Host host)
        {
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (801, 'Detail', 3, '/media/detail', FALSE);
                INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES (801, 'Movies', 1, 801, 'movies');
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "RuntimeMinutes") VALUES
                    (901, 1, 'Alpha', 2020, 101), (903, 2, 'Gamma', 2022, NULL), (907, 3, 'Delta', 2019, NULL), (908, 1, 'Bare', NULL, NULL);
                UPDATE "Works" SET "Rating" = 8.5 WHERE "Id" = 901;
                INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "Value", "IsManual") VALUES
                    (901, 'Overview', 'About Alpha', TRUE), (901, 'Genres', 'Drama, Crime', TRUE), (903, 'Overview', 'About Gamma', TRUE), (903, 'Genres', 'Comedy', TRUE);
                INSERT INTO "WorkUnits" ("Id", "WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "RuntimeMinutes") OVERRIDING SYSTEM VALUE VALUES
                    (930, 903, NULL, 1, 0, NULL), (931, 903, NULL, 1, 1, NULL), (932, 903, NULL, 1, 2, NULL),
                    (940, 903, 930, 2, 1, 5), (941, 903, 931, 2, 1, 24), (942, 903, 931, 2, 2, 25), (943, 903, 932, 2, 1, 26),
                    (970, 907, NULL, 3, 1, NULL), (971, 907, NULL, 3, 2, NULL);
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (901, 901), (903, 903), (907, 907);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (901, 901, 901), (903, 903, 903), (907, 907, 907);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES
                    (901, 901, 901, NULL, 1), (940, 903, 903, 940, 1), (941, 903, 903, 941, 1), (942, 903, 903, 942, 1), (943, 903, 903, 943, 1), (970, 907, 907, NULL, 2), (971, 907, 907, 971, 3);
                INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId", "CreatedAt")
                    SELECT "Id", 801, 'f/' || "Id", 10, now(), now(), "Id", TIMESTAMPTZ '2026-12-12 10:00:00+00' FROM "MediaAssets" WHERE "Id" BETWEEN 901 AND 971;
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Language", "IsDefault", "IsForced") VALUES
                    (901, 0, 2, 'eng', TRUE, FALSE), (901, 1, 3, 'ger', FALSE, FALSE), (941, 0, 2, 'jpn', TRUE, FALSE);
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "DurationMs", "IsCompleted", "CompletedAt")
                    SELECT min("Id"), 901, NULL, 1, 600000, 6000000, FALSE, NULL FROM "Profiles"
                    UNION ALL SELECT min("Id"), 903, 941, 1, 1000, 1000, TRUE, now() FROM "Profiles";
                INSERT INTO "WatchlistEntries" ("ProfileId", "WorkId") SELECT (SELECT min("Id") FROM "Profiles"), work FROM unnest(ARRAY[901, 903, 907, 908]) AS work;
                """);
        }

        [TestMethod]
        public async Task Details_SongKeptBehindTheEdition_CountsOnlyWithAFile_AndAnEpisodeOfThatNumberAlways()
        {
            await using var host = await CreateAsync();
            await SeedAsync(host);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "WorkUnits" ("Id", "WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number") OVERRIDING SYSTEM VALUE VALUES (944, 903, 932, 2, 1001);
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (906, 6, 'Album');
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") OVERRIDING SYSTEM VALUE VALUES (961, 906, 5, 1), (962, 906, 5, 2), (963, 906, 5, 1001), (964, 906, 5, 1002);
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (906, 906);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (906, 906, 906);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (961, 906, 906, 961, 2), (964, 906, 906, 964, 2);
                INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") VALUES
                    (961, 801, 'f/961', 10, now(), now(), 961), (964, 801, 'f/964', 10, now(), now(), 964);
                """);

            var items = await ReadAsync(host, Library);
            Assert.AreEqual((4, 3), (items.Single(item => item.Id == 903).UnitCount, items.Single(item => item.Id == 906).UnitCount));
        }

        [TestMethod]
        public async Task Details_FilmSeriesAndBook_CarryTheirFactsAndTheFileThatPlaysNow()
        {
            await using var host = await CreateAsync();
            await SeedAsync(host);

            var items = await ReadAsync(host, Library);
            var film = items.Single(item => item.Id == 901);
            Assert.AreEqual("About Alpha", film.Overview);
            CollectionAssert.AreEqual(new[] { "Drama", "Crime" }, film.Genres);
            Assert.AreEqual((101, (int?)null, (int?)null), (film.RuntimeMinutes, film.SeasonCount, film.UnitCount));
            Assert.AreEqual(new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc), film.AddedAt!.Value.ToUniversalTime());
            Assert.AreEqual((901L, MediaAssetType.Video, 600000L, 6000000L), (film.PlayAssetId, film.PlayAssetTypeId, film.PositionMs, film.DurationMs));
            Assert.IsNull(film.PlayUnitTypeId);

            // The episode after the watched one, not the special and not the first.
            var series = items.Single(item => item.Id == 903);
            Assert.AreEqual((25, 2, 3), (series.RuntimeMinutes, series.SeasonCount, series.UnitCount));
            Assert.AreEqual((942L, WorkUnitType.Episode, 2m, 1m), (series.PlayAssetId, series.PlayUnitTypeId, series.PlayUnitNumber, series.PlayParentUnitNumber));
            Assert.IsNull(series.PositionMs);

            // A book is read before it is listened to.
            var book = items.Single(item => item.Id == 907);
            Assert.AreEqual((971L, MediaAssetType.Ebook, 2, (int?)null), (book.PlayAssetId, book.PlayAssetTypeId, book.UnitCount, book.RuntimeMinutes));

            // A begun unit goes before the next one.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "DurationMs", "UpdatedAt")
                SELECT min("Id"), 903, 943, 1, 5000, 9000, now() + interval '1 minute' FROM "Profiles";
                """);
            var begun = (await ReadAsync(host, Library)).Single(item => item.Id == 903);
            Assert.AreEqual((943L, 5000L, 9000L), (begun.PlayAssetId, begun.PositionMs, begun.DurationMs));
        }

        [TestMethod]
        public async Task Details_AreLeftOutWithoutTheFactOrWithoutAsking()
        {
            await using var host = await CreateAsync();
            await SeedAsync(host);

            var bare = (await ReadAsync(host, Watchlist)).Single(item => item.Id == 908);
            Assert.IsTrue(bare is { Overview: null, Genres: null, RuntimeMinutes: null, SeasonCount: null, UnitCount: null, AddedAt: null, PlayAssetId: null, PositionMs: null });

            foreach (var route in new[] { "/api/v1/library", "/api/v1/watchlist" })
            {
                using var response = await host.SendAsync(HttpMethod.Get, route);
                var json = await response.Content.ReadAsStringAsync();
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, json);
                foreach (var name in new[] { "overview", "genres", "runtimeMinutes", "addedAt", "playAssetId", "positionMs" })
                {
                    Assert.IsFalse(json.Contains("\"" + name + "\"", StringComparison.OrdinalIgnoreCase), route + " " + name);
                }
            }
        }

        [TestMethod]
        [DataRow(Library, "excludedGenres=Comedy", new long[] { 901, 907 })]
        [DataRow(Library, "excludedGenres=Comedy&excludedGenres=Crime", new long[] { 907 })]
        [DataRow(Watchlist, "genres=Crime", new long[] { 901 })]
        [DataRow(Watchlist, "excludedGenres=Crime", new long[] { 903, 907, 908 })]
        [DataRow(Watchlist, "audioLanguages=jpn", new long[] { 903 })]
        [DataRow(Watchlist, "subtitleLanguages=ger", new long[] { 901 })]
        [DataRow(Watchlist, "minimumRating=8", new long[] { 901 })]
        public async Task Filters_NarrowTheLists(string route, string filter, long[] expected)
        {
            await using var host = await CreateAsync();
            await SeedAsync(host);

            CollectionAssert.AreEquivalent(expected, (await ReadAsync(host, route + filter)).Select(item => item.Id).ToArray());
        }

        private static async Task<IReadOnlyList<LibraryItemV1>> ReadAsync(Host host, string route)
        {
            using var response = await host.SendAsync(HttpMethod.Get, route);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<PageResult<LibraryItemV1>>())!.Items;
        }

        private static async Task<Host> CreateAsync()
        {
            var host = await Host.CreateAsync(library: true);
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
            return host;
        }
    }
}
