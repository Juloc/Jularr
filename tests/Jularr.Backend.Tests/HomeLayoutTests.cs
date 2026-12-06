using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Home.V1;
using Jularr.Backend.Service.User.Home.V1;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class HomeLayoutTests
    {
        private const string Route = "/api/v1/home/layout";

        [TestMethod]
        public async Task HomeLayout_ProfileOrdersAndHidesShelves()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true);

            // Without a choice the default order applies.
            CollectionAssert.AreEqual(Enum.GetValues<HomeShelfType>(), (await ReadAsync(host)).Select(shelf => shelf.HomeShelfTypeId).ToArray());

            // Every shelf once; hidden ones among them.
            using var duplicate = await host.SendAsync(HttpMethod.Put, Route, new SaveHomeLayoutDataV1(["RecentlyAdded", "RecentlyAdded", "ContinueWatching", "ContinueListening", "ContinueReading"], []));
            StringAssert.Contains(await duplicate.Content.ReadAsStringAsync(), "unknown_or_duplicate_id");
            using var saved = await host.SendAsync(HttpMethod.Put, Route,
                new SaveHomeLayoutDataV1(["RecentlyAdded", "ContinueWatching", "ContinueListening", "ContinueReading", "Recommendations"], ["Recommendations"]));
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            var layout = await ReadAsync(host);
            Assert.AreEqual(HomeShelfType.RecentlyAdded, layout[0].HomeShelfTypeId);
            Assert.IsTrue(layout.Single(shelf => shelf.HomeShelfTypeId == HomeShelfType.Recommendations).IsHidden);
            using var home = await host.SendAsync(HttpMethod.Get, "/");
            Assert.IsFalse((await home.Content.ReadAsStringAsync()).Contains("id=\"discover-recommendations\"", StringComparison.Ordinal));

            // The settings page shows the shelves as a sortable list and saves the order and the switched-on ones with one form.
            using var settings = await host.SendAsync(HttpMethod.Get, "/Settings");
            var html = await settings.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, settings.StatusCode, html);
            StringAssert.Contains(html, "data-sortable-handle");
            StringAssert.Contains(html, "name=\"ShelfKeys\"");
            string[] order = ["ContinueWatching", "RecentlyAdded", "ContinueListening", "ContinueReading", "Recommendations"];
            var values = new List<KeyValuePair<string, string>> { new("__RequestVerificationToken", LibraryTests.Token(html)) };
            values.AddRange(order.Select(key => new KeyValuePair<string, string>("shelfKeys", key)));
            values.AddRange(order.Where(key => key != "ContinueReading").Select(key => new KeyValuePair<string, string>("shownKeys", key)));
            using var moved = await host.SendAsync(HttpMethod.Post, "/Settings?handler=HomeLayout", new FormUrlEncodedContent(values));
            Assert.AreEqual(HttpStatusCode.Redirect, moved.StatusCode, await moved.Content.ReadAsStringAsync());
            layout = await ReadAsync(host);
            CollectionAssert.AreEqual(order, layout.Select(shelf => shelf.HomeShelfTypeId.ToString()).ToArray());
            Assert.AreEqual("ContinueReading", layout.Single(shelf => shelf.IsHidden).HomeShelfTypeId.ToString());

            // Switched off, everyone sees the default page.
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'HomeLayout'");
            using var off = await host.SendAsync(HttpMethod.Get, Route);
            Assert.AreEqual(HttpStatusCode.Forbidden, off.StatusCode);
            using var plain = await host.SendAsync(HttpMethod.Get, "/Settings");
            Assert.IsFalse((await plain.Content.ReadAsStringAsync()).Contains("handler=HomeLayout", StringComparison.Ordinal));
        }

        [TestMethod]
        public async Task TvHome_FollowsTheProfileOrder_WithTitlesAndTheLibraryRowsLast()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true);

            var rows = await ReadTvAsync(host);
            Assert.AreEqual("continue", rows[0].Kind);
            Assert.AreEqual("Continue watching", rows[0].Title);
            CollectionAssert.AreEqual(new[] { "series", "movies" }, rows.TakeLast(2).Select(row => row.Kind).ToArray());
            Assert.IsTrue(rows.Where(row => row.Kind == "discover").All(row => row.ScopeSlug is not null && row.DiscoverFeedTypeId is not null));

            // The profile's own order and hidden shelves hold on the TV too.
            using var saved = await host.SendAsync(HttpMethod.Put, Route,
                new SaveHomeLayoutDataV1(["RecentlyAdded", "ContinueWatching", "ContinueListening", "ContinueReading", "Recommendations"], ["Recommendations"]));
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            rows = await ReadTvAsync(host);
            CollectionAssert.AreEqual(new[] { "recent", "continue", "series", "movies" }, rows.Select(row => row.Kind).ToArray());
            Assert.AreEqual("Recently added", rows[0].Title);

            // The lowest TV app version the server works with: an older app shows "update needed".
            using var app = await host.SendAsync(HttpMethod.Get, "/api/v1/tv/app");
            Assert.AreEqual(HttpStatusCode.OK, app.StatusCode, await app.Content.ReadAsStringAsync());
            Assert.AreEqual(ReadTvAppV1.MinimumVersion, (await app.Content.ReadFromJsonAsync<TvAppV1>())!.MinimumVersion);
        }

        [TestMethod]
        public async Task TvMenu_LeavesOutEntriesWhoseModuleIsOff_AndKeepsHomeAndSettings()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true);

            var menu = await ReadTvMenuAsync(host);
            CollectionAssert.AreEqual(new[] { "search:main", "home:main", "watchlist:main", "profiles:footer", "settings:footer" },
                menu.Select(entry => entry.Kind + ":" + entry.Place).ToArray());

            // With the library off, its search and watchlist leave the TV's menu; home and settings stay.
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'Library'");
            menu = await ReadTvMenuAsync(host);
            CollectionAssert.AreEqual(new[] { "home", "profiles", "settings" }, menu.Select(entry => entry.Kind).ToArray());
        }

        [TestMethod]
        public async Task TvLook_GivesTheProfilesAccent()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true);

            Assert.AreEqual("#8040f7", await ReadTvAccentAsync(host));
            await host.Fixture.RunSqlAsync("UPDATE \"Profiles\" SET \"AccentHex\" = '#c8102e'");
            Assert.AreEqual("#c8102e", await ReadTvAccentAsync(host));
        }

        private static async Task<string> ReadTvAccentAsync(AuthenticationTests.Host host)
        {
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/tv/look");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<TvLookV1>())!.AccentHex;
        }

        private static async Task<IReadOnlyList<TvMenuEntryV1>> ReadTvMenuAsync(AuthenticationTests.Host host)
        {
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/tv/menu");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<BaseDataList<TvMenuEntryV1>>())!;
        }

        private static async Task<IReadOnlyList<TvHomeRowV1>> ReadTvAsync(AuthenticationTests.Host host)
        {
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/tv/home");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<BaseDataList<TvHomeRowV1>>())!;
        }

        private static async Task<IReadOnlyList<HomeShelfV1>> ReadAsync(AuthenticationTests.Host host)
        {
            using var response = await host.SendAsync(HttpMethod.Get, Route);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<BaseDataList<HomeShelfV1>>())!;
        }
    }
}
