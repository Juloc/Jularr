using System.Globalization;
using System.Net;
using System.Text;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Service.System.Media.V1;
using Jularr.Integrations.Logic.AniList;
using Jularr.Integrations.Logic.Common;
using Jularr.Integrations.Logic.TvMaze;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class TvMazeTests
    {
        private static TvMazeClient Client(FakeTvMaze fake) =>
            new(new HttpClient(fake) { BaseAddress = new Uri("https://tvmaze.test/") }, new RequestPace<TvMazeClient>(TimeSpan.Zero));

        [TestMethod]
        public async Task ALookupGoesByTheTvdbIdFirstThenImdb_AndNamesNothingForAnUnknownShow()
        {
            var fake = new FakeTvMaze();
            var client = Client(fake);
            Assert.AreEqual(82, await client.FindShowAsync(900, "tt0000900", default));
            Assert.AreEqual(83, await client.FindShowAsync(1, "tt0944947", default));
            Assert.IsNull(await client.FindShowAsync(1, "tt0000001", default));
            Assert.IsNull(await client.FindShowAsync(null, "not an id", default));
            CollectionAssert.AreEqual(new[] { "/lookup/shows?thetvdb=900", "/lookup/shows?thetvdb=1", "/lookup/shows?imdb=tt0944947", "/lookup/shows?thetvdb=1", "/lookup/shows?imdb=tt0000001" },
                fake.Asked);
        }

        // The moment is the airstamp in UTC, whatever zone the broadcaster has; without an airtime the airstamp is a placeholder and the episode has no time.
        [TestMethod]
        public async Task EpisodesGiveTheirAirstampInUtc_AndOnesWithoutATimeAreLeftOut()
        {
            var fake = new FakeTvMaze
            {
                Episodes = """
                    [{"season":1,"number":1,"airdate":"2026-03-01","airtime":"21:00","airstamp":"2026-03-02T02:00:00+00:00"},
                     {"season":1,"number":2,"airdate":"2026-03-08","airtime":"20:00","airstamp":"2026-03-08T20:00:00+09:00"},
                     {"season":1,"number":3,"airdate":"2026-03-15","airtime":"","airstamp":"2026-03-15T12:00:00+00:00"},
                     {"season":1,"number":null,"airdate":"2026-03-16","airtime":"21:00","airstamp":"2026-03-17T02:00:00+00:00"},
                     {"season":1,"number":4,"airdate":"","airtime":"21:00","airstamp":null}]
                    """
            };
            var times = await Client(fake).ReadEpisodesAsync(82, default);
            Assert.AreEqual("1x1 03-01 03-02 02:00 +00:00|1x2 03-08 03-08 11:00 +00:00", string.Join('|', times!.Select(time =>
                string.Create(CultureInfo.InvariantCulture, $"{time.Season}x{time.Episode} {time.AirDate:MM-dd} {time.AirsAt:MM-dd HH:mm zzz}"))));
            Assert.IsNull(await Client(fake).ReadEpisodesAsync(404, default));
        }

        [TestMethod]
        public async Task A429IsWaitedOutOnce_AndAFailureSaysWhy()
        {
            var once = new FakeTvMaze { Limits = 1 };
            Assert.AreEqual(82, await Client(once).FindShowAsync(900, null, default));
            Assert.AreEqual(2, once.Asked.Count);

            var always = new FakeTvMaze { Limits = int.MaxValue };
            var limited = await Assert.ThrowsExactlyAsync<TvMazeException>(() => Client(always).FindShowAsync(900, null, default));
            Assert.AreEqual(TvMazeFailure.RateLimited, limited.Failure);
            Assert.AreEqual(2, always.Asked.Count);

            var down = new FakeTvMaze { Down = true };
            var failed = await Assert.ThrowsExactlyAsync<TvMazeException>(() => Client(down).ReadEpisodesAsync(82, default));
            Assert.AreEqual(TvMazeFailure.Unavailable, failed.Failure);
        }

        // Only series somebody waits for, with an id and an episode that still needs a time, are asked about; a time of AniList or from before the sources stays.
        [TestMethod]
        public async Task TheJobAsksOnlyForNeededSeries_AndKeepsTheBetterSourcesTime()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var fake = new FakeTvMaze { Today = today };
            var schedule = new FakeSchedule { Moment = new DateTimeOffset(today.AddDays(1).ToDateTime(new TimeOnly(16, 0)), TimeSpan.Zero) };
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, services: services =>
            {
                services.AddSingleton(new RequestPace<TvMazeClient>(TimeSpan.Zero));
                services.AddHttpClient<TvMazeClient>().ConfigurePrimaryHttpMessageHandler(() => fake);
                services.AddHttpClient<AniListClient>().ConfigurePrimaryHttpMessageHandler(() => schedule);
            });

            // 10 monitored by TheTVDB id, 11 requested by IMDb id, 12 paused only, 13 without ids, 14 without an episode in the window, 15 an anime AniList knows.
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle") VALUES
                    (10, 2, NULL, 'Monitored'), (11, 2, NULL, 'Requested'), (12, 2, NULL, 'Paused'), (13, 2, NULL, 'No ids'), (14, 2, NULL, 'Old'), (15, 2, 1, 'Anime');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES
                    (10, 'tvdb', '900'), (11, 'imdb', 'tt0944947'), (12, 'tvdb', '912'), (14, 'tvdb', '914'), (15, 'tvdb', '950');
                INSERT INTO "WantedItems" ("WorkId", "IsPaused") VALUES (10, FALSE), (12, TRUE), (13, FALSE), (14, FALSE), (15, FALSE);
                INSERT INTO "AcquisitionRequests" ("WorkId", "RequestedByAccountId", "UiLocaleId") SELECT 11, (SELECT min("Id") FROM "Accounts"), (SELECT min("Id") FROM "UiLocales");
                INSERT INTO "WorkUnits" ("Id", "WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "ReleasedOn", "ReleasedAt") VALUES
                    (100, 10, NULL, 1, 1, NULL, NULL), (101, 10, 100, 2, 1, '{today:yyyy-MM-dd}', NULL), (102, 10, 100, 2, 2, '{today.AddDays(7):yyyy-MM-dd}', NULL),
                    (103, 10, 100, 2, 3, '{today.AddDays(14):yyyy-MM-dd}', '2020-01-01 00:00+00'),
                    (110, 11, NULL, 1, 1, NULL, NULL), (111, 11, 110, 2, 1, '{today:yyyy-MM-dd}', NULL),
                    (120, 12, NULL, 1, 1, NULL, NULL), (121, 12, 120, 2, 1, '{today:yyyy-MM-dd}', NULL),
                    (130, 13, NULL, 1, 1, NULL, NULL), (131, 13, 130, 2, 1, '{today:yyyy-MM-dd}', NULL),
                    (140, 14, NULL, 1, 1, NULL, NULL), (141, 14, 140, 2, 1, '{today.AddDays(-60):yyyy-MM-dd}', NULL),
                    (150, 15, NULL, 1, 1, NULL, NULL), (151, 15, 150, 2, 1, '{today.AddDays(1):yyyy-MM-dd}', NULL);
                INSERT INTO "AnimeMappings" ("AniListId", "TvdbId", "SeasonNumber", "AniListEpisode", "FirstEpisode", "LastEpisode") VALUES (98, 950, 1, 1, 1, NULL);
                """);

            async Task<bool> Run()
            {
                await using var scope = host.Services.CreateAsyncScope();
                return (await scope.ServiceProvider.GetRequiredService<SyncReleaseTimesV1>().ExecuteAsync<UpdateResult>(new MediaMatchParametersV1(), default)).Success;
            }

            Task<object?> Times(int season) => host.ScalarAsync($"""
                SELECT string_agg("Number"::integer || '=' || coalesce(to_char("ReleasedAt" AT TIME ZONE 'UTC', 'HH24:MI'), '-') || '/' || coalesce("ReleasedAtSourceId"::text, '-'), ' ' ORDER BY "Number")
                FROM "WorkUnits" WHERE "ParentWorkUnitId" = {season}
                """);

            // The switch off: nothing is asked.
            await host.Fixture.RunSqlAsync("""UPDATE "Providers" SET "IsEnabled" = FALSE WHERE "Key" = 'tvmaze'""");
            Assert.IsFalse(await Run());
            Assert.AreEqual(0, fake.Asked.Count);
            await host.Fixture.RunSqlAsync("""UPDATE "Providers" SET "IsEnabled" = TRUE WHERE "Key" = 'tvmaze'; UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'AniList';""");

            // AniList gives the anime its time first, so TVmaze is not asked about it. Episode 2 of the monitored show is a week off at TVmaze and left out.
            Assert.IsTrue(await Run());
            Assert.AreEqual("1=02:00/2 2=-/- 3=00:00/-", await Times(100));
            Assert.AreEqual("1=02:00/2", await Times(110));
            Assert.AreEqual("1=-/-", await Times(120));
            Assert.AreEqual("1=16:00/1", await Times(150));
            CollectionAssert.AreEquivalent(new[] { "/lookup/shows?thetvdb=900", "/shows/82/episodes", "/lookup/shows?imdb=tt0944947", "/shows/83/episodes" }, fake.Asked);
            Assert.AreEqual("82,83", await host.ScalarAsync("""SELECT string_agg("Value", ',' ORDER BY "WorkId") FROM "WorkExternalIdentities" WHERE "Namespace" = 'tvmaze'"""));

            // The same again changes nothing and needs no lookup.
            fake.Asked.Clear();
            Assert.IsFalse(await Run());
            CollectionAssert.AreEquivalent(new[] { "/shows/82/episodes", "/shows/83/episodes" }, fake.Asked);

            // TVmaze down: the job fails, the times stay and the provider remembers when it failed.
            fake.Down = true;
            await Assert.ThrowsExactlyAsync<ServiceUnavailableException>(Run);
            Assert.AreEqual("1=02:00/2", await Times(110));
            Assert.AreEqual("true", await host.ScalarAsync("""SELECT ("SyncFailedAt" IS NOT NULL AND "SyncedAt" IS NOT NULL)::text FROM "Providers" WHERE "Key" = 'tvmaze'"""));

            // A better source replaces a TVmaze time.
            await host.Fixture.RunSqlAsync("""UPDATE "WorkUnits" SET "ReleasedAt" = now(), "ReleasedAtSourceId" = 2 WHERE "Id" = 151""");
            fake.Down = false;
            await Run();
            Assert.AreEqual("1=16:00/1", await Times(150));
        }

        // TVmaze with two shows (82 by TheTVDB id 900, 83 by an IMDb id); each has episode 1 today and episode 2 on a day that does not fit.
        private sealed class FakeTvMaze : HttpMessageHandler
        {
            public DateOnly Today { get; init; }
            public string? Episodes { get; init; }
            public int Limits { get; set; }
            public bool Down { get; set; }
            public List<string> Asked { get; } = [];

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var path = request.RequestUri!.PathAndQuery;
                Asked.Add(path);
                if (Down) return Task.FromException<HttpResponseMessage>(new HttpRequestException("down"));
                if (Limits > 0)
                {
                    Limits--;
                    var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                    limited.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
                    return Task.FromResult(limited);
                }

                int? show = path switch { "/lookup/shows?thetvdb=900" => 82, "/lookup/shows?imdb=tt0944947" => 83, _ => null };
                if (show is not null)
                {
                    var redirect = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
                    redirect.Headers.Location = new Uri("https://api.tvmaze.com/shows/" + show);
                    return Task.FromResult(redirect);
                }

                if (path is "/shows/82/episodes" or "/shows/83/episodes")
                {
                    string Episode(int number, DateOnly day) =>
                        $$"""{"season":1,"number":{{number}},"airdate":"{{day:yyyy-MM-dd}}","airtime":"21:00","airstamp":"{{day:yyyy-MM-dd}}T21:00:00-05:00"}""";
                    var body = Episodes ?? "[" + Episode(1, Today) + "," + Episode(2, Today.AddDays(14)) + "]";
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }
        }

        // AniList's schedule with one broadcast of entry 98.
        private sealed class FakeSchedule : HttpMessageHandler
        {
            public DateTimeOffset Moment { get; init; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var airing = string.Create(CultureInfo.InvariantCulture, $"\"mediaId\":98,\"episode\":1,\"airingAt\":{Moment.ToUnixTimeSeconds()}");
                var body = """{"data":{"Page":{"pageInfo":{"hasNextPage":false},"airingSchedules":[{""" + airing + "}]}}}";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
            }
        }
    }
}
