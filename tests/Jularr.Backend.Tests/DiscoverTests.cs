using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Provider.V1;
using AdminMedia = Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.System.Media.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Integrations.Logic.AniList;
using Jularr.Integrations.Logic.Tmdb;
using Jularr.Integrations.Logic.Tvdb;
using Jularr.Integrations.Data.Tmdb;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed partial class DiscoverTests
    {
        private const string Token = "eyJ-discover-token";
        public TestContext TestContext { get; set; } = null!;

        [TestMethod]
        public async Task Catalog_CachedRankings_RefreshKnownWorksAndStillCheckProfileAccess()
        {
            var provider = new FakeAniList();
            await using var host = await CreateHostAsync(anime: provider);
            foreach (var ranking in new[] { DiscoverFeedType.Top100, DiscoverFeedType.Season })
            {
                using var first = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Series, ranking, MediaSubtype.Anime));
                Assert.AreEqual(HttpStatusCode.OK, first.StatusCode, await first.Content.ReadAsStringAsync());
                var shown = (await first.Content.ReadFromJsonAsync<BaseDataList<DiscoverCatalogItemV1>>())!.Single();
                Assert.AreEqual(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'anilist' AND \"Value\" = '21'"), shown.WorkId,
                    "Both rankings list the one catalog Work of the season.");
                Assert.AreEqual(MediaStateType.NotRequested, shown.MediaStateTypeId);
            }
            var requests = provider.Requests;
            provider.IsUnavailable = true;
            var workId = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'anilist' AND \"Value\" = '21'"))!;
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "Value", "IsManual") VALUES ({workId}, 'Poster', '/api/v1/covers/works/{workId}/poster?v=1', TRUE);
                INSERT INTO "WantedItems" ("WorkId") VALUES ({workId});
                """);
            foreach (var ranking in new[] { DiscoverFeedType.Top100, DiscoverFeedType.Season })
            {
                using var cached = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Series, ranking, MediaSubtype.Anime));
                Assert.AreEqual(HttpStatusCode.OK, cached.StatusCode, await cached.Content.ReadAsStringAsync());
                var item = (await cached.Content.ReadFromJsonAsync<BaseDataList<DiscoverCatalogItemV1>>())!.Single();
                Assert.AreEqual(workId, item.WorkId);
                Assert.AreEqual(MediaStateType.Requested, item.MediaStateTypeId, "The state is the library's of now, not the one the list was kept with.");
                Assert.AreEqual($"/api/v1/covers/works/{workId}/poster?v=1", item.PosterUrl);
            }
            Assert.AreEqual(requests, provider.Requests, "Warm rankings must not ask the unavailable provider.");
            await host.Fixture.RunSqlAsync("INSERT INTO \"ProfileMediaRules\" (\"ProfileId\", \"MediaSubtypeId\", \"IsBlocked\") VALUES (101, 1, TRUE)");
            using var blocked = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Series, DiscoverFeedType.Top100, MediaSubtype.Anime));
            Assert.AreEqual(HttpStatusCode.NotFound, blocked.StatusCode, await blocked.Content.ReadAsStringAsync());
            Assert.AreEqual(requests, provider.Requests);
        }

        [TestMethod]
        public async Task Catalog_TrendingOfMoreThanAHundredKnownWorks_AnswersThemAll()
        {
            // Without a kept page the trending list is the catalog's Works by their rank, up to 500: their states are read a hundred at a time, never refused.
            await using var host = await CreateHostAsync();
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "CatalogNamespace", "MediaTypeId", "CanonicalTitle", "TrendingRank")
                SELECT 90000 + i, 'openlibrary', 3, 'Book ' || i, i FROM generate_series(1, 150) AS i;
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT 90000 + i, 'openlibrary', 'OL' || i || 'W' FROM generate_series(1, 150) AS i;
                """);
            using var feed = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Book, DiscoverFeedType.Trending));
            Assert.AreEqual(HttpStatusCode.OK, feed.StatusCode, await feed.Content.ReadAsStringAsync());
            var items = (await feed.Content.ReadFromJsonAsync<BaseDataList<DiscoverCatalogItemV1>>())!;
            Assert.AreEqual(150, items.Count);
            Assert.AreEqual(90001L, items[0].WorkId);
            Assert.IsTrue(items.All(item => item.MediaStateTypeId == MediaStateType.NotRequested));
        }

        [TestMethod]
        public async Task AdminImport_MonitorWithAndWithoutSearchNow_StartsTheTargetNowOrADayLater()
        {
            await using var host = await CreateHostAsync(tvdb: new FakeTvdb());

            // Adding like Sonarr: a monitored target; without "search now" its first search waits a day.
            using var added = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new AdminMedia.ImportMetadataWorkDataV1(MediaType.Movie, "603", monitor: true));
            Assert.AreEqual(HttpStatusCode.OK, added.StatusCode, await added.Content.ReadAsStringAsync());
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"WantedItems\" WHERE NOT \"IsPaused\""));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"NextSearchAt\" > now() + interval '23 hours' FROM \"WantedItems\""));

            // Without monitoring, adding stays as before.
            await host.Fixture.RunSqlAsync("DELETE FROM \"WantedItems\"");
            using var plain = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new AdminMedia.ImportMetadataWorkDataV1(MediaType.Movie, "603"));
            Assert.AreEqual(HttpStatusCode.OK, plain.StatusCode);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"WantedItems\""));

            // With "search now" the target is due at once.
            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new AdminMedia.ImportMetadataWorkDataV1(MediaType.Movie, "603", monitor: true, searchNow: true));
            Assert.AreEqual(HttpStatusCode.OK, searched.StatusCode);
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"NextSearchAt\" IS NULL FROM \"WantedItems\""));
        }

        [TestMethod]
        public async Task Catalog_AniListLists_AskForTheirSeasonCountryAndOrder_AndTheGridOffersEveryOrder()
        {
            var provider = new FakeAniList();
            await using var host = await CreateHostAsync(razor: true, anime: provider);
            var (season, year) = DiscoverScopes.Season(DateOnly.FromDateTime(DateTime.UtcNow), 1);
            foreach (var (type, subtype, feed, sort, expected) in new (MediaType, MediaSubtype, DiscoverFeedType, DiscoverSort?, string)[]
            {
                (MediaType.Series, MediaSubtype.Anime, DiscoverFeedType.NextSeason, null, $"\"sort\":[\"POPULARITY_DESC\"],\"season\":\"{DiscoverScopes.SeasonName(season)}\",\"seasonYear\":{year}"),
                (MediaType.Series, MediaSubtype.Anime, DiscoverFeedType.Popular, DiscoverSort.Favourites, "\"sort\":[\"FAVOURITES_DESC\"],\"adult\":false}"),
                (MediaType.Book, MediaSubtype.Manga, DiscoverFeedType.Manhwa, DiscoverSort.Added, "\"sort\":[\"ID_DESC\"],\"country\":\"KR\""),
                (MediaType.Book, MediaSubtype.LightNovel, DiscoverFeedType.Top100, DiscoverSort.Score, "\"sort\":[\"SCORE_DESC\"],\"adult\":false}")
            })
            {
                using var response = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(type, feed, subtype, 1, sort));
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                StringAssert.Contains(provider.Variables[^1], expected, feed.ToString());
            }

            // Manga has no seasons, the top 100 ends after five pages without asking, and an order the type lacks is refused.
            using var seasonal = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Book, DiscoverFeedType.Season, MediaSubtype.Manga));
            Assert.AreEqual(HttpStatusCode.BadRequest, seasonal.StatusCode);
            var asked = provider.Requests;
            using var beyond = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Series, DiscoverFeedType.Top100, MediaSubtype.Anime, 6));
            Assert.AreEqual(0, (await beyond.Content.ReadFromJsonAsync<BaseDataList<DiscoverCatalogItemV1>>())!.Count);
            Assert.AreEqual(asked, provider.Requests);
            using var films = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.Top, 1, DiscoverSort.Title));
            Assert.AreEqual(HttpStatusCode.BadRequest, films.StatusCode, "Without its whole catalog TMDB's list keeps its own order.");

            // The grid of a list offers AniList's orders, its own as the empty choice; the shelves have none.
            using var grid = await host.SendAsync(HttpMethod.Get, "/?type=anime&view=Popular&sort=score&handler=Results");
            var html = await grid.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, grid.StatusCode, html);
            StringAssert.Contains(html, "<option value=\"score\" selected=\"selected\">");
            StringAssert.Contains(html, "<option value=\"\">");
            StringAssert.Contains(html, "<option value=\"favourites\">");
            StringAssert.Contains(html, "href=\"/?type=anime&amp;view=Popular&amp;sort=score&amp;p=2\"");
            StringAssert.Contains(provider.Variables[^1], "SCORE_DESC");
            using var own = await host.SendAsync(HttpMethod.Get, "/?type=anime&view=Popular&sort=popularity");
            Assert.AreEqual("/?type=anime&view=Popular", own.Headers.Location?.OriginalString, "The list's own order needs no address of its own.");
            using var shelves = await host.SendAsync(HttpMethod.Get, "/?type=anime&sort=score");
            Assert.AreEqual("/?type=anime", shelves.Headers.Location?.OriginalString);
            using var landing = await host.SendAsync(HttpMethod.Get, "/?type=anime&handler=Recommendations");
            html = await landing.Content.ReadAsStringAsync();
            Assert.IsFalse(html.Contains("name=\"sort\"", StringComparison.Ordinal));
            StringAssert.Contains(html, "/?type=anime&amp;view=NextSeason");
        }

        [TestMethod]
        public async Task Catalog_ReadWholeAniList_AnswersItsListsAndEveryOrderLocally()
        {
            var provider = new FakeAniList();
            await using var host = await CreateHostAsync(anime: provider);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var (season, year) = DiscoverScopes.Season(today, 0);
            var (next, nextYear) = DiscoverScopes.Season(today, 1);
            await host.Fixture.RunSqlAsync($"""
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'LocalDiscovery';
                UPDATE "ExternalWorkSyncs" SET "CompletedAt" = now() WHERE "Namespace" = 'anilist';
                INSERT INTO "Works" ("Id", "CatalogNamespace", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleasedOn", "ImageUrl", "Popularity", "Rating", "Votes", "Favourites",
                    "Season", "SeasonYear", "CountryOfOrigin") VALUES
                    (9101, 'anilist', 2, 1, 'Bravo', '2026-10-01', 'https://img.test/101.jpg', 100, 7.0, 400, 5, {season}, {year}, 'JP'),
                    (9102, 'anilist', 2, 1, 'Alpha', '2027-01-10', 'https://img.test/102.jpg', 50, 9.0, 1000, 50, {next}, {nextYear}, 'JP'),
                    (9103, 'anilist', 2, 1, 'Charlie', '2010-04-01', 'https://img.test/103.jpg', 300, 8.0, 5000, 1, NULL, NULL, 'JP'),
                    (9201, 'anilist', 3, 2, 'Solo', '2018-03-04', 'https://img.test/201.jpg', 10, 8.5, 500, 3, NULL, NULL, 'KR'),
                    (9202, 'anilist', 3, 2, 'One', '1997-07-22', 'https://img.test/202.jpg', 900, 8.8, 9000, 90, NULL, NULL, 'JP');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES
                    (9101, 'anilist', '101'), (9102, 'anilist', '102'), (9103, 'anilist', '103'), (9201, 'anilist', '201'), (9202, 'anilist', '202');
                """);

            // The whole catalog answers AniList's shelves itself, but its trending lists, which stay AniList's own.
            using var read = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/shelves", new ReadDiscoverShelvesDataV1());
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            var shelves = (await read.Content.ReadFromJsonAsync<BaseDataList<DiscoverShelfV1>>())!.ToArray();
            string Shelf(string scope, DiscoverFeedType feed) => string.Join(",", shelves.Single(shelf => shelf.ScopeSlug == scope && shelf.DiscoverFeedTypeId == feed).CatalogItems.Select(item => item.ExternalId));
            Assert.IsFalse(shelves.Any(shelf => shelf.DiscoverFeedTypeId is DiscoverFeedType.Season or DiscoverFeedType.Trending && shelf.ScopeSlug is "anime" or "manga"));
            Assert.AreEqual("102", Shelf("anime", DiscoverFeedType.NextSeason));
            Assert.AreEqual("103,101,102", Shelf("anime", DiscoverFeedType.Popular));
            Assert.AreEqual("102,103,101", Shelf("anime", DiscoverFeedType.Top100));
            Assert.AreEqual("202,201", Shelf("manga", DiscoverFeedType.Popular));
            Assert.AreEqual("201", Shelf("manga", DiscoverFeedType.Manhwa));

            // Every order narrows like the list and sorts what it finds.
            foreach (var (feed, sort, expected) in new (DiscoverFeedType, DiscoverSort, string)[]
            {
                (DiscoverFeedType.Popular, DiscoverSort.Favourites, "102,101,103"),
                (DiscoverFeedType.Popular, DiscoverSort.Added, "103,102,101"),
                (DiscoverFeedType.Popular, DiscoverSort.Released, "102,101,103"),
                (DiscoverFeedType.Popular, DiscoverSort.Title, "102,101,103"),
                (DiscoverFeedType.Trending, DiscoverSort.Score, "102,103,101"),
                (DiscoverFeedType.Season, DiscoverSort.Title, "101")
            })
            {
                using var response = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Series, feed, MediaSubtype.Anime, 1, sort));
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                Assert.AreEqual(expected, string.Join(",", (await response.Content.ReadFromJsonAsync<BaseDataList<DiscoverCatalogItemV1>>())!.Select(item => item.ExternalId)), $"{feed} by {sort}");
            }
            Assert.AreEqual(0, provider.Requests, "A whole catalog never asks AniList.");
        }

        [TestMethod]
        public async Task Catalog_RankingPages_AskTheProviderForThatPage()
        {
            var provider = new FakeAniList();
            await using var host = await CreateHostAsync(razor: true, anime: provider);
            foreach (var (page, count) in new[] { (1, 1), (2, 0) })
            {
                using var response = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Series, DiscoverFeedType.Top100, MediaSubtype.Anime, page));
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                Assert.AreEqual(count, (await response.Content.ReadFromJsonAsync<BaseDataList<DiscoverCatalogItemV1>>())!.Count, "Page " + page);
            }
            CollectionAssert.AreEqual(new[] { 1, 2 }, provider.Pages, "Each page is the provider's own page, not the first again.");

            // The ranking's grid goes on while its page has titles, however few, and says where it ends; its shelf names its next page.
            using var first = await host.SendAsync(HttpMethod.Get, "/?type=anime&view=Top100&handler=Results");
            var html = await first.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, first.StatusCode, html);
            StringAssert.Contains(html, "data-discover-next=\"true\"");
            StringAssert.Contains(html, "href=\"/?type=anime&amp;view=Top100&amp;p=2\"");
            using var last = await host.SendAsync(HttpMethod.Get, "/?type=anime&view=Top100&p=2&handler=Results");
            html = await last.Content.ReadAsStringAsync();
            StringAssert.Contains(html, "class=\"discover-end\"");
            Assert.IsFalse(html.Contains("data-discover-next", StringComparison.Ordinal));
            // Anime's fifth list arrives with the second part of its shelves.
            using var shelves = await host.SendAsync(HttpMethod.Get, "/?type=anime&p=2&handler=Recommendations");
            StringAssert.Contains(await shelves.Content.ReadAsStringAsync(), "data-shelf-more=\"/?type=anime&amp;view=Top100&amp;p=2\"");

            // The shelves keep their own timings in front of the page's shell and data.
            StringAssert.Matches(string.Join(", ", shelves.Headers.GetValues("Server-Timing")), new Regex(@"^local;dur=[0-9]+, shelves;dur=[0-9]+, shell;dur=[0-9.]+, data;dur=[0-9.]+$"));
        }

        [TestMethod]
        public async Task Catalog_OldAnimeTrending_ReadsStoredTitleWithoutProviderRefresh()
        {
            var provider = new FakeAniList();
            await using var host = await CreateHostAsync(anime: provider);
            var input = new ReadDiscoverCatalogFeedDataV1(MediaType.Series, DiscoverFeedType.Trending, MediaSubtype.Anime);
            using var first = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", input);
            Assert.AreEqual(HttpStatusCode.OK, first.StatusCode, await first.Content.ReadAsStringAsync());
            await host.Fixture.RunSqlAsync("UPDATE \"Works\" SET \"FetchedAt\" = now() - interval '7 hours', \"CanonicalTitle\" = 'Kept stale season' WHERE \"CatalogNamespace\" = 'anilist'");
            provider.IsUnavailable = true;
            using var stale = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", input);
            Assert.AreEqual(HttpStatusCode.OK, stale.StatusCode, await stale.Content.ReadAsStringAsync());
            Assert.AreEqual("Kept stale season", (await stale.Content.ReadFromJsonAsync<BaseDataList<DiscoverCatalogItemV1>>())!.Single().Title);
            var requests = provider.Requests;
            using var cooldown = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", input);
            Assert.AreEqual(HttpStatusCode.OK, cooldown.StatusCode, await cooldown.Content.ReadAsStringAsync());
            Assert.AreEqual("Kept stale season", (await cooldown.Content.ReadFromJsonAsync<BaseDataList<DiscoverCatalogItemV1>>())!.Single().Title);
            Assert.AreEqual(requests, provider.Requests, "The provider cooldown must also apply to stale-cache reads.");
        }

        [TestMethod]
        public async Task Discover_FeedsSearchAndRequest_ResolveOneCanonicalWork()
        {
            await using var host = await CreateHostAsync(tvdb: new FakeTvdb());

            // Feeds come from TMDB with the viewer state of each title.
            using var feed = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.Trending));
            Assert.AreEqual(HttpStatusCode.OK, feed.StatusCode, await feed.Content.ReadAsStringAsync());
            var trending = (await feed.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Single();
            Assert.AreEqual(603, trending.TmdbId);
            Assert.AreEqual(MediaStateType.NotRequested, trending.MediaStateTypeId);
            Assert.AreEqual("https://image.tmdb.org/t/p/w500/poster.jpg", trending.PosterUrl);
            // A list a type lacks is refused.
            using var seriesSeason = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Series, DiscoverFeedType.Season));
            Assert.AreEqual(HttpStatusCode.BadRequest, seriesSeason.StatusCode);

            // The title shown is a Work already; the normal request asks for it, and its import fills the same Work.
            using var requested = await host.SendAsync(HttpMethod.Post, $"/api/v1/works/{trending.WorkId}/requests", new CreateRequestDataV1(1));
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            using var again = await host.SendAsync(HttpMethod.Post, $"/api/v1/works/{trending.WorkId}/requests", new CreateRequestDataV1(1));
            Assert.AreEqual(HttpStatusCode.OK, again.StatusCode);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Works\""));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionRequests\""));
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new AdminMedia.ImportMetadataWorkDataV1(MediaType.Movie, "603"));
            Assert.AreEqual(trending.WorkId, (await imported.Content.ReadFromJsonAsync<AdminMedia.WorkDetailsV1>())!.Id);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Works\""));
            Assert.AreEqual("A hacker learns the truth.", await host.ScalarAsync("SELECT \"Value\" FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Overview'"));
            Assert.AreEqual("1999-03-31", await host.ScalarAsync("SELECT \"ReleasedOn\"::text FROM \"Works\""));

            using var item = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.Trending));
            var details = (await item.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Single();
            Assert.AreEqual(MediaStateType.Requested, details.MediaStateTypeId);
            Assert.AreEqual(trending.WorkId, details.WorkId);

            // Search finds the local Work first and does not repeat it from TMDB.
            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/search", new SearchDiscoverDataV1("Matrix"));
            var results = (await searched.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.ToArray();
            Assert.AreEqual(details.WorkId, results[0].WorkId);
            Assert.AreEqual(1, results.Count(result => result.TmdbId == 603));
            Assert.IsTrue(results.Any(result => result.MediaTypeId == MediaType.Series && result.Title == "The Matrix Show"));

            // A request without a file stays out of the default library and appears through My requests.
            await host.Fixture.RunSqlAsync("INSERT INTO \"WantedItems\" (\"WorkId\") SELECT \"Id\" FROM \"Works\" ON CONFLICT (\"WorkId\", \"GamePlatformId\", \"IsAudiobook\") DO NOTHING");
            using var library = await host.SendAsync(HttpMethod.Get, "/api/v1/library?query=matr");
            Assert.AreEqual(HttpStatusCode.OK, library.StatusCode, await library.Content.ReadAsStringAsync());
            Assert.AreEqual(0, (await library.Content.ReadFromJsonAsync<PageResult<LibraryItemV1>>())!.Items.Count);
            using var ownRequests = await host.SendAsync(HttpMethod.Get, "/api/v1/library?query=matr&availabilityTypeIds=MyRequests");
            var entry = (await ownRequests.Content.ReadFromJsonAsync<PageResult<LibraryItemV1>>())!.Items.Single();
            Assert.AreEqual(MediaStateType.Requested, entry.MediaStateTypeId);
            Assert.AreEqual("https://image.tmdb.org/t/p/w500/poster.jpg", entry.PosterUrl);
        }

        [TestMethod]
        public async Task Catalog_KeepsWhatDiscoverLoaded_AndAnswersTrendingWithoutCheckingAge()
        {
            var tmdb = new FakeTmdb();
            await using var host = await CreateHostAsync(fake: tmdb, tvdb: new FakeTvdb());

            // A trending list is kept in its order; searches keep their titles too.
            using var feed = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.Trending));
            Assert.AreEqual(HttpStatusCode.OK, feed.StatusCode, await feed.Content.ReadAsStringAsync());
            Assert.AreEqual(1, await host.ScalarAsync("SELECT work.\"TrendingRank\" FROM \"Works\" AS work JOIN \"WorkExternalIdentities\" AS identity ON identity.\"WorkId\" = work.\"Id\" WHERE identity.\"Namespace\" = 'tmdb_movie' AND identity.\"Value\" = '603'"));
            Assert.AreEqual("https://image.tmdb.org/t/p/w1280/backdrop.jpg", await host.ScalarAsync("SELECT work.\"BackdropUrl\" FROM \"Works\" AS work JOIN \"WorkExternalIdentities\" AS identity ON identity.\"WorkId\" = work.\"Id\" WHERE identity.\"Namespace\" = 'tmdb_movie' AND identity.\"Value\" = '603'"));
            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/search", new SearchDiscoverDataV1("Matrix"));
            Assert.AreEqual(HttpStatusCode.OK, searched.StatusCode);
            Assert.AreEqual("The Matrix Show", await host.ScalarAsync("SELECT work.\"CanonicalTitle\" FROM \"Works\" AS work JOIN \"WorkExternalIdentities\" AS identity ON identity.\"WorkId\" = work.\"Id\" WHERE identity.\"Namespace\" = 'tvdb' AND identity.\"Value\" = '81189'"));
            Assert.AreEqual(DBNull.Value, await host.ScalarAsync("SELECT work.\"TrendingRank\" FROM \"Works\" AS work JOIN \"WorkExternalIdentities\" AS identity ON identity.\"WorkId\" = work.\"Id\" WHERE identity.\"Namespace\" = 'tvdb' AND identity.\"Value\" = '81189'"));

            // While the list is fresh the catalog answers, also for a catalog of its own (AniList).
            await host.Fixture.RunSqlAsync("UPDATE \"Works\" SET \"CanonicalTitle\" = 'The Matrix (kept)' WHERE \"Id\" = (SELECT \"WorkId\" FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'tmdb_movie' AND \"Value\" = '603')");
            using var again = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.Trending));
            Assert.AreEqual("The Matrix (kept)", (await again.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Single().Title);
            using var anime = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Series, DiscoverFeedType.Trending, MediaSubtype.Anime));
            Assert.AreEqual(HttpStatusCode.OK, anime.StatusCode, await anime.Content.ReadAsStringAsync());
            Assert.AreEqual(1, await host.ScalarAsync("SELECT work.\"TrendingRank\" FROM \"Works\" AS work JOIN \"WorkExternalIdentities\" AS identity ON identity.\"WorkId\" = work.\"Id\" WHERE identity.\"Namespace\" = 'anilist' AND identity.\"Value\" = '21' AND work.\"MediaSubtypeId\" IS NOT NULL"));
            await host.Fixture.RunSqlAsync("UPDATE \"Works\" SET \"CanonicalTitle\" = 'Season 2 (kept)' WHERE \"CatalogNamespace\" = 'anilist'");
            using var animeAgain = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Series, DiscoverFeedType.Trending, MediaSubtype.Anime));
            Assert.AreEqual("Season 2 (kept)", (await animeAgain.Content.ReadFromJsonAsync<BaseDataList<DiscoverCatalogItemV1>>())!.Single().Title);
            await TimeWarmReadsAsync("AniList trending; 0 local Works, 1 result", () => host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Series, DiscoverFeedType.Trending, MediaSubtype.Anime)));

            // Existing catalog entries remain usable without any provider call, regardless of age.
            await host.Fixture.RunSqlAsync("UPDATE \"Works\" SET \"FetchedAt\" = now() - interval '7 hours', \"TrendingRank\" = 1 WHERE \"CatalogNamespace\" = 'tvdb'");
            tmdb.IsUnavailable = true;
            using var stale = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Series, DiscoverFeedType.Trending));
            Assert.AreEqual(HttpStatusCode.OK, stale.StatusCode, await stale.Content.ReadAsStringAsync());
            Assert.AreEqual("The Matrix Show", (await stale.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Single().Title);
            Assert.IsFalse(tmdb.Requests.Any(request => request.AbsolutePath == "/3/trending/tv/week"));
        }

        [TestMethod]
        public async Task Catalog_WithoutTheCachingModule_KeepsNoListsAndAsksTheProviders()
        {
            var tmdb = new FakeTmdb();
            await using var host = await CreateHostAsync(fake: tmdb, tvdb: new FakeTvdb());
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'DiscoverCache'");
            using var feed = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.Trending));
            var shown = (await feed.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Single();
            Assert.AreEqual("The Matrix", shown.Title);
            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/search", new SearchDiscoverDataV1("Matrix"));
            Assert.IsTrue((await searched.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Any(item => item.Title == "The Matrix Show"));
            using var anime = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Series, DiscoverFeedType.Trending, MediaSubtype.Anime));
            Assert.AreEqual(HttpStatusCode.OK, anime.StatusCode, await anime.Content.ReadAsStringAsync());

            // Every title shown is a catalog Work its card opens; no list, order or trending rank is kept, and none of them is a library title.
            Assert.AreEqual(shown.WorkId, await host.ScalarAsync("SELECT \"WorkId\" FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'tmdb_movie' AND \"Value\" = '603'"));
            Assert.AreEqual(3L, await host.ScalarAsync("SELECT count(*) FROM \"Works\" WHERE \"DetailedAt\" IS NULL AND \"TrendingRank\" IS NULL"));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"WorkLibraryRelations\""));
            using var again = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.Trending));
            Assert.AreEqual(HttpStatusCode.OK, again.StatusCode, await again.Content.ReadAsStringAsync());
            Assert.AreEqual(shown.WorkId, (await again.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Single().WorkId);
            Assert.AreEqual(2, tmdb.Requests.Count(request => request.AbsolutePath == "/3/trending/movie/week"));
            Assert.AreEqual(3L, await host.ScalarAsync("SELECT count(*) FROM \"Works\""));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"ExternalWorkFeeds\""));
        }

        [TestMethod]
        public async Task CacheWorker_PreparesFeedsAndRecommendations_ReadsOverlayCurrentState_AndRetainsListsOnFailure()
        {
            var tmdb = new FakeTmdb();
            await using var host = await CreateHostAsync(fake: tmdb);
            await host.Fixture.RunSqlAsync("UPDATE \"MediaTypes\" SET \"IsEnabled\" = FALSE WHERE \"Id\" <> 1");
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new AdminMedia.ImportMetadataWorkDataV1(MediaType.Movie, "603"));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            var workId = (await imported.Content.ReadFromJsonAsync<AdminMedia.WorkDetailsV1>())!.Id;
            using var requested = await host.SendAsync(HttpMethod.Post, $"/api/v1/works/{workId}/requests", new CreateRequestDataV1(1));
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());

            async Task Refresh()
            {
                await using var scope = host.Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<RefreshDiscoverFeedsV1>().ExecuteAsync<UpdateResult>(new RefreshDiscoverFeedsParametersV1(), default);
            }
            await Refresh();
            Assert.AreEqual(5L, await host.ScalarAsync("SELECT count(*) FROM \"ExternalWorkFeeds\" WHERE \"RefreshedAt\" IS NOT NULL"));
            var calls = tmdb.Requests.Count;
            await Refresh();
            Assert.AreEqual(calls, tmdb.Requests.Count, "Lists that are not due must not be fetched again.");

            using var recommendations = await host.SendAsync(HttpMethod.Post, $"/api/v1/works/{workId}/recommendations");
            Assert.AreEqual(HttpStatusCode.OK, recommendations.StatusCode, await recommendations.Content.ReadAsStringAsync());
            var recommended = (await recommendations.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Single();
            Assert.AreEqual(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'tmdb_movie' AND \"Value\" = '604'"), recommended.WorkId);
            Assert.AreEqual(MediaStateType.NotRequested, recommended.MediaStateTypeId);
            using var next = await host.SendAsync(HttpMethod.Post, $"/api/v1/works/{recommended.WorkId}/requests", new CreateRequestDataV1(1));
            Assert.AreEqual(HttpStatusCode.OK, next.StatusCode, await next.Content.ReadAsStringAsync());
            var afterRequest = tmdb.Requests.Count;
            using var updated = await host.SendAsync(HttpMethod.Post, $"/api/v1/works/{workId}/recommendations");
            Assert.AreEqual(HttpStatusCode.OK, updated.StatusCode, await updated.Content.ReadAsStringAsync());
            var item = (await updated.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Single();
            Assert.AreEqual(recommended.WorkId, item.WorkId);
            Assert.AreEqual(MediaStateType.Requested, item.MediaStateTypeId, "Private viewer state must be read again, not persisted with public recommendations.");
            Assert.AreEqual(afterRequest, tmdb.Requests.Count);

            await TimeWarmReadsAsync("Recommendations; 2 local Works, 1 result", () => host.SendAsync(HttpMethod.Post, $"/api/v1/works/{workId}/recommendations"));
            await TimeWarmReadsAsync("TMDB top; 2 local Works, 1 result", () => host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.Top)));
            Assert.AreEqual(afterRequest, tmdb.Requests.Count);

            // An empty answer is no outage: the pass keeps the last lists, does not fail and asks again only after a pause.
            const string Postponed = "SELECT count(*) FROM \"ExternalWorkFeeds\" WHERE \"RetryAfter\" > now() + interval '14 minutes'";
            await host.Fixture.RunSqlAsync("UPDATE \"ExternalWorkFeeds\" SET \"RefreshedAt\" = now() - interval '13 hours'");
            tmdb.AnswersEmpty = true;
            await Refresh();
            Assert.AreEqual(5L, await host.ScalarAsync(Postponed));
            tmdb.AnswersEmpty = false;

            // An outage fails the pass once; the lists wait before they are asked again instead of failing every pass.
            await host.Fixture.RunSqlAsync("UPDATE \"ExternalWorkFeeds\" SET \"RetryAfter\" = now() - interval '1 minute'");
            tmdb.IsUnavailable = true;
            await Assert.ThrowsExactlyAsync<ServiceUnavailableException>(Refresh);
            Assert.AreEqual(5L, await host.ScalarAsync(Postponed));
            var asked = tmdb.Requests.Count;
            await Refresh();
            Assert.AreEqual(asked, tmdb.Requests.Count);
            using var old = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.Top));
            Assert.AreEqual(HttpStatusCode.OK, old.StatusCode, await old.Content.ReadAsStringAsync());
            Assert.AreEqual("The Matrix", (await old.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Single().Title);

            // The five kept lists remain; the requested sequel's recommendations, first asked during the empty answers, are kept empty.
            Assert.AreEqual(6L, await host.ScalarAsync("SELECT count(*) FROM \"ExternalWorkFeeds\" WHERE \"RefreshedAt\" IS NOT NULL"));
        }

        [TestMethod]
        public async Task FeedRefresh_DetailsTheTitlesOfEveryDiscoverListAhead_OnlyWhileTheSwitchIsOn()
        {
            var tmdb = new FakeTmdb();
            await using var host = await CreateHostAsync(fake: tmdb);
            await host.Fixture.RunSqlAsync("UPDATE \"MediaTypes\" SET \"IsEnabled\" = FALSE WHERE \"Id\" <> 1");
            async Task Refresh()
            {
                await using var scope = host.Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<RefreshDiscoverFeedsV1>().ExecuteAsync<UpdateResult>(new RefreshDiscoverFeedsParametersV1(), default);
            }
            int Details(string id) => tmdb.Requests.Count(request => request.AbsolutePath == "/3/movie/" + id);

            // Off: the four film lists are kept and their title stays a catalog row without details.
            await Refresh();
            Assert.AreEqual(4L, await host.ScalarAsync("SELECT count(*) FROM \"ExternalWorkFeeds\" WHERE \"RefreshedAt\" IS NOT NULL AND \"SourceValue\" IS NULL"));
            const string Matrix = "SELECT work.\"DetailedAt\" IS NOT NULL FROM \"Works\" AS work JOIN \"WorkExternalIdentities\" AS identity ON identity.\"WorkId\" = work.\"Id\" WHERE identity.\"Namespace\" = 'tmdb_movie' AND identity.\"Value\" = '603'";
            Assert.AreEqual(false, await host.ScalarAsync(Matrix));
            Assert.AreEqual(0, Details("603"));

            // On: the next pass details it once through the one detail path, although someone uses Jularr (TMDB does not wait).
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceSettings\" SET \"DetailsDiscoverAhead\" = TRUE");
            await Refresh();
            Assert.AreEqual(true, await host.ScalarAsync(Matrix));
            Assert.AreEqual(1, Details("603"));
            Assert.AreEqual("A hacker learns the truth.", await host.ScalarAsync("SELECT \"Value\" FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Overview'"));

            // The detailed title now has recommendations; they are no Discover list and stay without details.
            await Refresh();
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"ExternalWorkFeeds\" WHERE \"RefreshedAt\" IS NOT NULL AND \"SourceValue\" = '603'"));
            Assert.AreEqual(1, Details("603"));
            Assert.AreEqual(0, Details("604"));

            // A catalog that waits while Jularr is used details nothing while it is used.
            await host.Fixture.RunSqlAsync("""
                UPDATE "ExternalWorkSyncs" SET "PausesWhileUsed" = TRUE WHERE "Namespace" = 'tmdb_movie';
                UPDATE "Works" SET "DetailedAt" = NULL WHERE "Id" = (SELECT "WorkId" FROM "WorkExternalIdentities" WHERE "Namespace" = 'tmdb_movie' AND "Value" = '603');
                """);
            using var used = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/catalog/syncs");
            await Refresh();
            Assert.AreEqual(false, await host.ScalarAsync(Matrix));
            Assert.AreEqual(1, Details("603"));

            // The switch is a sub-option of the Caching module: without the module no list is kept and nothing is detailed ahead.
            await host.Fixture.RunSqlAsync("""
                UPDATE "ExternalWorkSyncs" SET "PausesWhileUsed" = FALSE;
                UPDATE "InstanceModules" SET "IsEnabled" = FALSE WHERE "Key" = 'DiscoverCache';
                """);
            await Assert.ThrowsExactlyAsync<System.Security.SecurityException>(Refresh);
            Assert.AreEqual(false, await host.ScalarAsync(Matrix));
            Assert.AreEqual(1, Details("603"));
        }

        [TestMethod]
        public async Task Work_ACatalogTitleWithoutDetails_ShowsWhatItsCatalogKeeps()
        {
            var tmdb = new FakeTmdb();
            await using var host = await CreateHostAsync(fake: tmdb);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "Overview", "ImageUrl", "BackdropUrl", "IsAdult", "CatalogNamespace") VALUES
                    (901, 3, 'A Book', 1965, 'A long description of the book.', 'https://img.test/book.jpg', 'https://img.test/book-wide.jpg', FALSE, 'openlibrary');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (901, 'openlibrary', 'OL1W');
                """);

            // No provider is asked: the Work, which also answers its hover preview, shows what the catalog keeps; a Work that does not exist has nothing.
            using var local = await host.SendAsync(HttpMethod.Get, "/api/v1/works/901");
            Assert.AreEqual(HttpStatusCode.OK, local.StatusCode, await local.Content.ReadAsStringAsync());
            var work = (await local.Content.ReadFromJsonAsync<Jularr.Backend.Data.User.Media.V1.WorkDetailsV1>())!;
            Assert.AreEqual(("A Book", (int?)1965), (work.CanonicalTitle, work.ReleaseYear));
            Assert.AreEqual("A long description of the book.", work.Overview);
            Assert.AreEqual(("https://img.test/book.jpg", "https://img.test/book-wide.jpg"), (work.PosterUrl, work.BackdropUrl));
            using var unknown = await host.SendAsync(HttpMethod.Get, "/api/v1/works/999999");
            Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);
            Assert.AreEqual(0, tmdb.Requests.Count);

            // A fact of the Work's own comes before the catalog's text.
            await host.Fixture.RunSqlAsync("INSERT INTO \"WorkMetadataFacts\" (\"WorkId\", \"FactKey\", \"Value\", \"IsManual\") VALUES (901, 'Overview', 'Written by a person.', TRUE)");
            using var edited = await host.SendAsync(HttpMethod.Get, "/api/v1/works/901");
            Assert.AreEqual("Written by a person.", (await edited.Content.ReadFromJsonAsync<Jularr.Backend.Data.User.Media.V1.WorkDetailsV1>())!.Overview);
        }

        [TestMethod]
        public async Task Feed_AProviderThatJustFailed_IsNotAskedAgainAtOnce()
        {
            var tmdb = new FakeTmdb { IsUnavailable = true };
            await using var host = await CreateHostAsync(fake: tmdb);
            using var first = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.Top));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, first.StatusCode);
            var asked = tmdb.Requests.Count;
            Assert.IsTrue(asked > 0);

            // The next shelves of the page do not wait for it again, even while it answers again; the memory is short.
            tmdb.IsUnavailable = false;
            using var second = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.New));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, second.StatusCode);
            Assert.AreEqual(asked, tmdb.Requests.Count);
        }

        [TestMethod]
        public async Task Catalog_ReadWhole_TrendingTiesKeepExactPageBoundaries()
        {
            await using var host = await CreateHostAsync();
            await host.Fixture.RunSqlAsync("""
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'LocalDiscovery';
                UPDATE "ExternalWorkSyncs" SET "CompletedAt" = now() WHERE "Namespace" = 'tmdb_movie';
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ImageUrl", "TrendingRank", "CatalogNamespace")
                SELECT 1000 + n, 1, 'Tied title ' || n, 'https://img.test/' || n || '.jpg', CASE WHEN n <= 30 THEN 1 ELSE 2 END, 'tmdb_movie'
                FROM generate_series(1, 45) n ORDER BY n DESC;
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT 1000 + n, 'tmdb_movie', n::text FROM generate_series(1, 45) n;
                """);
            for (var page = 1; page <= 4; page++)
            {
                using var response = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.Trending, page));
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                var rows = (await response.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!;
                var expected = Enumerable.Range((page - 1) * 20 + 1, Math.Max(0, Math.Min(20, 45 - (page - 1) * 20))).ToArray();
                CollectionAssert.AreEqual(expected, rows.Select(row => row.TmdbId).ToArray());
            }
        }

        [TestMethod]
        public async Task Catalog_ReadWhole_PreservesIdentityStateOwnedCoverAndBlockedWorkScope()
        {
            await using var host = await CreateHostAsync();
            await host.Fixture.RunSqlAsync("""
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'LocalDiscovery';
                UPDATE "ExternalWorkSyncs" SET "CompletedAt" = now() WHERE "Namespace" = 'anilist';
                INSERT INTO "ExternalWorkSyncs" ("Namespace", "RequestsPerMinute", "CompletedAt") VALUES ('openlibrary', 20, now());
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle") VALUES
                    (100, 3, NULL, 'Owned book'), (101, 3, 3, 'Blocked novel'), (102, 2, 1, 'Anime work'), (103, 2, 1, 'Anime season');
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") VALUES (100, 102, 1, 1), (101, 103, 1, 1);
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (100, 'openlibrary', 'owned'), (101, 'openlibrary', 'blocked'), (102, 'anilist', 'direct');
                INSERT INTO "WorkUnitExternalIdentities" ("WorkUnitId", "Namespace", "Value") VALUES (100, 'anilist', 'direct'), (101, 'anilist', 'season');
                INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "Value", "IsManual") VALUES
                    (100, 'Poster', '/api/v1/covers/works/100/poster?v=1', TRUE), (101, 'Poster', '/api/v1/covers/works/101/poster?v=1', TRUE),
                    (102, 'Poster', '/api/v1/covers/works/102/poster?v=1', TRUE), (103, 'Poster', '/api/v1/covers/works/103/poster?v=1', TRUE);
                INSERT INTO "WantedItems" ("WorkId") VALUES (100), (102), (103);
                INSERT INTO "ProfileMediaRules" ("ProfileId", "MediaSubtypeId", "IsBlocked") VALUES (101, 3, TRUE);
                UPDATE "Works" SET "CatalogNamespace" = 'openlibrary', "ImageUrl" = 'https://img.test/owned.jpg', "TrendingRank" = 1 WHERE "Id" = 100;
                UPDATE "Works" SET "CatalogNamespace" = 'openlibrary', "ImageUrl" = 'https://img.test/blocked.jpg', "TrendingRank" = 2 WHERE "Id" = 101;
                UPDATE "Works" SET "CatalogNamespace" = 'anilist', "ImageUrl" = 'https://img.test/direct.jpg', "TrendingRank" = 1 WHERE "Id" = 102;
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ImageUrl", "TrendingRank", "CatalogNamespace") VALUES (104, 3, 'Unknown book', 'https://img.test/unknown.jpg', 3, 'openlibrary');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (104, 'openlibrary', 'unknown');
                """);
            using var books = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Book, DiscoverFeedType.Trending));
            Assert.AreEqual(HttpStatusCode.OK, books.StatusCode, await books.Content.ReadAsStringAsync());
            var bookItems = (await books.Content.ReadFromJsonAsync<BaseDataList<DiscoverCatalogItemV1>>())!;
            CollectionAssert.AreEqual(new long?[] { 100, 104 }, bookItems.Select(item => item.WorkId).ToArray(), "The blocked light novel is no book of the profile's shelf.");
            Assert.AreEqual(MediaStateType.Requested, bookItems[0].MediaStateTypeId);
            Assert.AreEqual("/api/v1/covers/works/100/poster?v=1", bookItems[0].PosterUrl);
            Assert.AreEqual(MediaStateType.NotRequested, bookItems[1].MediaStateTypeId);
            Assert.AreEqual("https://img.test/unknown.jpg", bookItems[1].PosterUrl);

            using var anime = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Series, DiscoverFeedType.Trending, MediaSubtype.Anime));
            Assert.AreEqual(HttpStatusCode.OK, anime.StatusCode, await anime.Content.ReadAsStringAsync());
            var animeItems = (await anime.Content.ReadFromJsonAsync<BaseDataList<DiscoverCatalogItemV1>>())!;
            Assert.AreEqual(102L, animeItems[0].WorkId, "A Work and its season carrying the same provider identity must not duplicate the card.");
            Assert.AreEqual(1, animeItems.Count(item => item.WorkId == 102));
            Assert.AreEqual("/api/v1/covers/works/102/poster?v=1", animeItems[0].PosterUrl);
        }

        [TestMethod]
        public async Task Catalog_ReadWhole_AnimeTrendingListsStayAniListsOwn_WithANewSeasonOfASeries()
        {
            var aniList = new FakeAniList();
            await using var host = await CreateHostAsync(anime: aniList);
            // AniList's catalog read whole, with only a stale trend; the series holds the season AniList ranks.
            await host.Fixture.RunSqlAsync("""
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'LocalDiscovery';
                UPDATE "ExternalWorkSyncs" SET "CompletedAt" = now() WHERE "Namespace" = 'anilist';
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ImageUrl", "TrendingRank", "CatalogNamespace") VALUES
                    (900, 2, 1, 'Stale trend', 'https://img.test/stale.jpg', 1, 'anilist');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (900, 'anilist', '900');
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleaseYear", "DetailedAt", "CatalogNamespace") VALUES
                    (950, 2, 1, 'The Matrix Show', 2020, now(), 'tvdb');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (950, 'tvdb', '81189');
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") VALUES (950, 950, 1, 1), (951, 950, 1, 2);
                INSERT INTO "WorkUnitExternalIdentities" ("WorkUnitId", "Namespace", "Value") VALUES (951, 'anilist', '21');
                """);

            // This season's list is AniList's, trending first: the new season opens its series there.
            using var season = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Series, DiscoverFeedType.Season, MediaSubtype.Anime));
            Assert.AreEqual(HttpStatusCode.OK, season.StatusCode, await season.Content.ReadAsStringAsync());
            var seasonItem = (await season.Content.ReadFromJsonAsync<BaseDataList<DiscoverCatalogItemV1>>())!.Single();
            Assert.AreEqual((950L, (int?)2), (seasonItem.WorkId, seasonItem.SeasonNumber));
            var asked = JsonDocument.Parse(aniList.Variables.Last()).RootElement;
            Assert.AreEqual("TRENDING_DESC", asked.GetProperty("sort")[0].GetString());
            Assert.IsTrue(asked.TryGetProperty("season", out _) && asked.TryGetProperty("seasonYear", out _));

            // The refresh keeps both trending lists over the whole catalog; the shelves of the start page leave them to these lists.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "ExternalWorkFeeds" ("Key", "Namespace", "MediaTypeId", "MediaSubtypeId", "DiscoverFeedTypeId", "Page", "RefreshedAt")
                VALUES ('anilist:trending-test', 'anilist', 2, 1, 1, 1, now() - interval '7 hours');
                """);
            await using (var read = new SqlContext(host.Fixture.Database))
            {
                await read.BeginAsync(SqlAccessMode.ReadOnly);
                var context = new LogicContext(read);
                var selection = new ExternalFeedRefreshData(DateTime.UtcNow, 50, [], new HashSet<string>(StringComparer.Ordinal) { "anilist" });
                Assert.IsTrue((await context.ReadDueExternalFeedsAsync(selection, default)).Any(feed => feed.Namespace == "anilist" && feed.DiscoverFeedTypeId == DiscoverFeedType.Trending));
                var missing = new ExternalFeedRefreshData(DateTime.UtcNow, 50, [new ExternalFeedData("anilist", MediaType.Series, MediaSubtype.Anime, DiscoverFeedType.Popular, 1, null, null),
                    new ExternalFeedData("anilist", MediaType.Series, MediaSubtype.Anime, DiscoverFeedType.NextSeason, 1, null, null)], new HashSet<string>(StringComparer.Ordinal) { "anilist" });
                Assert.IsEmpty(await context.ReadMissingExternalFeedsAsync(missing, default), "The other lists come from the whole catalog.");
            }

            using var shelves = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/shelves", new ReadDiscoverShelvesDataV1("anime"));
            var kept = (await shelves.Content.ReadFromJsonAsync<BaseDataList<DiscoverShelfV1>>())!;
            CollectionAssert.AreEquivalent(new[] { DiscoverFeedType.NextSeason, DiscoverFeedType.Popular, DiscoverFeedType.Top100 }, kept.Select(shelf => shelf.DiscoverFeedTypeId).ToArray());
        }

        [TestMethod]
        public async Task Catalog_ReadWhole_AnswersEveryShelfAndSuggestsWhileTyping()
        {
            var tmdb = new FakeTmdb();
            await using var host = await CreateHostAsync(fake: tmdb);
            await host.Fixture.RunSqlAsync("""
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'LocalDiscovery';
                UPDATE "ExternalWorkSyncs" SET "CompletedAt" = now() WHERE "Namespace" IN ('tmdb_movie', 'anilist');
                INSERT INTO "Works" ("Id", "CatalogNamespace", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleasedOn", "ImageUrl", "Popularity", "Rating", "Votes", "TrendingRank", "IsAdult") VALUES
                    (603, 'tmdb_movie', 1, NULL, 'The Matrix', '1999-03-31', 'https://img.test/603.jpg', 80, 8.7, 25000, 1, FALSE),
                    (604, 'tmdb_movie', 1, NULL, 'The Matrix Reloaded', '2003-05-15', 'https://img.test/604.jpg', 60, 7.0, 10000, NULL, FALSE),
                    (700, 'tmdb_movie', 1, NULL, 'Rated By Five', '2020-01-01', 'https://img.test/700.jpg', 1, 9.9, 5, NULL, FALSE),
                    (701, 'tmdb_movie', 1, NULL, 'Out Now', current_date - 10, 'https://img.test/701.jpg', 50, NULL, NULL, NULL, FALSE),
                    (702, 'tmdb_movie', 1, NULL, 'Out Soon', current_date + 30, 'https://img.test/702.jpg', 40, NULL, NULL, NULL, FALSE),
                    (703, 'tmdb_movie', 1, NULL, 'Matrix Adult', '2001-01-01', 'https://img.test/703.jpg', 90, 9.0, 9000, 2, TRUE),
                    (704, 'tmdb_movie', 1, NULL, 'Matrix Unread', NULL, NULL, 99, NULL, NULL, 3, FALSE),
                    (9021, 'anilist', 2, 1, 'The Matrix Anime', '2021-04-01', 'https://img.test/21.jpg', 5000, 8.0, 5000, 1, FALSE),
                    (9022, 'anilist', 2, 1, 'Matrix', '1990-01-01', 'https://img.test/22.jpg', 1, NULL, NULL, NULL, FALSE);
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES
                    (603, 'tmdb_movie', '603'), (604, 'tmdb_movie', '604'), (700, 'tmdb_movie', '700'), (701, 'tmdb_movie', '701'), (702, 'tmdb_movie', '702'), (703, 'tmdb_movie', '703'),
                    (704, 'tmdb_movie', '704'), (9021, 'anilist', '21'), (9022, 'anilist', '22'), (603, 'imdb', 'tt0133093'), (604, 'imdb', 'tt0234215');
                INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "Value", "IsManual") VALUES (603, 'Genres', 'Action, Science Fiction', TRUE);
                """);

            // The whole catalogs answer all their shelves at once; series still come from TMDB and are not among them.
            using var read = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/shelves", new ReadDiscoverShelvesDataV1());
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            var shelves = (await read.Content.ReadFromJsonAsync<BaseDataList<DiscoverShelfV1>>())!.ToArray();
            string Shelf(string scope, DiscoverFeedType feed) => string.Join(",", shelves.Single(shelf => shelf.ScopeSlug == scope && shelf.DiscoverFeedTypeId == feed) is var found
                ? found.Items.Select(item => item.TmdbId!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)).Concat(found.CatalogItems.Select(item => item.ExternalId)) : []);
            Assert.AreEqual("603", Shelf("movies", DiscoverFeedType.Trending));
            Assert.AreEqual("603,604", Shelf("movies", DiscoverFeedType.Top));
            Assert.AreEqual("701", Shelf("movies", DiscoverFeedType.New));
            Assert.AreEqual("702", Shelf("movies", DiscoverFeedType.Upcoming));
            Assert.IsFalse(shelves.Any(shelf => shelf.ScopeSlug == "series" || shelf.ScopeSlug == "anime" && shelf.DiscoverFeedTypeId == DiscoverFeedType.Trending));

            // The rating of the catalog travels with its title; a title without one carries none.
            Assert.AreEqual(8.7m, shelves.Single(shelf => shelf.ScopeSlug == "movies" && shelf.DiscoverFeedTypeId == DiscoverFeedType.Trending).Items.Single().Rating);
            Assert.IsNull(shelves.Single(shelf => shelf.ScopeSlug == "movies" && shelf.DiscoverFeedTypeId == DiscoverFeedType.New).Items.Single().Rating);
            Assert.AreEqual(8.0m, shelves.Single(shelf => shelf.ScopeSlug == "anime" && shelf.DiscoverFeedTypeId == DiscoverFeedType.Popular).CatalogItems.First(item => item.ExternalId == "21").Rating);
            Assert.IsFalse(tmdb.Requests.Any(request => request.AbsolutePath.StartsWith("/3/trending/movie", StringComparison.Ordinal)));

            // A browse page goes on in the catalog; a requested title carries its state.
            using var requested = await host.SendAsync(HttpMethod.Post, "/api/v1/works/603/requests", new CreateRequestDataV1(1));
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            using var top = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.Top));
            var topItems = (await top.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.ToArray();
            Assert.AreEqual(MediaStateType.Requested, topItems[0].MediaStateTypeId);
            Assert.AreEqual(8.7m, topItems[0].Rating);
            Assert.AreEqual(7.0m, topItems[1].Rating);
            CollectionAssert.AreEqual(new long[] { 603, 604 }, topItems.Select(item => item.WorkId).ToArray());
            using var nextPage = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.Top, 2));
            Assert.AreEqual(0, (await nextPage.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Count);

            // A whole catalog sorts its lists by what it holds; trending in another order reads the whole catalog.
            using var released = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.Top, 1, DiscoverSort.Released));
            CollectionAssert.AreEqual(new long[] { 604, 603 }, (await released.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Select(item => item.WorkId).ToArray());
            using var popular = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.Trending, 1, DiscoverSort.Popularity));
            CollectionAssert.AreEqual(new long[] { 603, 604, 701, 702, 700 }, (await popular.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Select(item => item.WorkId).ToArray());
            using var favourites = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Movie, DiscoverFeedType.Top, 1, DiscoverSort.Favourites));
            Assert.AreEqual(HttpStatusCode.BadRequest, favourites.StatusCode, "TMDB keeps no favourites.");
            using var scopes = await host.SendAsync(HttpMethod.Get, "/api/v1/discover/scopes");
            var listed = (await scopes.Content.ReadFromJsonAsync<BaseDataList<DiscoverScopeV1>>())!;
            CollectionAssert.AreEqual(new[] { DiscoverSort.Popularity, DiscoverSort.Score, DiscoverSort.Released, DiscoverSort.Title }, listed.Single(scope => scope.Slug == "movies").Sorts);
            Assert.AreEqual(0, listed.Single(scope => scope.Slug == "series").Sorts.Length);

            // Typed words suggest titles grouped by type: a title beginning with the text before a trending one, the type with the best match first,
            // then trending; adult and unread titles stay out, a requested title carries its state.
            using var suggested = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/suggestions", new SuggestDiscoverDataV1("matr"));
            Assert.AreEqual(HttpStatusCode.OK, suggested.StatusCode, await suggested.Content.ReadAsStringAsync());
            var suggestions = (await suggested.Content.ReadFromJsonAsync<BaseDataList<DiscoverSuggestionV1>>())!.ToArray();
            Assert.AreEqual("Matrix|The Matrix Anime|The Matrix|The Matrix Reloaded", string.Join("|", suggestions.Select(item => item.Title)));
            Assert.AreEqual("anime|anime|movies|movies", string.Join("|", suggestions.Select(item => item.ScopeSlug)));
            Assert.AreEqual(MediaStateType.Requested, suggestions[2].MediaStateTypeId);
            Assert.AreEqual("Action", suggestions[2].Genre);
            Assert.AreEqual(8.7m, suggestions[2].Rating);
            Assert.IsNull(suggestions[3].Genre);

            // The typed title itself comes first in its type.
            using var exact = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/suggestions", new SuggestDiscoverDataV1("the matrix"));
            Assert.AreEqual("The Matrix|The Matrix Reloaded|The Matrix Anime", string.Join("|", (await exact.Content.ReadFromJsonAsync<BaseDataList<DiscoverSuggestionV1>>())!.Select(item => item.Title)));
            using var narrowed = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/suggestions", new SuggestDiscoverDataV1("matrix rel", "movies"));
            Assert.AreEqual("The Matrix Reloaded", (await narrowed.Content.ReadFromJsonAsync<BaseDataList<DiscoverSuggestionV1>>())!.Single().Title);

            // Without full local discovery the shelves come from the providers again; without the Caching module nothing is suggested.
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'LocalDiscovery'");
            using var off = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/shelves", new ReadDiscoverShelvesDataV1());
            Assert.AreEqual(0, (await off.Content.ReadFromJsonAsync<BaseDataList<DiscoverShelfV1>>())!.Count);
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'DiscoverCache'");
            using var none = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/suggestions", new SuggestDiscoverDataV1("matr"));
            Assert.AreEqual(0, (await none.Content.ReadFromJsonAsync<BaseDataList<DiscoverSuggestionV1>>())!.Count);
        }

        [TestMethod]
        public async Task Franchise_TmdbCollection_ListsTheVisibleTitles()
        {
            await using var host = await CreateHostAsync(razor: true);
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new AdminMedia.ImportMetadataWorkDataV1(MediaType.Movie, "603"));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            var workId = (await imported.Content.ReadFromJsonAsync<AdminMedia.WorkDetailsV1>())!.Id;
            using var requested = await host.SendAsync(HttpMethod.Post, $"/api/v1/works/{workId}/requests", new CreateRequestDataV1(1));
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            var franchiseId = (long)(await host.ScalarAsync("SELECT \"FranchiseId\" FROM \"Works\" WHERE \"Id\" = " + workId))!;
            Assert.AreEqual("The Matrix Collection", await host.ScalarAsync("SELECT franchise.\"Name\" FROM \"Franchises\" AS franchise JOIN \"FranchiseExternalIdentities\" AS identity ON identity.\"FranchiseId\" = franchise.\"Id\" WHERE identity.\"Namespace\" = 'tmdb' AND identity.\"Value\" = '2344'"));

            // The series lists its titles and the details link to it.
            using var series = await host.SendAsync(HttpMethod.Get, "/api/v1/franchises/" + franchiseId + "/works");
            Assert.AreEqual(HttpStatusCode.OK, series.StatusCode, await series.Content.ReadAsStringAsync());
            Assert.AreEqual(workId, (await series.Content.ReadFromJsonAsync<PageResult<LibraryItemV1>>())!.Items.Single().Id);
            using var page = await host.SendAsync(HttpMethod.Get, "/Franchise/" + franchiseId);
            StringAssert.Contains(await page.Content.ReadAsStringAsync(), "The Matrix Collection");
            using var details = await host.SendAsync(HttpMethod.Get, "/Details/" + workId);
            StringAssert.Contains(await details.Content.ReadAsStringAsync(), "/Franchise/" + franchiseId);

            // With another title in the series, the details show the series as related works.
            await host.Fixture.RunSqlAsync("INSERT INTO \"Works\" (\"MediaTypeId\", \"CanonicalTitle\", \"ReleaseYear\", \"FranchiseId\") VALUES (1, 'The Matrix Revolutions', 2003, " + franchiseId + ")");
            using var related = await host.SendAsync(HttpMethod.Get, "/Details/" + workId);
            var relatedHtml = await related.Content.ReadAsStringAsync();
            StringAssert.Contains(relatedHtml, "The Matrix Revolutions");
            StringAssert.Contains(relatedHtml, "href=\"/Franchise/" + franchiseId + "\"");

            // Switched off, neither the series nor the link remain.
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'Franchises'");
            using var off = await host.SendAsync(HttpMethod.Get, "/api/v1/franchises/" + franchiseId);
            Assert.AreEqual(HttpStatusCode.Forbidden, off.StatusCode);
            using var plain = await host.SendAsync(HttpMethod.Get, "/Details/" + workId);
            Assert.IsFalse((await plain.Content.ReadAsStringAsync()).Contains("/Franchise/", StringComparison.Ordinal));
        }

        [TestMethod]
        public async Task Details_TmdbMovie_ShowsLengthGenresTrailerAndPeople()
        {
            await using var host = await CreateHostAsync(razor: true);
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new AdminMedia.ImportMetadataWorkDataV1(MediaType.Movie, "603"));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            var workId = (await imported.Content.ReadFromJsonAsync<AdminMedia.WorkDetailsV1>())!.Id;

            // Cast before crew; crew keeps only key jobs.
            using var credits = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + workId + "/credits");
            Assert.AreEqual(HttpStatusCode.OK, credits.StatusCode, await credits.Content.ReadAsStringAsync());
            var people = (await credits.Content.ReadFromJsonAsync<BaseDataList<WorkCreditV1>>())!;
            CollectionAssert.AreEqual(new[] { "Keanu Reeves", "Lana Wachowski" }, people.Select(person => person.Name).ToArray());
            Assert.AreEqual(("https://image.tmdb.org/t/p/w185/neo.jpg", "Neo", PersonRole.Actor), (people[0].ImageUrl, people[0].Credit, people[0].PersonRoleId));
            Assert.AreEqual((PersonRole.Director, "Director"), (people[1].PersonRoleId, people[1].Credit));

            // A new import keeps each person, found again by their TMDB id.
            using var again = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new AdminMedia.ImportMetadataWorkDataV1(MediaType.Movie, "603"));
            Assert.AreEqual(HttpStatusCode.OK, again.StatusCode, await again.Content.ReadAsStringAsync());
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"People\""));
            Assert.AreEqual(people[0].PersonId, await host.ScalarAsync("SELECT \"PersonId\" FROM \"PersonExternalIdentities\" WHERE \"Namespace\" = 'tmdb' AND \"Value\" = '6384'"));

            using var details = await host.SendAsync(HttpMethod.Get, "/Details/" + workId);
            var html = await details.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, details.StatusCode, html);
            StringAssert.Contains(html, "136 min");
            StringAssert.Contains(html, "Action, Science Fiction");
            StringAssert.Contains(html, "Village Roadshow");
            StringAssert.Contains(html, "https://www.youtube.com/watch?v=vKQi3bBA1y8");
            StringAssert.Contains(html, "Neo");
            StringAssert.Contains(html, "Director");

            // Similar titles from TMDB are catalog Works and lead to their page.
            StringAssert.Contains(html, "The Matrix Reloaded");
            var similar = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'tmdb_movie' AND \"Value\" = '604'"))!;
            StringAssert.Contains(html, "href=\"/Details/" + similar + "\"");
            Assert.IsFalse(html.Contains("/Discover/movies/", StringComparison.Ordinal));
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public async Task Series_TmdbListsGiveTheOrder_EachEntryIsItsTheTvdbSeries_AndOneWithoutIsLeftOut(bool caching)
        {
            var tmdb = new FakeTmdb { WithUnlinkedShow = true };
            await using var host = await CreateHostAsync(fake: tmdb, tvdb: new FakeTvdb());
            if (!caching) await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'DiscoverCache'");

            // TMDB names two series; the one TMDB links to TheTVDB is shown as TheTVDB's series with TMDB's id beside it, the other is left out.
            using var trending = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Series, DiscoverFeedType.Trending));
            Assert.AreEqual(HttpStatusCode.OK, trending.StatusCode, await trending.Content.ReadAsStringAsync());
            var shown = (await trending.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Single();
            Assert.AreEqual(("The Matrix Show", (int?)null), (shown.Title, shown.TmdbId));
            Assert.AreEqual("tvdb:81189 tmdb_tv:1399", await host.ScalarAsync($"""
                SELECT string_agg(identity."Namespace" || ':' || identity."Value", ' ' ORDER BY identity."Namespace" DESC) FROM "WorkExternalIdentities" AS identity WHERE identity."WorkId" = {shown.WorkId}
                """));
            Assert.AreEqual("tvdb", await host.ScalarAsync($"SELECT \"CatalogNamespace\" FROM \"Works\" WHERE \"Id\" = {shown.WorkId}"));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Works\""));

            // Another list finds the link on the Work, so TMDB is asked for it once; the cards of both lists are the same Work.
            using var top = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Series, DiscoverFeedType.Top));
            Assert.AreEqual(shown.WorkId, (await top.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Single().WorkId);
            Assert.AreEqual(1, tmdb.Requests.Count(request => request.AbsolutePath == "/3/tv/1399"));
            Assert.AreEqual(caching ? 2L : 0L, await host.ScalarAsync("SELECT count(*) FROM \"ExternalWorkFeeds\" WHERE \"Namespace\" = 'tmdb_tv'"));

            // A library series known only by TMDB's id is the same Work: it takes TheTVDB's id and no second Work appears.
            await host.Fixture.RunSqlAsync($"""
                DELETE FROM "WorkExternalIdentities" WHERE "WorkId" = {shown.WorkId} AND "Namespace" = 'tvdb';
                UPDATE "Works" SET "CatalogNamespace" = NULL WHERE "Id" = {shown.WorkId};
                DELETE FROM "ExternalWorkFeeds";
                """);
            using var linked = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/feed", new ReadDiscoverFeedDataV1(MediaType.Series, DiscoverFeedType.New));
            Assert.AreEqual(shown.WorkId, (await linked.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Single().WorkId);
            Assert.AreEqual(shown.WorkId, await host.ScalarAsync("SELECT \"WorkId\" FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'tvdb' AND \"Value\" = '81189'"));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Works\""));

            // Opening it takes TheTVDB's details into the same Work.
            using var opened = await host.SendAsync(HttpMethod.Post, "/api/v1/works/" + shown.WorkId + "/open");
            Assert.AreEqual(HttpStatusCode.OK, opened.StatusCode, await opened.Content.ReadAsStringAsync());
            Assert.AreEqual(24L, await host.ScalarAsync($"SELECT count(*) FROM \"WorkUnits\" WHERE \"WorkId\" = {shown.WorkId} AND \"WorkUnitTypeId\" = 2"));
        }

        [TestMethod]
        public async Task Series_SearchAsksTheTvdb_AndWithoutItsKeySaysSo_WhileFilmsStillWork()
        {
            var tvdb = new FakeTvdb();
            await using var host = await CreateHostAsync(tvdb: tvdb);

            // The series search is TheTVDB's; its result is a catalog title of TheTVDB in the instance language.
            using var series = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/search", new SearchDiscoverDataV1("Matrix", MediaType.Series));
            Assert.AreEqual(HttpStatusCode.OK, series.StatusCode, await series.Content.ReadAsStringAsync());
            var found = (await series.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Single();
            Assert.AreEqual(("The Matrix Show", 2020, "https://artworks.thetvdb.com/banners/show.jpg"), (found.Title, found.ReleaseYear, found.PosterUrl));
            Assert.AreEqual("tvdb:81189", await host.ScalarAsync($"SELECT \"CatalogNamespace\" || ':' || (SELECT \"Value\" FROM \"WorkExternalIdentities\" WHERE \"WorkId\" = {found.WorkId}) FROM \"Works\" WHERE \"Id\" = {found.WorkId}"));
            var asked = tvdb.Requests.Single(request => request.AbsolutePath == "/v4/search");
            Assert.AreEqual("series", QueryHelpers.ParseQuery(asked.Query)["type"].ToString());

            // Adding a series by hand searches TheTVDB too, with the year.
            using var admin = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/metadata/search", new AdminMedia.SearchMetadataDataV1(MediaType.Series, "Matrix", 2020));
            Assert.AreEqual(HttpStatusCode.OK, admin.StatusCode, await admin.Content.ReadAsStringAsync());
            var entry = (await admin.Content.ReadFromJsonAsync<BaseDataList<AdminMedia.MetadataSearchResultV1>>())!.Single();
            Assert.AreEqual(("tvdb", "81189"), (entry.Namespace, entry.ExternalId));
            Assert.AreEqual("2020", QueryHelpers.ParseQuery(tvdb.Requests.Last(request => request.AbsolutePath == "/v4/search").Query)["year"].ToString());

            // Without TheTVDB's key a search of series names the missing key, films are still found and a search of both keeps the films.
            await host.Fixture.RunSqlAsync("UPDATE \"Providers\" SET \"ProtectedSecret\" = NULL WHERE \"Key\" = 'tvdb'");
            using var missing = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/search", new SearchDiscoverDataV1("Other", MediaType.Series));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, missing.StatusCode);
            StringAssert.Contains(await missing.Content.ReadAsStringAsync(), "tvdb_key_missing");
            using var adminMissing = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/metadata/search", new AdminMedia.SearchMetadataDataV1(MediaType.Series, "Other"));
            StringAssert.Contains(await adminMissing.Content.ReadAsStringAsync(), "tvdb_key_missing");
            using var films = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/search", new SearchDiscoverDataV1("Matrix", MediaType.Movie));
            Assert.AreEqual("The Matrix", (await films.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Single().Title);
            using var both = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/search", new SearchDiscoverDataV1("Matrix"));
            Assert.AreEqual(HttpStatusCode.OK, both.StatusCode, await both.Content.ReadAsStringAsync());
            Assert.IsTrue((await both.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!.Any(item => item.Title == "The Matrix"));
        }

        [TestMethod]
        public async Task Anime_AniListSeason_IsItsOwnWorkUntilASeriesMapsIt_ThenOpensTheSeriesAtThatSeason()
        {
            await using var host = await CreateHostAsync(razor: true);

            // The backend names the scopes of the media-type bar, anime among the catalogs.
            using var scopes = await host.SendAsync(HttpMethod.Get, "/api/v1/discover/scopes");
            var anime = (await scopes.Content.ReadFromJsonAsync<BaseDataList<DiscoverScopeV1>>())!.Single(scope => scope.Slug == "anime");
            Assert.AreEqual((MediaType.Series, (MediaSubtype?)MediaSubtype.Anime, true), (anime.MediaTypeId, anime.MediaSubtypeId, anime.IsCatalog));
            CollectionAssert.AreEqual(new[] { DiscoverFeedType.Season, DiscoverFeedType.Trending, DiscoverFeedType.NextSeason, DiscoverFeedType.Popular, DiscoverFeedType.Top100 }, anime.Feeds);
            CollectionAssert.AreEqual(new[] { DiscoverSort.Trending, DiscoverSort.Trending, DiscoverSort.Popularity, DiscoverSort.Popularity, DiscoverSort.Score }, anime.FeedSorts);
            Assert.AreEqual(7, anime.Sorts.Length, "AniList orders its lists every way.");

            // The anime tab ranks AniList seasons; a season no series holds yet is a catalog Work of its own and opens its page and preview.
            using var tab = await host.SendAsync(HttpMethod.Get, "/?type=anime&handler=Recommendations");
            var html = await tab.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, tab.StatusCode, html);
            StringAssert.Contains(html, "The Matrix Show Season 2");
            var season = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'anilist' AND \"Value\" = '21'"))!;
            StringAssert.Contains(html, "href=\"/Details/" + season + "\"");
            StringAssert.Contains(html, "data-preview-src=\"/MediaPreview?work=" + season + "\"");
            Assert.IsFalse(html.Contains("/Discover/anime/", StringComparison.Ordinal));
            using var own = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + season);
            var shown = (await own.Content.ReadFromJsonAsync<Jularr.Backend.Data.User.Media.V1.WorkDetailsV1>())!;
            Assert.AreEqual(("The Matrix Show Season 2", "Season two.", "https://img.anili.st/second.jpg"), (shown.CanonicalTitle, shown.Overview, shown.PosterUrl));

            // Once the series maps the season, the season is that series, opened at the season.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleaseYear", "DetailedAt") VALUES (950, 2, 1, 'The Matrix Show', 2020, now());
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (950, 'tmdb_tv', '1399');
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") VALUES (950, 950, 1, 1), (951, 950, 1, 2);
                INSERT INTO "WorkUnitExternalIdentities" ("WorkUnitId", "Namespace", "Value") VALUES (951, 'anilist', '21');
                """);
            using var found = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/search", new SearchDiscoverCatalogDataV1(MediaType.Series, "Matrix", MediaSubtype.Anime));
            Assert.AreEqual(HttpStatusCode.OK, found.StatusCode, await found.Content.ReadAsStringAsync());
            var series = (await found.Content.ReadFromJsonAsync<BaseDataList<DiscoverCatalogItemV1>>())!.Single();
            Assert.AreEqual((950L, (int?)2, "21"), (series.WorkId, series.SeasonNumber, series.ExternalId));
            using var search = await host.SendAsync(HttpMethod.Get, "/?type=anime&q=Matrix");
            html = await search.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, search.StatusCode, html);
            StringAssert.Contains(html, "href=\"/Details/950?season=2\"");
            using var opened = await host.SendAsync(HttpMethod.Get, "/Details/950?season=2");
            Assert.AreEqual(HttpStatusCode.OK, opened.StatusCode, await opened.Content.ReadAsStringAsync());
        }

        [TestMethod]
        public async Task CardRequest_ClickedOnACatalogCard_RequestsAtOnceAndThenLeadsToTheTitle()
        {
            await using var host = await CreateHostAsync(razor: true);
            using var browser = ((TestServer)host.Services.GetRequiredService<IServer>()).CreateClient();
            browser.DefaultRequestHeaders.Add("Cookie", string.Join("; ", host.Cookies.Select(cookie => cookie.Key + "=" + cookie.Value)));

            // The card offers the round request icon: a form of its own with the token, no text on the card itself.
            using var tab = await browser.GetAsync("/?type=anime&handler=Recommendations");
            var html = await tab.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, tab.StatusCode, html);
            var season = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'anilist' AND \"Value\" = '21'"))!;
            var action = "/Details/" + season + "?handler=QuickRequest";
            StringAssert.Matches(html, new System.Text.RegularExpressions.Regex("<form[^>]*action=\"" + System.Text.RegularExpressions.Regex.Escape(action) + "\"[^>]*data-quick-request=\"true\""));
            StringAssert.Contains(html, "data-live=\"request-work:" + season + "\"");
            var token = WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(html, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value);

            // A click requests in the profile's language with the default quality and answers without a page.
            using var requested = await browser.PostAsync(action, new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));
            Assert.AreEqual(HttpStatusCode.NoContent, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionRequests\" WHERE \"AcquisitionProfileId\" IS NULL AND \"GamePlatformId\" IS NULL"));

            // Requested, the card's icon names the phase live and leads to the title's page, which shows the progress.
            using var again = await browser.GetAsync("/?type=anime&handler=Recommendations");
            html = await again.Content.ReadAsStringAsync();
            Assert.IsFalse(html.Contains(action, StringComparison.Ordinal));
            StringAssert.Contains(html, "card-request\" href=\"/Details/");
        }

        [TestMethod]
        public async Task RelatedWork_RequestedFromItsRow_IsTheNormalRequestWithoutLeavingThePage()
        {
            await using var host = await CreateHostAsync(razor: true, anime: new FakeAniList { FindsFirstSeason = true }, tvdb: new FakeTvdb());

            // A Work names a season of an anime that is only a catalog title.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (700, 1, 'Source Film', 2001);
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleaseYear", "CatalogNamespace") VALUES (800, 2, 1, 'The Matrix Show Season 2', 2021, 'anilist');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (800, 'anilist', '21');
                INSERT INTO "WorkRelations" ("WorkId", "RelatedWorkId", "WorkRelationTypeId", "SourceKey") VALUES (700, 800, 1, 'anilist');
                """);
            using var browser = ((TestServer)host.Services.GetRequiredService<IServer>()).CreateClient();
            browser.DefaultRequestHeaders.Add("Cookie", string.Join("; ", host.Cookies.Select(cookie => cookie.Key + "=" + cookie.Value)));
            browser.DefaultRequestHeaders.Add("HX-Request", "true");

            // The row leads to the Work and offers the request itself.
            using var shown = await browser.GetAsync("/Details/700?tab=related");
            var html = await shown.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, shown.StatusCode, html);
            StringAssert.Contains(html, "href=\"/Details/800\"");
            StringAssert.Contains(html, "state-chip__label\">Not in library<");
            StringAssert.Contains(html, "handler=RequestRelated");
            StringAssert.Contains(html, "name=\"relatedWorkId\" value=\"800\"");
            var token = WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(html, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value);
            var form = new Dictionary<string, string> { ["__RequestVerificationToken"] = token, ["relatedWorkId"] = "800" };

            // A title this Work does not name is not requested through it.
            using var foreign = await browser.PostAsync("/Details/700?handler=RequestRelated&tab=related", new FormUrlEncodedContent(new Dictionary<string, string>(form) { ["relatedWorkId"] = "999" }));
            Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionRequests\""));

            // The request is the normal one of the related Work, an anime season of its own is requested as its series, which takes the season in; the answer is the page
            // again with the hint and no redirect, and the row shows the series' state instead of the button.
            using var requested = await browser.PostAsync("/Details/700?handler=RequestRelated&tab=related", new FormUrlEncodedContent(form));
            var answer = await requested.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, answer);
            StringAssert.Contains(string.Join(' ', requested.Headers.GetValues("HX-Trigger")), "Requested");
            var series = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'tvdb' AND \"Value\" = '81189'"))!;
            Assert.AreEqual(1L, await host.ScalarAsync($"SELECT count(*) FROM \"AcquisitionRequests\" WHERE \"WorkId\" = {series}"));
            Assert.AreEqual(series, await host.ScalarAsync("SELECT \"RelatedWorkId\" FROM \"WorkRelations\" WHERE \"WorkId\" = 700"));
            Assert.IsFalse(answer.Contains("state-chip__label\">Not in library<", StringComparison.Ordinal));
            Assert.IsFalse(answer.Contains("name=\"relatedWorkId\" value=\"800\"", StringComparison.Ordinal));

            // Without Requests there is no button and no way to post one.
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'Requests';");
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleaseYear", "CatalogNamespace") VALUES (801, 2, 1, 'Another Season', 2022, 'anilist');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (801, 'anilist', '22');
                INSERT INTO "WorkRelations" ("WorkId", "RelatedWorkId", "WorkRelationTypeId", "SourceKey") VALUES (700, 801, 2, 'anilist');
                """);
            using var disabled = await browser.GetAsync("/Details/700?tab=related");
            Assert.IsFalse((await disabled.Content.ReadAsStringAsync()).Contains("handler=RequestRelated", StringComparison.Ordinal));
            using var refused = await browser.PostAsync("/Details/700?handler=RequestRelated&tab=related", new FormUrlEncodedContent(new Dictionary<string, string>(form) { ["relatedWorkId"] = "801" }));
            Assert.AreNotEqual(HttpStatusCode.OK, refused.StatusCode);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionRequests\""));
        }

        [TestMethod]
        public async Task Razor_HomeLibraryAndProviderTitle_RenderRealData()
        {
            await using var host = await CreateHostAsync(razor: true, tvdb: new FakeTvdb());

            using var home = await host.SendAsync(HttpMethod.Get, "/");
            var html = await home.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, home.StatusCode, html);
            StringAssert.Contains(html, "data-discover-recommendations=\"true\"");
            StringAssert.Contains(html, "The Matrix");
            StringAssert.Contains(html, "hero-carousel");

            // Native recommendation route stays usable, but no longer inserts Hero content.
            using var recommendations = await host.SendAsync(HttpMethod.Get, "/?handler=Recommendations");
            html = await recommendations.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, recommendations.StatusCode, html);
            StringAssert.Contains(html, "The Matrix");
            StringAssert.Contains(html, "class=\"hero-carousel");
            var workId = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'tmdb_movie' AND \"Value\" = '603'"))!;
            StringAssert.Contains(html, "href=\"/Details/" + workId + "\"");
            Assert.IsFalse(html.Contains("/Discover/movies/", StringComparison.Ordinal));

            using var browse = await host.SendAsync(HttpMethod.Get, "/?type=series&view=Top");
            var browseHtml = await browse.Content.ReadAsStringAsync();
            StringAssert.Contains(browseHtml, "The Matrix Show");

            // A list of a type chosen alone is its grid under its name; the type's lists stay beside the types, this one marked, and For you leads back.
            StringAssert.Contains(browseHtml, "<h2>Top rated</h2>");
            StringAssert.Contains(browseHtml, "href=\"/?type=series\"");
            Assert.AreEqual(1, System.Text.RegularExpressions.Regex.Matches(browseHtml, "navigation-tabs--types").Count);
            Assert.AreEqual(1, System.Text.RegularExpressions.Regex.Matches(browseHtml, "navigation-tabs--chips").Count);
            StringAssert.Contains(browseHtml, "href=\"/?type=series&amp;view=Top\" class=\"navigation-tabs__link navigation-tabs__link--active\"");

            // The title's page is the Work's; its page asks the catalog for the details after its first open, and it requests the title as any Work.
            Assert.IsTrue(await DetailsAsync(host, workId));
            using var title = await host.SendAsync(HttpMethod.Get, "/Details/" + workId);
            html = await title.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, title.StatusCode, html);
            StringAssert.Contains(html, "Keanu Reeves");
            StringAssert.Contains(html, "handler=Request\"");
            using var requested = await host.SendAsync(HttpMethod.Post, "/Details/" + workId + "?handler=Request", new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = LibraryTests.Token(html), ["UiLocaleId"] = "1"
            });
            Assert.AreEqual(HttpStatusCode.Redirect, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionRequests\" WHERE \"WorkId\" = " + workId));

            using var library = await host.SendAsync(HttpMethod.Get, "/Library?type=movies");
            Assert.AreEqual(HttpStatusCode.OK, library.StatusCode);
            using var empty = await host.SendAsync(HttpMethod.Get, "/Library?type=movies&p=2");
            StringAssert.Contains(await empty.Content.ReadAsStringAsync(), "data-infinite-list=\".library-grid\"");
            StringAssert.Contains(await empty.Content.ReadAsStringAsync(), "data-infinite-page=\"2\"");
            StringAssert.Contains(await empty.Content.ReadAsStringAsync(), "href=\"/Library?type=movies\"");
            using var invalid = await host.SendAsync(HttpMethod.Get, "/Library?p=2147483647");
            Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
            StringAssert.Contains(await invalid.Content.ReadAsStringAsync(), "class=\"ui-page-error\"");
            Assert.AreEqual(1, System.Text.RegularExpressions.Regex.Matches(await invalid.Content.ReadAsStringAsync(), "role=\"alert\"").Count);
            // A search of several types shows a row per type, each with See all for that type alone; a type's provider fills its own row from its own request.
            using var search = await host.SendAsync(HttpMethod.Get, "/?q=Matrix");
            html = await search.Content.ReadAsStringAsync();
            StringAssert.Contains(html, "href=\"/?type=series&amp;q=Matrix\"");
            StringAssert.Contains(html, "data-search-group=\"series\"");
            using var group = await host.SendAsync(HttpMethod.Get, "/?q=Matrix&handler=SearchGroup&group=series");
            var answer = await group.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, group.StatusCode, answer);
            StringAssert.Contains(answer, "The Matrix Show");
            Assert.IsFalse(html.Contains("data-discover-next", StringComparison.Ordinal));
            StringAssert.Contains(html, "id=\"search-search-global\" value=\"Matrix\"");

            // The header search shows only its own text: another page's filter stays in that page's field.
            using var filtered = await host.SendAsync(HttpMethod.Get, "/Library?q=Matrix");
            html = await filtered.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, filtered.StatusCode, html);
            StringAssert.Contains(html, "id=\"search-search-global\" value=\"\"");
            StringAssert.Contains(html, "value=\"Matrix\"");
        }

        [TestMethod]
        public async Task Razor_Cards_OfferTheHoverPreview_AndLibraryShowsTheSharedBars()
        {
            var tmdb = new FakeTmdb();
            await using var host = await CreateHostAsync(razor: true, fake: tmdb);

            // A card names the Work its delayed hover preview comes from, and nothing is requested before the hover.
            using var recommendations = await host.SendAsync(HttpMethod.Get, "/?handler=Recommendations");
            var html = await recommendations.Content.ReadAsStringAsync();
            var workId = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'tmdb_movie' AND \"Value\" = '603'"))!;
            StringAssert.Contains(html, "data-preview-src=\"/MediaPreview?work=" + workId + "\"");
            Assert.IsFalse(html.Contains("youtube", StringComparison.OrdinalIgnoreCase));

            // A catalog title without details describes itself from its catalog entry; no provider is asked.
            var asked = tmdb.Requests.Count;
            using var described = await host.SendAsync(HttpMethod.Get, "/MediaPreview?work=" + workId);
            html = await described.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, described.StatusCode, html);
            StringAssert.Contains(html, "data-preview-mode=\"description\"");
            StringAssert.Contains(html, "A hacker learns the truth.");
            StringAssert.Contains(html, "href=\"/Details/" + workId + "\"");
            Assert.AreEqual(asked, tmdb.Requests.Count);

            // The fragment brings the description and the Work's trailer; a malformed key is never embedded.
            await host.Fixture.RunSqlAsync($"INSERT INTO \"WorkMetadataFacts\" (\"WorkId\", \"FactKey\", \"Value\", \"IsManual\") VALUES ({workId}, 'Trailer', 'vKQi3bBA1y8', TRUE)");
            using var preview = await host.SendAsync(HttpMethod.Get, "/MediaPreview?work=" + workId);
            html = await preview.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, preview.StatusCode, html);
            StringAssert.Contains(html, "class=\"media-card__preview\"");
            StringAssert.Contains(html, "data-preview-mode=\"trailer\"");
            StringAssert.Contains(html, "data-trailer-id=\"vKQi3bBA1y8\"");
            StringAssert.Contains(html, "data-trailer-action=\"toggle\"");
            StringAssert.Contains(html, "data-trailer-action=\"mute\"");
            StringAssert.Contains(html, "A hacker learns the truth.");
            await host.Fixture.RunSqlAsync($"UPDATE \"WorkMetadataFacts\" SET \"Value\" = 'not a key\"' WHERE \"WorkId\" = {workId} AND \"FactKey\" = 'Trailer'");
            using var malformed = await host.SendAsync(HttpMethod.Get, "/MediaPreview?work=" + workId);
            StringAssert.Contains(await malformed.Content.ReadAsStringAsync(), "data-preview-mode=\"description\"");

            // While the provider cannot answer the Work's own description remains; a Work that does not exist has no preview.
            tmdb.IsUnavailable = true;
            using var offline = await host.SendAsync(HttpMethod.Get, "/MediaPreview?work=" + workId);
            Assert.AreEqual(HttpStatusCode.OK, offline.StatusCode);
            StringAssert.Contains(await offline.Content.ReadAsStringAsync(), "A hacker learns the truth.");
            using var unknown = await host.SendAsync(HttpMethod.Get, "/MediaPreview?work=999999");
            Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);
            using var invalid = await host.SendAsync(HttpMethod.Get, "/MediaPreview");
            Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);

            // Library, like Favorites and Discover, has the one media-type bar, a filter panel, the order and the layout.
            using var library = await host.SendAsync(HttpMethod.Get, "/Library");
            html = await library.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, library.StatusCode, html);
            Assert.AreEqual(1, System.Text.RegularExpressions.Regex.Matches(html, "class=\"capsule-bar__areas\"").Count);
            StringAssert.Contains(html, "id=\"library-filter\"");
            StringAssert.Contains(html, "data-drawer-open=\"library-filter\"");
            StringAssert.Contains(html, "data-layout-toggle");
            StringAssert.Contains(html, "name=\"year\"");
            StringAssert.Contains(html, "name=\"sort\"");
            using var narrowed = await host.SendAsync(HttpMethod.Get, "/Library?type=movies,series&year=2020&sort=Year");
            Assert.AreEqual(HttpStatusCode.OK, narrowed.StatusCode);
        }

        [TestMethod]
        public async Task Discover_SearchPages_KeepLocalResultsAndRenderOnlyTheRequestedRegion()
        {
            await using var host = await CreateHostAsync(razor: true);
            await host.Fixture.RunSqlAsync("""
                WITH created AS (
                    INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle")
                    SELECT 1, 'PagedOnly ' || lpad(number::text, 2, '0')
                    FROM generate_series(1, 25) AS number
                    RETURNING "Id", "CanonicalTitle"
                )
                INSERT INTO "WorkTitles" ("WorkId", "Title", "IsManual")
                SELECT "Id", "CanonicalTitle", TRUE FROM created;
                """);

            using var first = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/search", new SearchDiscoverDataV1("PagedOnly", MediaType.Movie));
            var firstItems = (await first.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!;
            Assert.AreEqual(20, firstItems.Count);
            using var second = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/search", new SearchDiscoverDataV1("PagedOnly", MediaType.Movie, page: 2));
            var secondItems = (await second.Content.ReadFromJsonAsync<BaseDataList<DiscoverItemV1>>())!;
            Assert.AreEqual(5, secondItems.Count);
            Assert.IsFalse(firstItems.Select(item => item.WorkId).Intersect(secondItems.Select(item => item.WorkId)).Any());

            using var fragment = await host.SendAsync(HttpMethod.Get, "/?q=PagedOnly&type=movies&handler=Results");
            var html = await fragment.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, fragment.StatusCode, html);
            StringAssert.Contains(html, "id=\"discover-results\"");
            StringAssert.Contains(html, "q=PagedOnly&amp;p=2");
            Assert.IsFalse(html.Contains("<header", StringComparison.Ordinal));
            Assert.IsFalse(html.Contains("<script", StringComparison.Ordinal));

            using var invalid = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/search", new SearchDiscoverDataV1("PagedOnly", page: 0));
            Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
            using var last = await host.SendAsync(HttpMethod.Get, "/?q=PagedOnly&type=movies&p=2&handler=Results");
            Assert.IsFalse((await last.Content.ReadAsStringAsync()).Contains("data-discover-next", StringComparison.Ordinal));
            Assert.AreEqual(25L, await host.ScalarAsync("SELECT count(*) FROM \"Works\""));
        }

        [TestMethod]
        [DataRow(true, "/3/movie/now_playing", "US")]
        [DataRow(false, "/3/tv/on_the_air", "")]
        public async Task Tmdb_NewFeed_IsWhatPlaysNow_AndSearchForwardsItsPage(bool movie, string path, string region)
        {
            // A film's new list is what plays in cinemas of the region, a series' the series on the air.
            var kind = movie ? TmdbMediaKind.Movie : TmdbMediaKind.Series;
            using var handler = new FakeTmdb();
            using var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.themoviedb.org/3/") };
            var tmdb = new TmdbClient(client);
            await tmdb.ReadFeedAsync(new TmdbConnection(Token, "en-US"), kind, TmdbFeed.New, "US", 2, CancellationToken.None);
            var request = handler.Requests.Single();
            Assert.AreEqual(path, request.AbsolutePath);
            var query = QueryHelpers.ParseQuery(request.Query);
            Assert.AreEqual(region, query.TryGetValue("region", out var asked) ? asked.ToString() : "");
            Assert.AreEqual("2", query["page"].ToString());

            await tmdb.SearchAsync(new TmdbConnection(Token, "en-US"), kind, "Matrix", null, CancellationToken.None, page: 3);
            Assert.AreEqual("3", QueryHelpers.ParseQuery(handler.Requests.Last().Query)["page"].ToString());
        }

        [TestMethod]
        public async Task Tmdb_UpcomingSeries_BeginAfterToday_MostAwaitedFirst()
        {
            using var handler = new FakeTmdb();
            using var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.themoviedb.org/3/") };
            await new TmdbClient(client).ReadFeedAsync(new TmdbConnection(Token, "en-US"), TmdbMediaKind.Series, TmdbFeed.Upcoming, "US", 1, CancellationToken.None);
            var request = handler.Requests.Single();
            Assert.AreEqual("/3/discover/tv", request.AbsolutePath);
            var query = QueryHelpers.ParseQuery(request.Query);
            Assert.AreEqual("popularity.desc", query["sort_by"].ToString());
            Assert.AreEqual(DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), query["first_air_date.gte"].ToString());
        }

        [TestMethod]
        public async Task Film_ShowsItsTitleAndSummaryInTheProfilesLanguage()
        {
            await using var host = await CreateHostAsync(razor: true);
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new AdminMedia.ImportMetadataWorkDataV1(MediaType.Movie, "603"));
            var work = (await imported.Content.ReadFromJsonAsync<AdminMedia.WorkDetailsV1>())!;

            // A German profile reads TMDB's German title and summary, the one of its own region first; an English one keeps the original.
            Assert.AreEqual("en", await host.ScalarAsync("SELECT \"OriginalLanguage\" FROM \"Works\" WHERE \"Id\" = " + work.Id));
            foreach (var (locale, title, summary) in new[] { ("de-DE", "Matrix", "Ein Hacker erfährt die Wahrheit."), ("en-GB", "The Matrix", null) })
            {
                await host.Fixture.RunSqlAsync("UPDATE \"Profiles\" SET \"UiLocaleId\" = (SELECT \"Id\" FROM \"UiLocales\" WHERE \"Locale\" = '" + locale + "') WHERE \"Id\" = 101");
                using var details = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + work.Id);
                var shown = (await details.Content.ReadFromJsonAsync<Jularr.Backend.Data.User.Media.V1.WorkDetailsV1>())!;
                Assert.AreEqual(title, shown.CanonicalTitle, locale);
                if (summary is not null) Assert.AreEqual(summary, shown.Overview, locale);
                else Assert.AreNotEqual("Ein Hacker erfährt die Wahrheit.", shown.Overview, locale);
            }
        }

        [TestMethod]
        public async Task Rematch_AWronglyMatchedFilm_TakesTheOtherEntryAndKeepsItsFile()
        {
            await using var host = await CreateHostAsync(razor: true);
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new AdminMedia.ImportMetadataWorkDataV1(MediaType.Movie, "603"));
            var work = (await imported.Content.ReadFromJsonAsync<AdminMedia.WorkDetailsV1>())!;
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (900, {work.Id});
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (900, {work.Id}, 900);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (900, {work.Id}, 900, 1);
                """);
            var match = "/api/v1/admin/works/" + work.Id + "/match";

            // Only an entry of the type's provider, on the current version.
            using var wrongProvider = await host.SendAsync(HttpMethod.Post, match, new AdminMedia.RematchWorkDataV1("openlibrary", "OL1W", "The Matrix Reloaded", 2003, work.Version));
            Assert.AreEqual(HttpStatusCode.BadRequest, wrongProvider.StatusCode);
            using var stale = await host.SendAsync(HttpMethod.Post, match, new AdminMedia.RematchWorkDataV1("tmdb_movie", "604", "The Matrix Reloaded", 2003, work.Version + 5));
            Assert.AreEqual(HttpStatusCode.BadRequest, stale.StatusCode);

            // The Work takes the other film; the old ids go, the file stays.
            using var corrected = await host.SendAsync(HttpMethod.Post, match, new AdminMedia.RematchWorkDataV1("tmdb_movie", "604", "The Matrix Reloaded", 2003, work.Version));
            Assert.AreEqual(HttpStatusCode.OK, corrected.StatusCode, await corrected.Content.ReadAsStringAsync());
            var after = (await corrected.Content.ReadFromJsonAsync<AdminMedia.WorkDetailsV1>())!;
            Assert.AreEqual((work.Id, "The Matrix Reloaded", (int?)2003), (after.Id, after.CanonicalTitle, after.ReleaseYear));
            Assert.AreEqual("imdb:tt0234215,tmdb_movie:604", await host.ScalarAsync($"SELECT string_agg(\"Namespace\" || ':' || \"Value\", ',' ORDER BY \"Namespace\") FROM \"WorkExternalIdentities\" WHERE \"WorkId\" = {work.Id}"));
            Assert.AreEqual(work.Id, await host.ScalarAsync("SELECT \"WorkId\" FROM \"MediaAssets\" WHERE \"Id\" = 900"));
            StringAssert.Contains((string)(await host.ScalarAsync($"SELECT \"Value\" FROM \"WorkMetadataFacts\" WHERE \"WorkId\" = {work.Id} AND \"FactKey\" = 'Poster'"))!, "reloaded");

            // An entry another Work holds is not a correction.
            using var other = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new AdminMedia.ImportMetadataWorkDataV1(MediaType.Movie, "603"));
            Assert.AreNotEqual(work.Id, (await other.Content.ReadFromJsonAsync<AdminMedia.WorkDetailsV1>())!.Id);
            using var taken = await host.SendAsync(HttpMethod.Post, match, new AdminMedia.RematchWorkDataV1("tmdb_movie", "603", "The Matrix", 1999, after.Version));
            StringAssert.Contains(await taken.Content.ReadAsStringAsync(), "in_use");

            // The Work page searches the provider and offers the choice.
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Works/" + work.Id + "?Tab=Metadata");
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            StringAssert.Contains(html, "Wrong match");
            using var results = await host.SendAsync(HttpMethod.Post, "/Admin/Works/" + work.Id + "?Tab=Metadata&handler=MatchSearch", new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = LibraryTests.Token(html), ["MediaTypeId"] = "1", ["Query"] = "Matrix"
            });
            var list = await results.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, results.StatusCode, list);
            StringAssert.Contains(list, "Use this match");
        }

        private async Task TimeWarmReadsAsync(string name, Func<Task<HttpResponseMessage>> request)
        {
            if (Environment.GetEnvironmentVariable("JULARR_TEST_CACHE_TIMING") != "1") return;
            async Task<double[]> Measure(int count)
            {
                var samples = new double[count];
                for (var i = 0; i < count; i++)
                {
                    var watch = global::System.Diagnostics.Stopwatch.StartNew();
                    using var response = await request();
                    Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                    samples[i] = watch.Elapsed.TotalMilliseconds;
                }
                return samples;
            }
            foreach (var concurrency in new[] { 1, 4 })
            {
                var samples = (await Task.WhenAll(Enumerable.Range(0, concurrency).Select(_ => Measure(100 / concurrency)))).SelectMany(values => values).Order().ToArray();
                TestContext.WriteLine($"Cache timing {name}: pooling enabled; 100 authenticated in-process HTTP requests; concurrency={concurrency}; P50={samples[49]:F1}ms; P95={samples[94]:F1}ms; Max={samples[^1]:F1}ms.");
            }
        }

        [TestMethod]
        public async Task Details_FirstOpen_ShowsTheCatalogRowAtOnce_ThenImportsOnceIntoTheSameWork_ProviderDownSaysSo_AndStaleDetailsRefreshLater()
        {
            var tmdb = new FakeTmdb();
            await using var host = await CreateHostAsync(razor: true, fake: tmdb);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "Overview", "CatalogNamespace") VALUES (960, 1, 'The Matrix', 1999, 'Catalog text.', 'tmdb_movie');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (960, 'tmdb_movie', '603');
                """);
            int Imports() => tmdb.Requests.Count(request => request.AbsolutePath == "/3/movie/603");

            // The first open answers at once without asking a provider: the catalog's name and summary lie unseen under placeholders, and its page script then asks for the details.
            var first = WebUtility.HtmlDecode(await PageAsync(host, "/Details/960"));
            StringAssert.Contains(first, "media-hero__overview media-hero__masked");
            StringAssert.Contains(first, "breadcrumb__pending");
            StringAssert.Contains(first, "data-details-pending=\"/Details/960?handler=Details\"");
            Assert.AreEqual(0, tmdb.Requests.Count);

            // While the catalog cannot answer the page says so and keeps the catalog row; nothing is stored and nothing is retried.
            tmdb.IsUnavailable = true;
            Assert.IsFalse(await DetailsAsync(host, 960));
            Assert.AreEqual(1, Imports());
            Assert.AreEqual(DBNull.Value, await host.ScalarAsync("SELECT \"DetailedAt\" FROM \"Works\" WHERE \"Id\" = 960"));

            // The next ask takes the details into the same Work, and the page renders them from the database.
            tmdb.IsUnavailable = false;
            Assert.IsTrue(await DetailsAsync(host, 960));
            var opened = WebUtility.HtmlDecode(await PageAsync(host, "/Details/960"));
            Assert.IsFalse(opened.Contains("data-details-pending", StringComparison.Ordinal));
            StringAssert.Contains(opened, "Keanu Reeves");
            Assert.AreEqual(2, Imports());
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"DetailedAt\" IS NOT NULL AND \"ViewedAt\" IS NOT NULL FROM \"Works\" WHERE \"Id\" = 960"));
            Assert.AreEqual(960L, await host.ScalarAsync("SELECT \"WorkId\" FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'imdb' AND \"Value\" = 'tt0133093'"));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Works\" WHERE \"CanonicalTitle\" = 'The Matrix'"));

            // A second open asks no provider; two asks at once for a title without details import it once.
            var asked = tmdb.Requests.Count;
            await PageAsync(host, "/Details/960");
            Assert.AreEqual(asked, tmdb.Requests.Count);
            await host.Fixture.RunSqlAsync("UPDATE \"Works\" SET \"DetailedAt\" = NULL WHERE \"Id\" = 960");
            await Task.WhenAll(DetailsAsync(host, 960), DetailsAsync(host, 960));
            Assert.AreEqual(3, Imports());

            // Details older than a day are shown at once without a provider; the metadata job reads them again.
            await host.Fixture.RunSqlAsync("UPDATE \"Works\" SET \"DetailedAt\" = now() - interval '2 days', \"ViewedAt\" = NULL WHERE \"Id\" = 960");
            asked = tmdb.Requests.Count;
            StringAssert.Contains(await PageAsync(host, "/Details/960"), "Keanu Reeves");
            Assert.AreEqual(asked, tmdb.Requests.Count);
            await FillAsync(host);
            Assert.AreEqual(4, Imports());
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"DetailedAt\" > now() - interval '1 hour' FROM \"Works\" WHERE \"Id\" = 960"));
        }

        [TestMethod]
        public async Task Request_OnACatalogTitle_ImportsItsDetailsFirst_AndWhileTheCatalogIsDownTheRequestStaysAndTheJobFillsIt()
        {
            var tmdb = new FakeTmdb();
            await using var host = await CreateHostAsync(fake: tmdb, tvdb: new FakeTvdb());
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "CatalogNamespace") VALUES (970, 2, 'The Matrix Show', 2020, 'tvdb'), (971, 1, 'The Matrix', 1999, 'tmdb_movie');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (970, 'tvdb', '81189'), (970, 'tmdb_tv', '1399'), (971, 'tmdb_movie', '603');
                """);

            // The series' request brings its seasons and episodes into the same Work before the request exists.
            using var series = await host.SendAsync(HttpMethod.Post, "/api/v1/works/970/requests", new CreateRequestDataV1(1));
            Assert.AreEqual(HttpStatusCode.OK, series.StatusCode, await series.Content.ReadAsStringAsync());
            var requestId = (await series.Content.ReadFromJsonAsync<CreateRequestResultV1>())!.Id;
            Assert.AreEqual(970L, await host.ScalarAsync($"SELECT \"WorkId\" FROM \"AcquisitionRequests\" WHERE \"Id\" = {requestId}"));
            Assert.AreEqual(24L, await host.ScalarAsync("SELECT count(*) FROM \"WorkUnits\" WHERE \"WorkId\" = 970 AND \"WorkUnitTypeId\" = 2"));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"DetailedAt\" IS NOT NULL FROM \"Works\" WHERE \"Id\" = 970"));

            // While the catalog cannot answer the film's request is still saved as it is; the metadata job brings its details afterwards.
            tmdb.IsUnavailable = true;
            using var film = await host.SendAsync(HttpMethod.Post, "/api/v1/works/971/requests", new CreateRequestDataV1(1));
            Assert.AreEqual(HttpStatusCode.OK, film.StatusCode, await film.Content.ReadAsStringAsync());
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionRequests\" WHERE \"WorkId\" = 971"));
            Assert.AreEqual(DBNull.Value, await host.ScalarAsync("SELECT \"DetailedAt\" FROM \"Works\" WHERE \"Id\" = 971"));
            tmdb.IsUnavailable = false;
            await FillAsync(host);
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"DetailedAt\" IS NOT NULL FROM \"Works\" WHERE \"Id\" = 971"));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"WorkMetadataFacts\" WHERE \"WorkId\" = 971 AND \"FactKey\" = 'Overview' AND \"Value\" = 'A hacker learns the truth.'"));
        }

        [TestMethod]
        public async Task Request_OnAnAnimeSeasonOfItsOwn_RequestsItsSeries_WhichTakesTheSeasonsWorkIn()
        {
            var aniList = new FakeAniList { FindsFirstSeason = true };
            await using var host = await CreateHostAsync(anime: aniList, tvdb: new FakeTvdb());

            // A season no series held yet is a Work of its own, a favorite of the profile.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleaseYear", "CatalogNamespace") VALUES (800, 2, 1, 'The Matrix Show Season 2', 2021, 'anilist');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (800, 'anilist', '21');
                INSERT INTO "WatchlistEntries" ("ProfileId", "WorkId") SELECT "ActiveProfileId", 800 FROM "AccountSessions" WHERE "ActiveProfileId" IS NOT NULL ORDER BY "CreatedAt" DESC LIMIT 1;
                """);

            // The request is the series': it comes from its catalog with its episodes, AniList maps its seasons, and the season's Work goes into it.
            using var requested = await host.SendAsync(HttpMethod.Post, "/api/v1/works/800/requests", new CreateRequestDataV1(1));
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            var series = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'tvdb' AND \"Value\" = '81189'"))!;
            Assert.AreEqual(series, await host.ScalarAsync("SELECT \"WorkId\" FROM \"AcquisitionRequests\""));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"Works\" WHERE \"Id\" = 800"));
            Assert.AreEqual(2m, await host.ScalarAsync("""SELECT season."Number" FROM "WorkUnitExternalIdentities" AS mapped JOIN "WorkUnits" AS season ON season."Id" = mapped."WorkUnitId" WHERE mapped."Value" = '21'"""));
            Assert.AreEqual(series, await host.ScalarAsync("SELECT \"WorkId\" FROM \"WatchlistEntries\""));
        }

        [TestMethod]
        public async Task Request_OnAnAnimeSeasonTheMappingsName_TakesTheMappedSeriesAndSeasons_WithoutATitleSearch()
        {
            var tvdb = new FakeTvdb();
            await using var host = await CreateHostAsync(anime: new FakeAniList(), tvdb: tvdb);

            // The AniBridge mappings put both AniList entries into TheTVDB's series, one season each.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "AnimeMappings" ("AniListId", "TvdbId", "SeasonNumber", "AniListEpisode", "FirstEpisode", "LastEpisode") VALUES (20, 81189, 1, 1, 1, 12), (21, 81189, 2, 1, 1, 12);
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleaseYear", "CatalogNamespace") VALUES (800, 2, 1, 'The Matrix Show Season 2', 2021, 'anilist');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (800, 'anilist', '21');
                """);

            // The request is the mapped series'; its seasons hold their entries from the mappings and TheTVDB is never searched by title.
            using var requested = await host.SendAsync(HttpMethod.Post, "/api/v1/works/800/requests", new CreateRequestDataV1(1));
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            var series = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'tvdb' AND \"Value\" = '81189'"))!;
            Assert.AreEqual(series, await host.ScalarAsync("SELECT \"WorkId\" FROM \"AcquisitionRequests\""));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"Works\" WHERE \"Id\" = 800"));
            Assert.AreEqual("1:20:0,2:21:0", await host.ScalarAsync("""
                SELECT string_agg(season."Number"::integer || ':' || mapped."Value" || ':' || mapped."EpisodeOffset", ',' ORDER BY season."Number")
                FROM "WorkUnitExternalIdentities" AS mapped JOIN "WorkUnits" AS season ON season."Id" = mapped."WorkUnitId"
                """));
            Assert.IsFalse(tvdb.Requests.Any(request => request.AbsolutePath == "/v4/search"));
        }

        [TestMethod]
        public async Task FeedRefresh_DetailsTheSeriesListsAhead_WithinTheTvdbCatalogsBudget()
        {
            var tvdb = new FakeTvdb();
            await using var host = await CreateHostAsync(tvdb: tvdb);
            await host.Fixture.RunSqlAsync("""
                UPDATE "MediaTypes" SET "IsEnabled" = FALSE WHERE "Id" <> 2;
                UPDATE "InstanceSettings" SET "DetailsDiscoverAhead" = TRUE;
                UPDATE "ExternalWorkSyncs" SET "PausesWhileUsed" = TRUE WHERE "Namespace" = 'tvdb';
                """);
            async Task Refresh()
            {
                await using var scope = host.Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<RefreshDiscoverFeedsV1>().ExecuteAsync<UpdateResult>(new RefreshDiscoverFeedsParametersV1(), default);
            }
            const string Show = "SELECT work.\"DetailedAt\" IS NOT NULL FROM \"Works\" AS work JOIN \"WorkExternalIdentities\" AS identity ON identity.\"WorkId\" = work.\"Id\" WHERE identity.\"Namespace\" = 'tvdb' AND identity.\"Value\" = '81189'";

            // TMDB's series lists are kept as TheTVDB's series; while someone uses Jularr, TheTVDB waits as its card says.
            using var used = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/catalog/syncs");
            await Refresh();
            Assert.AreEqual(false, await host.ScalarAsync(Show));
            Assert.IsFalse(tvdb.Requests.Any(request => request.AbsolutePath == "/v4/series/81189/extended"));

            // Without the pause the next pass details the series of the lists within TheTVDB's requests a minute.
            await host.Fixture.RunSqlAsync("UPDATE \"ExternalWorkSyncs\" SET \"PausesWhileUsed\" = FALSE WHERE \"Namespace\" = 'tvdb'");
            await Refresh();
            Assert.AreEqual(true, await host.ScalarAsync(Show));
            Assert.AreEqual(24L, await host.ScalarAsync("SELECT count(*) FROM \"WorkUnits\" WHERE \"WorkUnitTypeId\" = 2"));
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public async Task Razor_HomeSeriesSlide_ComesFromDiscoversSeriesList_KeptOrAskedLive(bool caching)
        {
            var tmdb = new FakeTmdb();
            await using var host = await CreateHostAsync(razor: true, fake: tmdb, tvdb: new FakeTvdb());
            if (!caching) await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" IN ('DiscoverCache', 'LocalDiscovery')");
            int Trending() => tmdb.Requests.Count(request => request.AbsolutePath == "/3/trending/tv/week");

            // The series slide is TMDB's trending series as TheTVDB's title; the films keep their own slide.
            var html = await PageAsync(host, "/");
            StringAssert.Contains(html, "data-hero-group=\"series\"");
            StringAssert.Contains(html, "class=\"hero-carousel__title\">The Matrix Show<");
            StringAssert.Contains(html, "data-hero-group=\"movies\"");

            // A kept list answers the next visit; without the Caching module each visit asks TMDB.
            var asked = Trending();
            Assert.AreEqual(1, asked);
            StringAssert.Contains(await PageAsync(host, "/"), "class=\"hero-carousel__title\">The Matrix Show<");
            Assert.AreEqual(caching ? 1 : 2, Trending());
        }

        [TestMethod]
        public async Task Razor_Discover_KeepsEachTypeApart_AndTheHighlightsKeepTheirPlace()
        {
            await using var host = await CreateHostAsync(razor: true);
            var mount = await LibraryTests.CreateMountAsync(host);
            var root = await LibraryTests.CreateRootAsync(host, mount, "Library", MediaType.Movie);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle") VALUES
                    (9810, 2, NULL, 'Plain Series'), (9820, 2, 1, 'Anime Series'), (9830, 1, 1, 'Anime Film'), (9840, 3, NULL, 'Plain Book'), (9850, 3, 2, 'Manga Volume');
                INSERT INTO "WantedItems" ("WorkId") SELECT "Id" FROM "Works" WHERE "Id" BETWEEN 9810 AND 9850;
                INSERT INTO "WorkEditions" ("WorkId") SELECT "Id" FROM "Works" WHERE "Id" BETWEEN 9810 AND 9850;
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT "WorkId", "WorkId", "Id" FROM "WorkEditions" WHERE "WorkId" BETWEEN 9810 AND 9850;
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") SELECT "Id", "Id", "Id", 1 FROM "Works" WHERE "Id" BETWEEN 9810 AND 9850;
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId")
                SELECT {root}, "Id" || '.mkv', 100, now(), now(), "Id" FROM "MediaAssets" WHERE "Id" BETWEEN 9810 AND 9850;
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "ProgressPositionTypeId", "PositionMs", "DurationMs") VALUES (101, 9810, 1, 250, 1000), (101, 9820, 1, 250, 1000), (101, 9830, 1, 250, 1000);
                """);

            // Series leave anime out, in the shelves to continue and of the library and in the highlights; anime films and series are anime.
            var series = await PageAsync(host, "/?type=series");
            StringAssert.Contains(series, "Plain Series");
            StringAssert.Contains(series, "data-hero-continue");
            Assert.IsFalse(series.Contains("Anime Series", StringComparison.Ordinal) || series.Contains("Anime Film", StringComparison.Ordinal), series);
            var anime = await PageAsync(host, "/?type=anime");
            StringAssert.Contains(anime, "Anime Series");
            StringAssert.Contains(anime, "Anime Film");
            StringAssert.Contains(anime, "data-hero-group=\"anime\"");
            Assert.IsFalse(anime.Contains("Plain Series", StringComparison.Ordinal), anime);

            // Books leave manga out, added lately as anywhere else.
            var books = await PageAsync(host, "/?type=books");
            StringAssert.Contains(books, "Plain Book");
            Assert.IsFalse(books.Contains("Manga Volume", StringComparison.Ordinal), books);
            StringAssert.Contains(await PageAsync(host, "/?type=manga"), "Manga Volume");

            // A type without highlights keeps the place of the carousel with its empty text.
            var empty = await PageAsync(host, "/?type=movies&feed=continue");
            StringAssert.Contains(empty, "class=\"hero-carousel__slide hero-carousel__slide--empty\" data-hero-empty=\"\"><");
            Assert.IsFalse(empty.Contains("data-hero-slide", StringComparison.Ordinal), empty);
        }

        // What the Details page script asks after a title without details showed with placeholders: the page with them, or with the catalog row and the word that
        // the catalog cannot give them now; whether it has them.
        internal static async Task<bool> DetailsAsync(Host host, long workId)
        {
            using var answer = await host.SendAsync(HttpMethod.Get, "/Details/" + workId + "?handler=Details");
            var html = WebUtility.HtmlDecode(await answer.Content.ReadAsStringAsync());
            Assert.AreEqual(HttpStatusCode.OK, answer.StatusCode, html);
            Assert.IsFalse(html.Contains("data-details-pending", StringComparison.Ordinal));
            return !html.Contains("Details can't be loaded right now", StringComparison.Ordinal);
        }

        private static async Task<string> PageAsync(Host host, string path)
        {
            // The address of a mode's page shows in its shortest form: one redirect is followed.
            var page = await host.SendAsync(HttpMethod.Get, path);
            if (page.StatusCode == HttpStatusCode.Redirect && page.Headers.Location is { } shorter)
            {
                page.Dispose();
                page = await host.SendAsync(HttpMethod.Get, shorter.OriginalString);
            }

            using (page)
            {
                var html = await page.Content.ReadAsStringAsync();
                Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
                return html;
            }
        }

        // The background job that computes "For you"; Discover only reads what it stored.
        private static async Task ComputeTasteAsync(Host host)
        {
            await using var scope = host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<RefreshDiscoverTasteV1>().ExecuteAsync<UpdateResult>(new RefreshDiscoverTasteParametersV1(), default);
        }

        private static async Task<BaseDataList<DiscoverTasteShelfV1>> ReadTasteAsync(Host host, params string[] scopes)
        {
            using var response = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/taste", new ReadDiscoverTasteDataV1(scopes));
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<BaseDataList<DiscoverTasteShelfV1>>())!;
        }

        private static async Task FillAsync(Host host)
        {
            await using var scope = host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<FillWorkMetadataV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default);
        }

        [TestMethod]
        public async Task Taste_ForYouAndGenreRows_FollowWhatTheProfileWatched_AndLeaveOutWhatItSaw()
        {
            var provider = new FakeAniList();
            await using var host = await CreateHostAsync(anime: provider);
            await host.Fixture.RunSqlAsync("""
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'LocalDiscovery';
                UPDATE "ExternalWorkSyncs" SET "CompletedAt" = now() WHERE "Namespace" = 'anilist';
                INSERT INTO "Works" ("Id", "CatalogNamespace", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleaseYear", "ImageUrl", "Popularity", "IsAdult", "GenreIds") VALUES
                    (9401, 'anilist', 2, 1, 'Seen Mecha', 2020, 'https://img.test/401.jpg', 900, FALSE, '{10,1}'),
                    (9402, 'anilist', 2, 1, 'Mecha Action', 2021, 'https://img.test/402.jpg', 300, FALSE, '{10,1}'),
                    (9403, 'anilist', 2, 1, 'Only Mecha', 2021, 'https://img.test/403.jpg', 800, FALSE, '{10}'),
                    (9404, 'anilist', 2, 1, 'Kept Mecha', 2022, 'https://img.test/404.jpg', 700, FALSE, '{10}'),
                    (9405, 'anilist', 2, 1, 'Quiet Life', 2022, 'https://img.test/405.jpg', 999, FALSE, '{16}');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "Id", 'anilist', "Id"::text FROM "Works" WHERE "Id" BETWEEN 9401 AND 9405;
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "ProgressPositionTypeId", "PositionMs", "IsCompleted", "CompletedAt")
                    SELECT "Id", 9401, 1, 1000, TRUE, now() FROM "Profiles";
                INSERT INTO "WatchlistEntries" ("ProfileId", "WorkId") SELECT "Id", 9404 FROM "Profiles";
                """);

            // Before the job has run there is nothing stored: the request answers empty and searches nothing.
            Assert.IsEmpty(await ReadTasteAsync(host, "anime"));
            await ComputeTasteAsync(host);
            var shelves = await ReadTasteAsync(host, "anime");

            // For you: titles of the liked genres, those sharing the most of them first; nothing watched or kept, nothing of another genre.
            var forYou = shelves.Single(shelf => shelf.GenreId is null);
            CollectionAssert.AreEqual(new[] { "9402", "9403" }, forYou.CatalogItems.Select(item => item.ExternalId).ToArray());

            // A row for each of the two favourite genres, the most liked first.
            CollectionAssert.AreEqual(new Genre?[] { null, Genre.Mecha, Genre.Action }, shelves.Select(shelf => shelf.GenreId).ToArray());
            CollectionAssert.AreEqual(new[] { "9403", "9402" }, shelves.Single(shelf => shelf.GenreId == Genre.Mecha).CatalogItems.Select(item => item.ExternalId).ToArray());
        }

        [TestMethod]
        public async Task Taste_WithoutWholeCatalog_ReadsTheKeptLists_AndLeavesOutWhatWasWatched()
        {
            var tmdb = new FakeTmdb();
            await using var host = await CreateHostAsync(fake: tmdb);
            await host.Fixture.RunSqlAsync("""
                UPDATE "InstanceModules" SET "IsEnabled" = FALSE WHERE "Key" = 'LocalDiscovery';
                INSERT INTO "Works" ("Id", "CatalogNamespace", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "ImageUrl", "Popularity", "IsAdult", "GenreIds") VALUES
                    (9501, NULL, 1, 'Watched Action', 2019, NULL, NULL, FALSE, '{1}'),
                    (9502, 'tmdb_movie', 1, 'Listed Action', 2021, 'https://img.test/502.jpg', 1, FALSE, '{1}'),
                    (9503, 'tmdb_movie', 1, 'Listed Plain', 2021, 'https://img.test/503.jpg', 1, FALSE, '{}'),
                    (9504, 'tmdb_movie', 1, 'Listed Watched', 2021, 'https://img.test/504.jpg', 1, FALSE, '{1}'),
                    (9505, 'tmdb_movie', 1, 'Listed Comedy', 2021, 'https://img.test/505.jpg', 1, FALSE, '{4}');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "Id", 'tmdb_movie', "Id"::text FROM "Works" WHERE "Id" BETWEEN 9502 AND 9505;
                INSERT INTO "ExternalWorkFeeds" ("Key", "Namespace", "MediaTypeId", "MediaSubtypeId", "DiscoverFeedTypeId", "Page", "RefreshedAt")
                    VALUES ('tmdb_movie:taste-test', 'tmdb_movie', 1, NULL, 1, 1, now());
                INSERT INTO "ExternalWorkFeedItems" ("FeedId", "Position", "WorkId")
                    SELECT feed."Id", item."Position", item."WorkId" FROM "ExternalWorkFeeds" AS feed
                        CROSS JOIN (VALUES (1, 9503), (2, 9502), (3, 9504), (4, 9505)) AS item ("Position", "WorkId") WHERE feed."Key" = 'tmdb_movie:taste-test';
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "ProgressPositionTypeId", "PositionMs", "IsCompleted", "CompletedAt")
                    SELECT "Id", "WorkId", 1, 1000, TRUE, now() FROM "Profiles" CROSS JOIN (VALUES (9501), (9504)) AS watched ("WorkId");
                """);
            var asked = tmdb.Requests.Count;

            await ComputeTasteAsync(host);
            var shelves = await ReadTasteAsync(host, "movies");

            // The liked genre first, then the list's own order; the watched title is left out and no provider is asked.
            var forYou = shelves.Single(shelf => shelf.GenreId is null);
            CollectionAssert.AreEqual(new[] { 9502L, 9503L, 9505L }, forYou.Items.Select(item => item.WorkId).ToArray());
            CollectionAssert.AreEqual(new[] { 9502L }, shelves.Single(shelf => shelf.GenreId == Genre.Action).Items.Select(item => item.WorkId).ToArray());
            Assert.AreEqual(asked, tmdb.Requests.Count, "Kept lists are read locally.");

            // The request reads only the stored list: a title watched after the job ran is left out at once, and rows the job wrote are what is answered,
            // without any catalog or list data behind them.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "ProgressPositionTypeId", "PositionMs", "IsCompleted", "CompletedAt")
                    SELECT "Id", 9502, 1, 1000, TRUE, now() FROM "Profiles";
                DELETE FROM "ExternalWorkFeedItems";
                """);
            CollectionAssert.AreEqual(new[] { 9503L, 9505L }, (await ReadTasteAsync(host, "movies")).Single(shelf => shelf.GenreId is null).Items.Select(item => item.WorkId).ToArray());
        }

        [TestMethod]
        public async Task Seeds_FinishedTitles_BringWhatTheProviderRecommends_ElseWhatSharesTheirGenres()
        {
            var tmdb = new FakeTmdb();
            await using var host = await CreateHostAsync(fake: tmdb);
            await host.Fixture.RunSqlAsync("""
                UPDATE "InstanceModules" SET "IsEnabled" = FALSE WHERE "Key" = 'LocalDiscovery';
                INSERT INTO "Works" ("Id", "CatalogNamespace", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "ImageUrl", "Popularity", "IsAdult", "GenreIds")
                    SELECT id, 'tmdb_movie', 1, 'Film ' || id, 2021, 'https://img.test/' || id || '.jpg', 1, id = 9616, CASE WHEN id = 9619 THEN '{4}'::smallint[] ELSE '{1}' END FROM generate_series(9601, 9619) AS id;
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "Id", 'tmdb_movie', "Id"::text FROM "Works" WHERE "Id" BETWEEN 9601 AND 9619;
                -- The list both draw from, and the recommendations of 9601: 9601 itself, one watched, one kept and one for adults are in it.
                INSERT INTO "ExternalWorkFeeds" ("Key", "Namespace", "MediaTypeId", "DiscoverFeedTypeId", "Page", "SourceValue", "RefreshedAt") VALUES
                    ('seed-list', 'tmdb_movie', 1, 1, 1, NULL, now()), ('seed-recommended', 'tmdb_movie', 1, NULL, 1, '9601', now());
                INSERT INTO "ExternalWorkFeedItems" ("FeedId", "Position", "WorkId")
                    SELECT feed."Id", item."Position", item."WorkId" FROM "ExternalWorkFeeds" AS feed JOIN (
                        SELECT 'seed-list' AS "Key", id - 9600 AS "Position", id AS "WorkId" FROM generate_series(9601, 9619) AS id WHERE id NOT IN (9612, 9613)
                        UNION ALL SELECT 'seed-recommended', place, id FROM unnest(ARRAY[9601, 9603, 9614, 9616, 9612, 9606, 9605, 9613]) WITH ORDINALITY AS wanted (id, place)
                    ) AS item ON item."Key" = feed."Key";
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "ProgressPositionTypeId", "PositionMs", "IsCompleted", "CompletedAt")
                    SELECT "Id", seen.id, 1, 1000, seen.done, CASE WHEN seen.done THEN now() - seen.ago * interval '1 day' END
                    FROM "Profiles" CROSS JOIN (VALUES (9601, TRUE, 1), (9602, TRUE, 2), (9603, TRUE, 3), (9604, FALSE, 0)) AS seen (id, done, ago);
                INSERT INTO "WatchlistEntries" ("ProfileId", "WorkId") SELECT "Id", 9614 FROM "Profiles";
                """);
            var asked = tmdb.Requests.Count;
            async Task<BaseDataList<DiscoverSeedV1>> SeedsAsync(params string[] scopes)
            {
                using var response = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/seeds", new ReadDiscoverTasteDataV1(scopes));
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                return (await response.Content.ReadFromJsonAsync<BaseDataList<DiscoverSeedV1>>())!;
            }

            Assert.IsEmpty(await SeedsAsync("movies"));
            await ComputeTasteAsync(host);
            var seeds = await SeedsAsync("movies");

            // The two finished last, never one that is only begun: the provider's order for the first; the second has no recommendations and takes the titles of its genre,
            // none of the row above and none of another genre.
            CollectionAssert.AreEqual(new[] { 9601L, 9602L }, seeds.Select(seed => seed.WorkId).ToArray());
            CollectionAssert.AreEqual(new[] { 9612L, 9606L, 9605L, 9613L }, seeds[0].WorkIds);
            CollectionAssert.AreEqual(new[] { 9607L, 9608L, 9609L, 9610L, 9611L, 9615L, 9617L, 9618L }, seeds[1].WorkIds);
            Assert.IsEmpty(await SeedsAsync("series"));
            Assert.AreEqual(asked, tmdb.Requests.Count, "No provider is asked.");

            // The type's own page: the genre liked in it, then the most common one of its lists; the rows over all types keep to the liked one.
            using var response = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/taste", new ReadDiscoverTasteDataV1(["movies"], ofEachType: true));
            var own = (await response.Content.ReadFromJsonAsync<BaseDataList<DiscoverTasteShelfV1>>())!;
            CollectionAssert.AreEqual(new Genre?[] { null, Genre.Action, Genre.Drama }, own.Select(shelf => shelf.GenreId).ToArray());
            CollectionAssert.AreEqual(new[] { 9619L }, own[2].Items.Select(item => item.WorkId).ToArray());
            CollectionAssert.AreEqual(new Genre?[] { null, Genre.Action }, (await ReadTasteAsync(host, "movies")).Select(shelf => shelf.GenreId).ToArray());

            // What is watched since the job ran is left out at once.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "ProgressPositionTypeId", "PositionMs", "IsCompleted") SELECT "Id", 9612, 1, 1000, FALSE FROM "Profiles";
                """);
            CollectionAssert.AreEqual(new[] { 9606L, 9605L, 9613L }, (await SeedsAsync("movies"))[0].WorkIds);
        }

        [TestMethod]
        public async Task Taste_LikedWorkWithoutGenres_TakesTheGenresOfItsCatalogEntry()
        {
            await using var host = await CreateHostAsync();
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "CatalogNamespace", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "ImageUrl", "Popularity", "IsAdult", "GenreIds") VALUES
                    (9511, NULL, 1, 'Same Title', 2018, NULL, NULL, FALSE, '{}'),
                    (9512, 'tmdb_movie', 1, 'Same Title', 2018, 'https://img.test/512.jpg', 1, FALSE, '{4}'),
                    (9513, 'tmdb_movie', 1, 'Other Comedy', 2020, 'https://img.test/513.jpg', 1, FALSE, '{4}'),
                    (9514, NULL, 1, 'No Entry', 2017, NULL, NULL, FALSE, '{}');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (9513, 'tmdb_movie', '9513');
                INSERT INTO "ExternalWorkFeeds" ("Key", "Namespace", "MediaTypeId", "MediaSubtypeId", "DiscoverFeedTypeId", "Page", "RefreshedAt")
                    VALUES ('tmdb_movie:taste-test', 'tmdb_movie', 1, NULL, 1, 1, now());
                INSERT INTO "ExternalWorkFeedItems" ("FeedId", "Position", "WorkId") SELECT "Id", 1, 9513 FROM "ExternalWorkFeeds" WHERE "Key" = 'tmdb_movie:taste-test';
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "ProgressPositionTypeId", "PositionMs", "IsCompleted", "CompletedAt")
                    SELECT "Id", "WorkId", 1, 1000, TRUE, now() FROM "Profiles" CROSS JOIN (VALUES (9511), (9514)) AS watched ("WorkId");
                """);

            await ComputeTasteAsync(host);
            var shelves = await ReadTasteAsync(host, "movies");

            // Drama comes only from the catalog entry of the watched title; the one without an entry adds nothing.
            CollectionAssert.AreEqual(new Genre?[] { null, Genre.Drama }, shelves.Select(shelf => shelf.GenreId).ToArray());
        }

        [TestMethod]
        public async Task Taste_WholeCatalog_RanksOnlyTheMostPopularCandidates()
        {
            await using var host = await CreateHostAsync();
            await host.Fixture.RunSqlAsync($$"""
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'LocalDiscovery';
                UPDATE "ExternalWorkSyncs" SET "CompletedAt" = now() WHERE "Namespace" = 'tmdb_movie';
                INSERT INTO "Works" ("Id", "CatalogNamespace", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "ImageUrl", "Popularity", "IsAdult", "GenreIds") VALUES
                    (9521, NULL, 1, 'Liked Both', 2019, NULL, NULL, FALSE, '{1,4}');
                -- More popular titles of one liked genre than the cap holds, and one unpopular title of both: the sort never reaches it.
                INSERT INTO "Works" ("Id", "CatalogNamespace", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "ImageUrl", "Popularity", "IsAdult", "GenreIds")
                    SELECT 100000 + n, 'tmdb_movie', 1, 'Popular ' || n, 2020, 'https://img.test/p.jpg', 1000 + n, FALSE, '{1}' FROM generate_series(1, {{ExternalWorkLogic.TasteCandidates + 5}}) AS n;
                INSERT INTO "Works" ("Id", "CatalogNamespace", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "ImageUrl", "Popularity", "IsAdult", "GenreIds") VALUES
                    (9522, 'tmdb_movie', 1, 'Unpopular Both', 2020, 'https://img.test/9522.jpg', 1, FALSE, '{1,4}');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "Id", 'tmdb_movie', "Id"::text FROM "Works" WHERE "CatalogNamespace" = 'tmdb_movie';
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "ProgressPositionTypeId", "PositionMs", "IsCompleted", "CompletedAt")
                    SELECT "Id", 9521, 1, 1000, TRUE, now() FROM "Profiles";
                """);

            await ComputeTasteAsync(host);
            var forYou = (await ReadTasteAsync(host, "movies")).Single(shelf => shelf.GenreId is null);
            Assert.HasCount(ExternalWorkLogic.ShelfSize, forYou.Items);
            Assert.IsFalse(forYou.Items.Any(item => item.WorkId == 9522), "Outside the candidate cap, so never ranked.");
        }

        [TestMethod]
        public async Task Filter_WholeCatalog_NarrowsLocallyByEveryFacet()
        {
            var provider = new FakeAniList();
            await using var host = await CreateHostAsync(anime: provider);
            await host.Fixture.RunSqlAsync("""
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'LocalDiscovery';
                UPDATE "ExternalWorkSyncs" SET "CompletedAt" = now() WHERE "Namespace" = 'anilist';
                INSERT INTO "Works" ("Id", "CatalogNamespace", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleaseYear", "ImageUrl", "Popularity", "IsAdult", "GenreIds", "TagIds",
                    "SiteIds", "CatalogFormatId", "ReleaseStatusId", "CatalogSourceId", "CountryOfOrigin", "Season", "SeasonYear", "Episodes", "DurationMinutes", "Chapters", "Volumes") VALUES
                    (9301, 'anilist', 2, 1, 'Mecha Sports', 2020, 'https://img.test/301.jpg', 300, FALSE, '{10,17}', '{5,6}', '{7}', 1, 1, 1, 'JP', 2, 2020, 24, 24, NULL, NULL),
                    (9302, 'anilist', 2, 1, 'Mecha Only', 2021, 'https://img.test/302.jpg', 200, FALSE, '{10}', '{5}', '{}', 5, 2, 2, 'JP', 3, 2021, 6, 30, NULL, NULL),
                    (9303, 'anilist', 1, 1, 'Mecha Film', 2020, 'https://img.test/303.jpg', 100, FALSE, '{10,17}', '{}', '{8}', 3, 1, 1, 'KR', NULL, NULL, 1, 110, NULL, NULL),
                    (9304, 'anilist', 2, 1, 'Mecha Adult', 2020, 'https://img.test/304.jpg', 999, TRUE, '{7,10}', '{}', '{}', 1, 1, 1, 'JP', 2, 2020, 12, 24, NULL, NULL),
                    (9305, 'anilist', 3, 2, 'Long Manga', 2015, 'https://img.test/305.jpg', 50, FALSE, '{10}', '{}', '{9}', 8, 2, 1, 'KR', NULL, NULL, NULL, NULL, 200, 20),
                    (9306, 'anilist', 3, 2, 'Popular Manga', 2018, 'https://img.test/306.jpg', 80, FALSE, '{17}', '{5}', '{}', 8, 1, 2, 'JP', NULL, NULL, NULL, NULL, 50, 5),
                    (9307, 'anilist', 3, 2, 'Adult Manga', 2019, 'https://img.test/307.jpg', 90, TRUE, '{10,17}', '{}', '{}', 8, 1, 1, 'JP', NULL, NULL, NULL, NULL, 10, 1),
                    (9308, 'anilist', 3, 2, 'Unrated Manga', 2020, 'https://img.test/308.jpg', NULL, FALSE, '{10}', '{}', '{}', 8, 1, 1, 'JP', NULL, NULL, NULL, NULL, 10, 1);
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES
                    (9301, 'anilist', '301'), (9302, 'anilist', '302'), (9303, 'anilist', '303'), (9304, 'anilist', '304'), (9305, 'anilist', '305'),
                    (9306, 'anilist', '306'), (9307, 'anilist', '307'), (9308, 'anilist', '308');
                INSERT INTO "AnimeGermanDubs" ("AniListId") VALUES (302), (303), (304);
                """);

            async Task<string> FilterAsync(ReadDiscoverFilteredDataV1 data)
            {
                using var response = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/filtered", data);
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                var page = (await response.Content.ReadFromJsonAsync<DiscoverFilteredV1>())!;
                return string.Join(",", page.CatalogItems.Select(item => item.ExternalId + (item.CatalogFormatId is { } format ? ":" + format : "")));
            }

            // Anime's films and series are one scope; genres and tags all, sites and formats any one; adult titles only when asked.
            Assert.AreEqual("301:Tv,302:Ova,303:Movie", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", genreIds: [Genre.Mecha])));
            Assert.AreEqual("301:Tv,303:Movie", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", genreIds: [Genre.Mecha, Genre.Sports])));
            Assert.AreEqual("304:Tv,301:Tv,302:Ova,303:Movie", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", genreIds: [Genre.Mecha], includesAdult: true)));
            Assert.AreEqual("301:Tv", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", tagIds: [5, 6])));
            Assert.AreEqual("301:Tv,303:Movie", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", siteIds: [7, 8])));
            Assert.AreEqual("302:Ova,303:Movie", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", catalogFormatIds: [CatalogFormat.Ova, CatalogFormat.Movie])));
            Assert.AreEqual("302:Ova", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", releaseStatusIds: [ReleaseStatus.Releasing])));
            Assert.AreEqual("303:Movie", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", countryCode: "KR")));
            Assert.AreEqual("302:Ova", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", catalogSourceIds: [CatalogSource.Manga])));
            Assert.AreEqual("301:Tv", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", season: 2, yearFrom: 2020, yearTo: 2020)));
            Assert.AreEqual("302:Ova", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", yearFrom: 2021)));
            Assert.AreEqual("301:Tv,302:Ova", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", episodesFrom: 2, durationTo: 30)));
            Assert.AreEqual("305:Manga", await FilterAsync(new ReadDiscoverFilteredDataV1("manga", chaptersFrom: 100, volumesTo: 20, countryCode: "KR")));
            // One type by popularity reads the index in order: the same narrowing, titles without a popularity last, and the next page empty.
            Assert.AreEqual("306:Manga,305:Manga,308:Manga", await FilterAsync(new ReadDiscoverFilteredDataV1("manga")));
            Assert.AreEqual("307:Manga,306:Manga,305:Manga,308:Manga", await FilterAsync(new ReadDiscoverFilteredDataV1("manga", includesAdult: true)));
            Assert.AreEqual("305:Manga,308:Manga", await FilterAsync(new ReadDiscoverFilteredDataV1("manga", genreIds: [Genre.Mecha])));
            Assert.AreEqual("306:Manga", await FilterAsync(new ReadDiscoverFilteredDataV1("manga", tagIds: [5], yearFrom: 2018, yearTo: 2018)));
            Assert.AreEqual("", await FilterAsync(new ReadDiscoverFilteredDataV1("manga", 2)));
            // A German dub: only titles on MyDubList's list, adult ones still only when asked.
            Assert.AreEqual("302:Ova,303:Movie", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", genreIds: [Genre.Mecha], germanDub: true)));
            Assert.AreEqual("304:Tv,302:Ova,303:Movie", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", includesAdult: true, germanDub: true)));

            // Another order sorts what the filter finds.
            using var titled = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/filtered", new ReadDiscoverFilteredDataV1("anime", 1, DiscoverSort.Title, genreIds: [Genre.Mecha]));
            Assert.AreEqual("303,302,301", string.Join(",", (await titled.Content.ReadFromJsonAsync<DiscoverFilteredV1>())!.CatalogItems.Select(item => item.ExternalId)));

            // Excluded genres: none of them may be there; a minimum rating leaves out titles below it and titles without one.
            await host.Fixture.RunSqlAsync("""UPDATE "Works" SET "Rating" = CASE "Id" WHEN 9301 THEN 8.4 WHEN 9302 THEN 7.5 WHEN 9303 THEN 6.0 END WHERE "Id" BETWEEN 9301 AND 9308""");
            Assert.AreEqual("302:Ova", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", genreIds: [Genre.Mecha], excludedGenreIds: [Genre.Sports])));
            Assert.AreEqual("", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", excludedGenreIds: [Genre.Mecha, Genre.Sports])));
            Assert.AreEqual("308:Manga", await FilterAsync(new ReadDiscoverFilteredDataV1("manga", excludedGenreIds: [Genre.Sports], yearFrom: 2019)));
            Assert.AreEqual("301:Tv,302:Ova", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", minimumRating: 7.5m)));
            Assert.AreEqual("301:Tv", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", excludedGenreIds: [Genre.ScienceFiction], minimumRating: 8, yearFrom: 2020, yearTo: 2021)));
            Assert.AreEqual("302:Ova", await FilterAsync(new ReadDiscoverFilteredDataV1("anime", excludedGenreIds: [Genre.Sports], minimumRating: 7, yearFrom: 2020, yearTo: 2021)));
            Assert.AreEqual("", await FilterAsync(new ReadDiscoverFilteredDataV1("manga", minimumRating: 0)));
            using var both = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/filtered", new ReadDiscoverFilteredDataV1("anime", genreIds: [Genre.Mecha], excludedGenreIds: [Genre.Mecha]));
            Assert.AreEqual(HttpStatusCode.BadRequest, both.StatusCode, "A genre cannot be both wanted and excluded.");
            using var lacked = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/filtered", new ReadDiscoverFilteredDataV1("anime", excludedGenreIds: [Genre.Western]));
            Assert.AreEqual(HttpStatusCode.BadRequest, lacked.StatusCode, "An excluded genre the scope lacks is refused like a wanted one.");

            // A choice the scope does not offer is refused, not ignored.
            using var foreign = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/filtered", new ReadDiscoverFilteredDataV1("anime", genreIds: [Genre.Western]));
            Assert.AreEqual(HttpStatusCode.BadRequest, foreign.StatusCode);
            Assert.AreEqual(0, provider.Requests, "A whole catalog never asks AniList.");
        }

        [TestMethod]
        public async Task Filter_WithoutWholeCatalog_AsksTheProviderWithTheSameChoice()
        {
            var aniList = new FakeAniList();
            var tmdb = new FakeTmdb();
            await using var host = await CreateHostAsync(fake: tmdb, anime: aniList);

            // AniList: genres and formats by its names, a season with its one year, counts without their ends.
            using var anime = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/filtered", new ReadDiscoverFilteredDataV1("anime", 1, DiscoverSort.Score, genreIds: [Genre.SliceOfLife, Genre.ScienceFiction],
                catalogFormatIds: [CatalogFormat.Ova], season: 4, yearFrom: 2023, yearTo: 2023, episodesFrom: 10, includesAdult: false));
            Assert.AreEqual(HttpStatusCode.OK, anime.StatusCode, await anime.Content.ReadAsStringAsync());
            Assert.AreEqual(1, (await anime.Content.ReadFromJsonAsync<DiscoverFilteredV1>())!.CatalogItems.Count);
            using var variables = JsonDocument.Parse(aniList.Variables[^1]);
            var asked = variables.RootElement;
            Assert.AreEqual("Slice of Life,Sci-Fi", string.Join(",", asked.GetProperty("genres").EnumerateArray().Select(value => value.GetString())));
            Assert.AreEqual("OVA", asked.GetProperty("formats")[0].GetString());
            Assert.AreEqual("FALL", asked.GetProperty("season").GetString());
            Assert.AreEqual(2023, asked.GetProperty("seasonYear").GetInt32());
            Assert.AreEqual(9, asked.GetProperty("episodesAbove").GetInt32());
            Assert.AreEqual("SCORE_DESC", asked.GetProperty("sort")[0].GetString());
            Assert.IsFalse(asked.GetProperty("adult").GetBoolean());
            Assert.IsFalse(asked.TryGetProperty("startAfter", out _), "A season's year is the season's own.");

            // TMDB: films by their genres, series by TMDB's paired genres, both in the chosen years.
            using var movies = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/filtered", new ReadDiscoverFilteredDataV1("movies", genreIds: [Genre.Action, Genre.ScienceFiction], yearFrom: 1999, yearTo: 1999, durationTo: 150));
            Assert.AreEqual(HttpStatusCode.OK, movies.StatusCode, await movies.Content.ReadAsStringAsync());
            Assert.AreEqual("The Matrix", (await movies.Content.ReadFromJsonAsync<DiscoverFilteredV1>())!.Items.Single().Title);
            var discover = QueryHelpers.ParseQuery(tmdb.Requests.Last(request => request.AbsolutePath == "/3/discover/movie").Query);
            Assert.AreEqual("28,878", discover["with_genres"].ToString());
            Assert.AreEqual("1999-01-01", discover["primary_release_date.gte"].ToString());
            Assert.AreEqual("150", discover["with_runtime.lte"].ToString());
            Assert.AreEqual("popularity.desc", discover["sort_by"].ToString());

            using var series = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/filtered", new ReadDiscoverFilteredDataV1("series", genreIds: [Genre.Action, Genre.Fantasy], releaseStatusIds: [ReleaseStatus.Releasing]));
            Assert.AreEqual(HttpStatusCode.OK, series.StatusCode, await series.Content.ReadAsStringAsync());
            var shows = QueryHelpers.ParseQuery(tmdb.Requests.Last(request => request.AbsolutePath == "/3/discover/tv").Query);
            Assert.AreEqual("10759,10765", shows["with_genres"].ToString());
            Assert.AreEqual("0", shows["with_status"].ToString());

            // Excluded genres and a minimum rating go to the providers in their own names and scales.
            using var rated = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/filtered", new ReadDiscoverFilteredDataV1("anime", excludedGenreIds: [Genre.ScienceFiction], minimumRating: 7.5m));
            Assert.AreEqual(HttpStatusCode.OK, rated.StatusCode, await rated.Content.ReadAsStringAsync());
            using var narrowed = JsonDocument.Parse(aniList.Variables[^1]);
            Assert.AreEqual("Sci-Fi", narrowed.RootElement.GetProperty("excludedGenres")[0].GetString());
            Assert.AreEqual(75, narrowed.RootElement.GetProperty("minimumScore").GetInt32());

            using var films = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/filtered", new ReadDiscoverFilteredDataV1("movies", excludedGenreIds: [Genre.Horror], minimumRating: 7.5m));
            Assert.AreEqual(HttpStatusCode.OK, films.StatusCode, await films.Content.ReadAsStringAsync());
            var without = QueryHelpers.ParseQuery(tmdb.Requests.Last(request => request.AbsolutePath == "/3/discover/movie").Query);
            Assert.AreEqual("27", without["without_genres"].ToString());
            Assert.AreEqual("7.5", without["vote_average.gte"].ToString());
        }

        [TestMethod]
        public async Task Razor_Filters_ShowAGridInPlaceOfTheHighlights_AndOnlyTheTypeKeepsTheShelves()
        {
            await using var host = await CreateHostAsync(razor: true);

            // The type alone keeps the shelves; the row offers its filters.
            using var shelves = await host.SendAsync(HttpMethod.Get, "/?type=anime");
            var html = await shelves.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, shelves.StatusCode, html);
            StringAssert.Contains(html, "data-discover-filters");
            StringAssert.Contains(html, "discover-filter-season");
            StringAssert.Contains(html, "id=\"discover-recommendations\"");

            // A filter shows the grid with its sort in place of the highlights and the shelves; a repeated choice is shown as one list.
            using var repeated = await host.SendAsync(HttpMethod.Get, "/?type=anime&genre=Mecha&genre=Sports");
            Assert.AreEqual(HttpStatusCode.Redirect, repeated.StatusCode);
            Assert.AreEqual("/?type=anime&genre=Mecha,Sports", repeated.Headers.Location!.OriginalString);
            using var filtered = await host.SendAsync(HttpMethod.Get, "/?type=anime&genre=Mecha,Sports");
            html = await filtered.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, filtered.StatusCode, html);
            StringAssert.Contains(html, "media-grid");
            Assert.IsFalse(html.Contains("hero-carousel", StringComparison.Ordinal), "A filter's grid replaces the highlights.");
            StringAssert.Contains(html, "name=\"sort\"");
            Assert.IsFalse(html.Contains("id=\"discover-recommendations\"", StringComparison.Ordinal), "Filtered titles replace the shelves.");

            // Several types share genre and year only; a choice no chosen type offers is dropped from the address.
            using var shared = await host.SendAsync(HttpMethod.Get, "/?type=movies&genre=Mecha&season=2");
            Assert.AreEqual("/?type=movies", shared.Headers.Location?.OriginalString ?? "", "Mecha is no film genre and films have no seasons.");
        }

        private static async Task<Host> CreateHostAsync(bool razor = false, FakeTmdb? fake = null, FakeAniList? anime = null, FakeTvdb? tvdb = null)
        {
            var tmdb = fake ?? new FakeTmdb();
            var aniList = anime ?? new FakeAniList();
            var host = await Host.CreateAsync(razor: razor, library: true, services: services =>
            {
                if (Environment.GetEnvironmentVariable("JULARR_TEST_CACHE_TIMING") == "1")
                {
                    services.Replace(ServiceDescriptor.Singleton(provider => new SqlDatabase(new NpgsqlDataSourceBuilder(new NpgsqlConnectionStringBuilder(
                        provider.GetRequiredService<IConfiguration>()["JULARR_DB"]!) { Pooling = true }.ConnectionString).Build())));
                }
                services.AddHttpClient<TmdbClient>().ConfigurePrimaryHttpMessageHandler(() => tmdb);
                services.AddHttpClient<AniListClient>().ConfigurePrimaryHttpMessageHandler(() => aniList);
                if (tvdb is not null) services.AddHttpClient<TvdbClient>().ConfigurePrimaryHttpMessageHandler(() => tvdb);
            });
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode, await login.Content.ReadAsStringAsync());
            foreach (var key in tvdb is null ? new[] { "tmdb" } : new[] { "tmdb", "tvdb" })
            {
                var provider = (long)(await host.ScalarAsync($"SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = '{key}'"))!;
                using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/providers/" + provider + "/secret", new SaveProviderSecretDataV1(Token));
                Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            }
            return host;
        }

        // The Matrix Show on AniList: a first season and a second with its own trailer and cover but no banner. A search finds the second, or the first when asked to.
        private sealed class FakeAniList : HttpMessageHandler
        {
            public int Requests { get; private set; }
            public List<int> Pages { get; } = [];
            public List<string> Variables { get; } = [];
            public bool IsUnavailable { get; set; }
            public bool FindsFirstSeason { get; init; }
            private const string First = """{"id":20,"type":"ANIME","format":"TV","title":{"romaji":"The Matrix Show"},"synonyms":[],"startDate":{"year":2020},"episodes":12,"relations":{"edges":[{"relationType":"SEQUEL","node":{"id":21,"type":"ANIME"}}]}}""";
            private const string Second = """{"id":21,"type":"ANIME","format":"TV","title":{"romaji":"The Matrix Show Season 2"},"synonyms":[],"startDate":{"year":2021},"episodes":12,"description":"Season two.","coverImage":{"large":"https://img.anili.st/second.jpg"},"trailer":{"id":"abcdefghijk","site":"youtube"},"relations":{"edges":[{"relationType":"PREQUEL","node":{"id":20,"type":"ANIME"}}]}}""";

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests++;
                if (IsUnavailable) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                var variables = body.RootElement.GetProperty("variables");
                Variables.Add(variables.GetRawText());
                var found = FindsFirstSeason && variables.TryGetProperty("search", out _) ? First : Second;
                // A ranking has one page.
                if (variables.TryGetProperty("page", out var page))
                {
                    Pages.Add(page.GetInt32());
                    if (page.GetInt32() > 1) found = "";
                }
                var json = variables.TryGetProperty("id", out var id) ? "{\"data\":{\"Media\":" + (id.GetInt32() == 20 ? First : Second) + "}}" : "{\"data\":{\"Page\":{\"media\":[" + found + "]}}}";
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            }
        }

        // TheTVDB knows The Matrix Show (81189) with two seasons of twelve episodes and finds it by its name.
        private sealed class FakeTvdb : HttpMessageHandler
        {
            public List<Uri> Requests { get; } = [];
            public bool IsUnavailable { get; set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests.Add(request.RequestUri!);
                if (IsUnavailable) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                var episodes = string.Join(',', Enumerable.Range(0, 24).Select(index => $$"""{"id":{{100 + index}},"seasonNumber":{{1 + index / 12}},"number":{{1 + index % 12}},"name":"Episode {{1 + index}}"}"""));
                var query = QueryHelpers.ParseQuery(request.RequestUri!.Query).GetValueOrDefault("query").ToString();
                var json = request.RequestUri!.AbsolutePath switch
                {
                    "/v4/login" => """{"data":{"token":"tvdb-test-token"}}""",
                    "/v4/search" when query.Contains("Matrix", StringComparison.OrdinalIgnoreCase) => """
                        {"data":[{"tvdb_id":"81189","name":"The Matrix Show","year":"2020","type":"series","primary_language":"eng","image_url":"https://artworks.thetvdb.com/banners/show.jpg",
                        "translations":{"eng":"The Matrix Show","deu":"Die Matrix-Serie"},"overviews":{"eng":"A show."}}]}
                        """,
                    "/v4/search" => """{"data":[]}""",
                    "/v4/series/81189/extended" => """{"data":{"id":81189,"name":"The Matrix Show","remoteIds":[]}}""",
                    "/v4/series/81189/episodes/default" => "{\"data\":{\"episodes\":[" + episodes + "]},\"links\":{\"next\":null}}",
                    _ => null
                };
                return Task.FromResult(json is null ? new HttpResponseMessage(HttpStatusCode.NotFound)
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            }
        }

        private sealed class FakeTmdb : HttpMessageHandler
        {
            public List<Uri> Requests { get; } = [];
            public bool IsUnavailable { get; set; }
            public bool AnswersEmpty { get; set; }

            // TMDB's series lists also name a show it links to no TheTVDB series.
            public bool WithUnlinkedShow { get; init; }
            private const string Unlinked = """{"id":1400,"name":"Unlinked Show","original_name":"Unlinked Show","first_air_date":"2021-01-01","overview":"No TheTVDB id."}""";
            private const string MovieDetails = """ "genres":[{"id":28,"name":"Action"},{"id":878,"name":"Science Fiction"}],"runtime":136,"production_companies":[{"name":"Village Roadshow"}],"videos":{"results":[{"site":"YouTube","type":"Teaser","key":"aaaaaaaaaaa"},{"site":"YouTube","type":"Trailer","key":"vKQi3bBA1y8","official":true}]},"credits":{"cast":[{"id":6384,"name":"Keanu Reeves","character":"Neo","profile_path":"/neo.jpg"}],"crew":[{"id":9339,"name":"Lana Wachowski","job":"Director"},{"id":1,"name":"Someone","job":"Gaffer"}]} """;
            private const string Movie = """{"id":603,"title":"The Matrix","original_title":"The Matrix","release_date":"1999-03-31","overview":"A hacker learns the truth.","poster_path":"/poster.jpg","backdrop_path":"/backdrop.jpg"}""";
            private const string Show = """{"id":1399,"name":"The Matrix Show","original_name":"The Matrix Show","first_air_date":"2020-01-01","overview":"A show.","poster_path":"/show.jpg"}""";

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests.Add(request.RequestUri!);
                if (IsUnavailable) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                if (request.Headers.Authorization?.Parameter != Token) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
                if (AnswersEmpty || QueryHelpers.ParseQuery(request.RequestUri!.Query).GetValueOrDefault("query") == "PagedOnly")
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"results\":[]}", Encoding.UTF8, "application/json") });
                }
                var body = request.RequestUri!.AbsolutePath switch
                {
                    "/3/trending/movie/week" or "/3/movie/top_rated" or "/3/discover/movie" or "/3/movie/upcoming" or "/3/movie/now_playing" or "/3/search/movie" => "{\"results\":[" + Movie + "]}",
                    "/3/trending/tv/week" or "/3/tv/top_rated" or "/3/discover/tv" or "/3/tv/on_the_air" or "/3/search/tv" => "{\"results\":[" + (WithUnlinkedShow ? Unlinked + "," : "") + Show + "]}",
                    "/3/tv/1400" => Unlinked[..^1] + ",\"external_ids\":{},\"seasons\":[]}",
                    "/3/movie/603" => Movie[..^1] + ",\"external_ids\":{\"imdb_id\":\"tt0133093\"},\"belongs_to_collection\":{\"id\":2344,\"name\":\"The Matrix Collection\"}," + MovieDetails
                        + ",\"original_language\":\"en\",\"translations\":{\"translations\":[{\"iso_639_1\":\"de\",\"iso_3166_1\":\"AT\",\"data\":{\"title\":\"Matrix (AT)\",\"overview\":\"\"}},"
                        + "{\"iso_639_1\":\"de\",\"iso_3166_1\":\"DE\",\"data\":{\"title\":\"Matrix\",\"overview\":\"Ein Hacker erfährt die Wahrheit.\"}}]}}",
                    "/3/tv/1399" => Show[..^1] + ",\"backdrop_path\":\"/show-backdrop.jpg\",\"external_ids\":{\"tvdb_id\":81189},\"seasons\":[]}",
                    "/3/movie/603/recommendations" => """{"results":[{"id":604,"title":"The Matrix Reloaded","original_title":"The Matrix Reloaded","release_date":"2003-05-15","poster_path":"/reloaded.jpg"}]}""",
                    "/3/movie/604" => """{"id":604,"title":"The Matrix Reloaded","original_title":"The Matrix Reloaded","release_date":"2003-05-15","overview":"The fight goes on.","poster_path":"/reloaded.jpg","external_ids":{"imdb_id":"tt0234215"}}""",
                    _ => null
                };
                return Task.FromResult(body is null
                    ? new HttpResponseMessage(HttpStatusCode.NotFound)
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
            }
        }
    }
}
