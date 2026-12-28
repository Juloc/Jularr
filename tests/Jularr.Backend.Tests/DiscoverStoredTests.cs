using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Discover.V1;

namespace Jularr.Backend.Tests
{
    public sealed partial class DiscoverTests
    {
        // Films kept whole (601 to 604; 601 is in the library in German and begun, 602 is asked for) and a kept anime list (610 first, then 611).
        private const string StoredSeed = """
            UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'LocalDiscovery';
            UPDATE "ExternalWorkSyncs" SET "CompletedAt" = now() WHERE "Namespace" = 'tmdb_movie';
            INSERT INTO "Works" ("Id", "CatalogNamespace", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleaseYear", "ReleasedOn", "ImageUrl", "BackdropUrl", "Popularity", "Rating", "Votes", "TrendingRank", "GenreIds") VALUES
                (601, 'tmdb_movie', 1, NULL, 'Alpha Harbour', 2001, '2001-05-01', 'https://img.test/601.jpg', 'https://img.test/601w.jpg', 90, 6.0, 900, 2, '{1}'),
                (602, 'tmdb_movie', 1, NULL, 'Beta Harbour', 2010, '2010-05-01', 'https://img.test/602.jpg', NULL, 80, 9.0, 900, 1, '{1,3}'),
                (603, 'tmdb_movie', 1, NULL, 'Gamma Valley', 2020, current_date - 5, 'https://img.test/603.jpg', NULL, 70, 8.0, 900, NULL, '{3}'),
                (604, 'tmdb_movie', 1, NULL, 'Delta Valley', NULL, NULL, 'https://img.test/604.jpg', NULL, 60, NULL, NULL, NULL, '{4}'),
                (610, 'anilist', 2, 1, 'Kept One', 2022, NULL, NULL, NULL, 5, 7.0, NULL, NULL, '{1}'),
                (611, 'anilist', 2, 1, 'Kept Two', 2023, NULL, NULL, NULL, 50, 8.5, NULL, NULL, '{6}');
            INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "Id", "CatalogNamespace", "Id"::text FROM "Works" WHERE "Id" BETWEEN 601 AND 611;
            INSERT INTO "ExternalWorkFeeds" ("Key", "Namespace", "MediaTypeId", "MediaSubtypeId", "DiscoverFeedTypeId", "Page", "RefreshedAt") VALUES ('stored:anime', 'anilist', 2, 1, 1, 1, now());
            INSERT INTO "ExternalWorkFeedItems" ("FeedId", "Position", "WorkId")
                SELECT feed."Id", item."Position", item."WorkId" FROM "ExternalWorkFeeds" AS feed, (VALUES (1, 610), (2, 611)) AS item ("Position", "WorkId") WHERE feed."Key" = 'stored:anime';
            INSERT INTO "WorkEditions" ("WorkId") VALUES (601);
            INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT 601, 601, "Id" FROM "WorkEditions" WHERE "WorkId" = 601;
            INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (601, 601, 601, 1);
            INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('Made-Up Mount', 3, '/srv/made-up', FALSE);
            INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") SELECT 601, 'Made-Up Films', 1, "Id", 'films' FROM "StorageMounts";
            INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") VALUES (601, '601.mkv', 100, now(), now(), 601);
            INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Language", "IsDefault", "IsForced")
                SELECT "Id", 1, 2, 'de', TRUE, FALSE FROM "StoredFiles" WHERE "MediaAssetId" = 601;
            INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "ProgressPositionTypeId", "PositionMs", "DurationMs", "IsCompleted") VALUES (101, 601, 1, 1000, 5000, FALSE);
            INSERT INTO "AcquisitionRequests" ("WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId")
                SELECT 602, 101, (SELECT min("Id") FROM "Accounts"), (SELECT min("Id") FROM "UiLocales");
            """;

        private static async Task<PageResult<DiscoverStoredItemV1>> ReadStoredAsync(AuthenticationTests.Host host, ReadDiscoverStoredDataV1 data)
        {
            using var response = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/stored", data);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<PageResult<DiscoverStoredItemV1>>())!;
        }

        [TestMethod]
        public async Task Stored_FiltersAndSortsTheKeptListsAndWholeCatalogsTogether_WithoutAProvider()
        {
            var tmdb = new FakeTmdb();
            var aniList = new FakeAniList();
            await using var host = await CreateHostAsync(fake: tmdb, anime: aniList);
            await host.Fixture.RunSqlAsync(StoredSeed);
            async Task Is(string expected, ReadDiscoverStoredDataV1 data) =>
                Assert.AreEqual(expected, string.Join(",", (await ReadStoredAsync(host, data)).Items.Select(item => item.Id)));

            // Each scope in its own order, one of each in turn: the films by popularity, the anime as AniList lists them.
            await Is("601,610,602,611,603,604", new(["movies", "anime"]));
            await Is("601,602", new(["movies"], genreIds: [Genre.Action]));
            await Is("601,604", new(["movies"], excludedGenreIds: [Genre.Comedy]));
            await Is("602,611", new(["movies", "anime"], releaseYearFrom: 2010, releaseYearTo: 2023, minimumRating: 8.5m));
            await Is("601,602", new(["movies", "anime"], query: "harbour"));
            await Is("601", new(["movies", "anime"], discoverAvailabilityTypeIds: [DiscoverAvailabilityType.Available]));
            await Is("602", new(["movies"], discoverAvailabilityTypeIds: [DiscoverAvailabilityType.MyRequests]));
            await Is("603,604", new(["movies"], discoverAvailabilityTypeIds: [DiscoverAvailabilityType.Requestable]));
            await Is("601", new(["movies", "anime"], audioLanguages: ["de"]));
            await Is("", new(["movies"], subtitleLanguages: ["de"]));
            await Is("601", new(["movies", "anime"], progressStateId: ProgressStateType.InProgress));

            await Is("602,611,603,610,601,604", new(["movies", "anime"], discoverSortId: DiscoverSort.Score));
            await Is("601,610,603,611,602", new(["movies", "anime"], discoverSortId: DiscoverSort.Score, isReversed: true));
            await Is("603,602,601,604", new(["movies"], discoverSortId: DiscoverSort.Released));
            await Is("601,602,604,603,610,611", new(["movies", "anime"], discoverSortId: DiscoverSort.Title));
            await Is("602,610,601,611", new(["movies", "anime"], DiscoverFeedType.Trending));
            await Is("602,603,601", new(["movies"], DiscoverFeedType.Top));
            await Is("603", new(["movies"], DiscoverFeedType.New));

            // Named titles come wherever they are kept: 612 is in no list. The profile's types and the filter still hold.
            await host.Fixture.RunSqlAsync("""INSERT INTO "Works" ("Id", "CatalogNamespace", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "Popularity", "GenreIds") VALUES (612, 'anilist', 2, 1, 'In No List', 1, '{1}')""");
            await Is("610", new(["anime"], query: "kept one"));
            await Is("", new(["anime"], query: "in no list"));
            await Is("601,612", new(workIds: [601, 612]));
            await Is("612", new(["anime"], workIds: [601, 612]));
            await Is("", new(["anime"], genreIds: [Genre.Fantasy], workIds: [601, 612]));

            // What the card shows comes in the same answer.
            var card = (await ReadStoredAsync(host, new(["movies"], query: "alpha"))).Items.Single();
            Assert.AreEqual(("https://img.test/601w.jpg", 1, "de"), (card.BackdropUrl, card.AvailableUnits, card.AudioLanguages.Single()));
            CollectionAssert.AreEqual(new[] { Genre.Action }, card.GenreIds);

            using var options = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/stored/options", new ReadDiscoverStoredOptionsDataV1(["anime"]));
            CollectionAssert.AreEqual(new[] { Genre.Action, Genre.Fantasy }, (await options.Content.ReadFromJsonAsync<DiscoverStoredOptionsV1>())!.GenreIds);

            await host.Fixture.RunSqlAsync("INSERT INTO \"ProfileMediaRules\" (\"ProfileId\", \"MediaSubtypeId\", \"IsBlocked\") VALUES (101, 1, TRUE)");
            await Is("", new(["anime"]));
            Assert.IsEmpty(tmdb.Requests);
            Assert.AreEqual(0, aniList.Variables.Count);
        }

        [TestMethod]
        public async Task Stored_PagesOfAFewThousandTitles_NeverRepeatOne_AndReportTheirTime()
        {
            await using var host = await CreateHostAsync();
            await host.Fixture.RunSqlAsync("""
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'LocalDiscovery';
                UPDATE "ExternalWorkSyncs" SET "CompletedAt" = now() WHERE "Namespace" = 'tmdb_movie';
                INSERT INTO "Works" ("Id", "CatalogNamespace", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "ImageUrl", "Popularity", "Rating", "GenreIds")
                    SELECT 10000 + n, 'tmdb_movie', 1, 'Title ' || n, 1950 + n % 70, 'https://img.test/' || n || '.jpg', n % 500, (n % 90) / 10.0, ARRAY[(1 + n % 20)::smallint]
                    FROM generate_series(1, 6000) AS n;
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "Id", 'tmdb_movie', "Id"::text FROM "Works" WHERE "Id" > 10000;
                ANALYZE;
                """);
            var seen = new HashSet<long>();
            foreach (var (label, data) in new (string, ReadDiscoverStoredDataV1)[]
            {
                ("page 1", new(["movies"])), ("page 2", new(["movies"], page: 2)), ("page 100", new(["movies"], page: 100)),
                ("genre and rating", new(["movies"], genreIds: [Genre.Action], minimumRating: 5m, discoverSortId: DiscoverSort.Score)),
                ("title reversed", new(["movies"], discoverSortId: DiscoverSort.Title, isReversed: true)),
            })
            {
                var started = Stopwatch.GetTimestamp();
                var items = (await ReadStoredAsync(host, data)).Items;
                TestContext.WriteLine($"{label}: {items.Count} titles in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms");
                Assert.AreEqual(ReadDiscoverStoredDataV1.PageSize, items.Count, label);
                if (label.StartsWith("page", StringComparison.Ordinal)) Assert.IsTrue(items.All(item => seen.Add(item.Id)), label);
            }
        }
    }
}
