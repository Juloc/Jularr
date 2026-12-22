using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Data.User.Calendar.V1;
using Jularr.Backend.Service.System.Media.V1;
using Jularr.Integrations.Logic.AniList;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class CalendarTests
    {
        [TestMethod]
        public async Task Calendar_UpcomingUnits_OfWatchlistedRequestedOrOwnedWorksByDay()
        {
            await using var host = await Host.CreateAsync(razor: true, media: true);
            var today = DateTime.UtcNow.Date;
            await host.Fixture.RunSqlAsync($$"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleasedOn") VALUES (10, 2, 'Watched Show', '{{today.AddDays(4):yyyy-MM-dd}}'), (20, 2, 'Unknown Show', NULL), (30, 2, 'Requested Show', NULL);
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") VALUES (100, 10, 1, 1), (200, 20, 1, 1), (300, 30, 1, 2);
                INSERT INTO "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "Title", "ReleasedOn") VALUES
                    (10, 100, 2, 3, 'Next Week', '{{today.AddDays(7):yyyy-MM-dd}}'),
                    (10, 100, 2, 1, 'Long Ago', '{{today.AddDays(-30):yyyy-MM-dd}}'),
                    (20, 200, 2, 1, 'Not Mine', '{{today.AddDays(2):yyyy-MM-dd}}'),
                    (30, 300, 2, 5, NULL, '{{today.AddDays(1):yyyy-MM-dd}}');
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleasedOn") VALUES (40, 1, 'Coming Movie', '{{today.AddDays(3):yyyy-MM-dd}}');
                INSERT INTO "WatchlistEntries" ("ProfileId", "WorkId") VALUES (101, 10), (101, 40);
                INSERT INTO "AcquisitionRequests" ("WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId") VALUES (30, 101, 41, 1);
                """);
            await host.Fixture.RunSqlAsync("UPDATE \"Works\" SET \"MediaSubtypeId\" = 1 WHERE \"Id\" = 10");
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode, await login.Content.ReadAsStringAsync());

            // Two weeks from today: the requested episode, the watchlisted movie on its release day, then the watchlisted episode; a Work with units appears by its units only, nothing of unrelated Works.
            using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/calendar?from=" + today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "&days=14");
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            var entries = (await read.Content.ReadFromJsonAsync<BaseDataList<CalendarEntryV1>>())!;
            CollectionAssert.AreEqual(new[] { 30L, 40L, 10L }, entries.Select(entry => entry.WorkId).ToArray());
            Assert.AreEqual(DateOnly.FromDateTime(today.AddDays(1)), entries[0].Day);
            Assert.AreEqual(2m, entries[0].ParentUnitNumber);
            Assert.IsNull(entries[1].WorkUnitTypeId);
            Assert.IsTrue(entries[2].IsWatchlisted);
            Assert.IsTrue(entries[0].IsRequested);
            Assert.IsFalse(entries[1].IsRequested);
            Assert.AreEqual(Jularr.Backend.Data.Enums.Media.MediaSubtype.Anime, entries[2].MediaSubtypeId);
            Assert.IsNull(entries[1].MediaSubtypeId);

            // A week shows the releases of its days; the type, the status and the search narrow it.
            string Week(string query = "") => "/Calendar?view=week&date=" + today.AddDays(3).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + query;
            async Task<string> Html(string address)
            {
                using var response = await host.SendAsync(HttpMethod.Get, address);
                var html = await response.Content.ReadAsStringAsync();
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, html);
                return html;
            }

            var week = await Html(Week());
            StringAssert.Contains(week, "Coming Movie");
            StringAssert.Contains(week, "capsule-bar");
            Assert.IsFalse(week.Contains("Not Mine", StringComparison.Ordinal));
            Assert.IsFalse((await Html(Week("&type=series"))).Contains("Coming Movie", StringComparison.Ordinal));
            StringAssert.Contains(await Html(Week("&type=movies")), "Coming Movie");
            StringAssert.Contains(await Html(Week("&type=series&type=movies")), "Coming Movie");
            StringAssert.Contains(await Html(Week("&status=watchlisted")), "Coming Movie");
            Assert.IsFalse((await Html(Week("&status=available"))).Contains("Coming Movie", StringComparison.Ordinal));
            StringAssert.Contains(await Html(Week("&q=coming")), "Coming Movie");
            Assert.IsFalse((await Html(Week("&q=zzz"))).Contains("Coming Movie", StringComparison.Ordinal));

            // The next week holds the episode of the anime; the day view lists one day.
            var nextWeek = "/Calendar?view=week&date=" + today.AddDays(7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            StringAssert.Contains(await Html(nextWeek + "&type=anime"), "Watched Show");
            Assert.IsFalse((await Html(nextWeek + "&type=series")).Contains("Watched Show", StringComparison.Ordinal));
            var day = await Html("/Calendar?view=day&date=" + today.AddDays(3).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            StringAssert.Contains(day, "Coming Movie");
            StringAssert.Contains(day, "calendar__strip-dates");

            // The month of the movie shows it in its grid.
            using var grid = await host.SendAsync(HttpMethod.Get, "/Calendar?date=" + today.AddDays(3).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            var gridHtml = await grid.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, grid.StatusCode, gridHtml);
            StringAssert.Contains(gridHtml, "calendar__grid");
            StringAssert.Contains(gridHtml, "Coming Movie");

            using var tooLong = await host.SendAsync(HttpMethod.Get, "/api/v1/calendar?from=" + today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "&days=100");
            Assert.AreEqual(HttpStatusCode.BadRequest, tooLong.StatusCode);
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'Calendar'");
            using var off = await host.SendAsync(HttpMethod.Get, "/api/v1/calendar?from=" + today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "&days=14");
            Assert.AreEqual(HttpStatusCode.Forbidden, off.StatusCode);
        }

        // What a card needs beside the day: the file to play or read with its languages, and whether the release comes by itself.
        [TestMethod]
        public async Task Calendar_ARelease_NamesItsFileItsLanguagesAndWhetherItComesByItself()
        {
            await using var host = await Host.CreateAsync(razor: false, media: true);
            var today = DateTime.UtcNow.Date;
            await host.Fixture.RunSqlAsync($$"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleasedOn", "ImageUrl") VALUES
                    (10, 2, 'Show', NULL, 'https://images.example.test/show.jpg'), (20, 3, 'Book', '{{today.AddDays(1):yyyy-MM-dd}}', NULL), (30, 1, 'Paused Movie', '{{today.AddDays(1):yyyy-MM-dd}}', NULL);
                INSERT INTO "WorkUnits" ("Id", "WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "ReleasedOn", "IsMonitored") VALUES
                    (100, 10, NULL, 1, 1, NULL, TRUE), (101, 10, 100, 2, 1, '{{today:yyyy-MM-dd}}', TRUE), (102, 10, 100, 2, 2, '{{today.AddDays(2):yyyy-MM-dd}}', TRUE), (103, 10, 100, 2, 3, '{{today.AddDays(3):yyyy-MM-dd}}', FALSE);
                INSERT INTO "WatchlistEntries" ("ProfileId", "WorkId") VALUES (101, 10), (101, 20), (101, 30);
                INSERT INTO "WantedItems" ("WorkId", "IsPaused") VALUES (10, FALSE), (30, TRUE);
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (1, 10), (2, 20);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 10, 1), (2, 20, 2), (3, 20, 2);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (1000, 10, 1, 101, 1), (1001, 20, 2, NULL, 2), (1002, 20, 3, NULL, 3);
                INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (900, 'Calendar', 3, '/calendar', FALSE);
                INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES (900, 'Calendar', 2, 900, 'shows');
                INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") VALUES
                    (5000, 900, 'show.mkv', 1, now(), now(), 1000), (5001, 900, 'book.mp3', 1, now(), now(), 1001), (5002, 900, 'book.epub', 1, now(), now(), 1002);
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Language", "IsDefault", "IsForced") VALUES
                    (5000, 1, 2, 'ja', TRUE, FALSE), (5000, 2, 2, 'de', FALSE, FALSE), (5000, 3, 3, 'en', FALSE, FALSE);
                """);
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode, await login.Content.ReadAsStringAsync());

            async Task<CalendarEntryV1[]> Read()
            {
                using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/calendar?from=" + today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "&days=7");
                Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
                return [.. (await read.Content.ReadFromJsonAsync<BaseDataList<CalendarEntryV1>>())!];
            }

            var entries = await Read();
            CollectionAssert.AreEqual(new[] { 10L, 20L, 30L, 10L, 10L }, entries.Select(entry => entry.WorkId).ToArray());

            // The episode that is here plays its file; the title's picture stands in for a missing poster.
            Assert.AreEqual(1000L, entries[0].MediaAssetId);
            Assert.AreEqual(MediaAssetType.Video, entries[0].MediaAssetTypeId);
            CollectionAssert.AreEqual(new[] { "de", "ja" }, entries[0].AudioLanguages);
            CollectionAssert.AreEqual(new[] { "en" }, entries[0].SubtitleLanguages);
            Assert.AreEqual("https://images.example.test/show.jpg", entries[0].PosterUrl);

            // A book opens its e-book, never its audiobook.
            Assert.AreEqual(1002L, entries[1].MediaAssetId);
            Assert.AreEqual(MediaAssetType.Ebook, entries[1].MediaAssetTypeId);
            Assert.IsEmpty(entries[1].AudioLanguages);

            // Only a monitored release of a title that is searched comes by itself: not a paused title, not an episode left out.
            Assert.IsFalse(entries[1].IsMonitored);
            Assert.IsFalse(entries[2].IsMonitored);
            Assert.IsTrue(entries[3].IsMonitored);
            Assert.IsNull(entries[3].MediaAssetId);
            Assert.IsFalse(entries[4].IsMonitored);

            // Without the player's module there is nothing to play, but the release is still here.
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'Playback'");
            var off = await Read();
            Assert.IsNull(off[0].MediaAssetId);
            Assert.IsTrue(off[0].IsAvailable);
            Assert.AreEqual(1002L, off[1].MediaAssetId);
        }

        // A known moment stands on the day the reader's own clock shows; without a zone, or without a moment, the provider's day counts.
        [TestMethod]
        public async Task Calendar_AKnownMoment_StandsOnTheReadersDay_AtBothEndsOfTheRange()
        {
            await using var host = await Host.CreateAsync(razor: false, media: true);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "CatalogNamespace", "ReleasedOn", "ImageUrl", "Popularity") VALUES
                    (10, 2, 1, 'Anime', NULL, NULL, NULL, 1), (20, 2, NULL, 'Started', 'tvdb', '2026-10-07', 'https://images.example.test/a.jpg', 9), (30, 2, NULL, 'Next Season', 'tvdb', '2027-01-01', 'https://images.example.test/b.jpg', 9);
                INSERT INTO "WorkUnits" ("Id", "WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "ReleasedOn", "ReleasedAt") VALUES
                    (100, 10, NULL, 1, 1, NULL, NULL),
                    (101, 10, 100, 2, 1, '2026-12-21', '2026-12-20 23:30:00+00'),
                    (102, 10, 100, 2, 2, '2026-12-28', '2026-12-27 22:59:00+00'),
                    (103, 10, 100, 2, 3, '2026-12-28', '2026-12-27 23:00:00+00'),
                    (104, 10, 100, 2, 4, '2026-12-24', NULL),
                    (105, 10, 100, 2, 5, '2027-01-01', '2026-12-31 22:30:00+00');
                INSERT INTO "WatchlistEntries" ("ProfileId", "WorkId") VALUES (101, 10);
                """);
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode, await login.Content.ReadAsStringAsync());

            async Task<string> Read(string query)
            {
                using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/calendar?" + query);
                Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
                return string.Join(' ', (await read.Content.ReadFromJsonAsync<BaseDataList<CalendarEntryV1>>())!.Select(entry => entry.UnitNumber!.Value.ToString("0", CultureInfo.InvariantCulture) + "@" + entry.Day.Day + (entry.ReleasedAt is null ? "" : "t")));
            }

            // Berlin is an hour ahead of UTC in winter: 23:30 UTC on Sunday is Monday there, 22:59 UTC is the last minute of Sunday and 23:00 UTC already the next week.
            Assert.AreEqual("1@21t 4@24 2@27t", await Read("from=2026-12-21&days=7&timeZone=Europe/Berlin"));
            Assert.AreEqual("3@28t 5@31t", await Read("from=2026-12-28&days=7&timeZone=Europe/Berlin"));
            // New York still has the evening before, so the first one belongs to the week before.
            Assert.AreEqual("4@24 2@27t 3@27t", await Read("from=2026-12-21&days=7&timeZone=America/New_York"));
            Assert.AreEqual("1@21t 4@24", await Read("from=2026-12-21&days=7"));
            using var unknown = await host.SendAsync(HttpMethod.Get, "/api/v1/calendar?from=2026-12-21&days=7&timeZone=Mars/Base");
            Assert.AreEqual(HttpStatusCode.BadRequest, unknown.StatusCode);

            async Task<CalendarSeasonTitleV1[]> Season(string query)
            {
                using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/calendar/season?" + query);
                Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
                return [.. (await read.Content.ReadFromJsonAsync<BaseDataList<CalendarSeasonTitleV1>>())!];
            }

            // The autumn ends with 31 December in the reader's zone: the episode of New Year's Eve belongs to it in Berlin and to the winter nowhere; one row a title.
            var autumn = await Season("from=2026-10-01&days=92&includesCatalog=false&timeZone=Europe/Berlin");
            Assert.AreEqual(1, autumn.Length);
            Assert.AreEqual(5, autumn[0].Releases);
            Assert.AreEqual(0, autumn[0].AvailableReleases);
            Assert.IsTrue(autumn[0].IsWatchlisted);
            Assert.AreEqual(0, (await Season("from=2027-01-01&days=90&includesCatalog=false&timeZone=Europe/Berlin")).Length);
            // With the catalog what starts in the season comes too, after the titles that run.
            CollectionAssert.AreEqual(new[] { "Anime", "Started" }, (await Season("from=2026-10-01&days=92&includesCatalog=true&timeZone=Europe/Berlin")).Select(title => title.Title).ToArray());
        }

        // AniList's schedule reaches the episode TheTVDB numbers through the mappings; a moment far from the provider's day is another episode and is left out.
        [TestMethod]
        public async Task ReleaseTimes_ComeFromAniListsSchedule_ForTheMappedEpisodesOnly()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var schedule = new FakeSchedule();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, services: services => services.AddHttpClient<AniListClient>().ConfigurePrimaryHttpMessageHandler(() => schedule));
            await host.Fixture.RunSqlAsync("""
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'AniList';
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle") VALUES (10, 2, 1, 'Second Cour');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (10, 'tvdb', '950');
                INSERT INTO "WorkUnits" ("Id", "WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "ReleasedOn") VALUES
                    (100, 10, NULL, 1, 3, NULL), (113, 10, 100, 2, 13, '2026-12-22'), (114, 10, 100, 2, 14, NULL), (115, 10, 100, 2, 15, '2026-06-01'), (116, 10, 100, 2, 16, '2027-01-12');
                INSERT INTO "AnimeMappings" ("AniListId", "TvdbId", "SeasonNumber", "AniListEpisode", "FirstEpisode", "LastEpisode") VALUES (98, 950, 3, 1, 13, 15);
                """);

            async Task<bool> Run()
            {
                await using var scope = host.Services.CreateAsyncScope();
                return (await scope.ServiceProvider.GetRequiredService<SyncReleaseTimesV1>().ExecuteAsync<UpdateResult>(new MediaMatchParametersV1(), default)).Success;
            }

            Assert.IsTrue(await Run());
            const string Times = """SELECT string_agg("Number"::integer || '=' || coalesce(to_char("ReleasedAt" AT TIME ZONE 'UTC', 'MM-DD HH24:MI'), '-'), ' ' ORDER BY "Number") FROM "WorkUnits" WHERE "ParentWorkUnitId" = 100""";
            // 13 and 14 have their moment; 15 is half a year off, 16 lies behind the end of the mapping.
            Assert.AreEqual("13=12-22 16:30 14=12-29 16:30 15=- 16=-", await host.ScalarAsync(Times));
            Assert.AreEqual(2, schedule.Pages.Count);

            // The same schedule again changes nothing; a moved broadcast is moved.
            Assert.IsFalse(await Run());
            schedule.Shift = TimeSpan.FromDays(7);
            Assert.IsTrue(await Run());
            Assert.AreEqual("13=12-29 16:30 14=01-05 16:30 15=- 16=-", await host.ScalarAsync(Times));
        }

        // Two pages of a schedule: four episodes of entry 98, a week apart, and one of an entry nobody has.
        private sealed class FakeSchedule : HttpMessageHandler
        {
            public TimeSpan Shift { get; set; }
            public List<int> Pages { get; } = [];

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                using var asked = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                var page = asked.RootElement.GetProperty("variables").GetProperty("page").GetInt32();
                Pages.Add(page);
                long At(int week) => (new DateTimeOffset(2026, 12, 22, 16, 30, 0, TimeSpan.Zero) + Shift).AddDays(7 * week).ToUnixTimeSeconds();
                object[] items = page == 1 ? [new { mediaId = 98, episode = 1, airingAt = At(0) }, new { mediaId = 7, episode = 1, airingAt = At(0) }, new { mediaId = 98, episode = 2, airingAt = At(1) }]
                    : [new { mediaId = 98, episode = 3, airingAt = At(2) }, new { mediaId = 98, episode = 4, airingAt = At(3) }];
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { data = new { Page = new { pageInfo = new { hasNextPage = page == 1 }, airingSchedules = items } } }, options: new System.Text.Json.JsonSerializerOptions()) };
            }
        }
    }
}
