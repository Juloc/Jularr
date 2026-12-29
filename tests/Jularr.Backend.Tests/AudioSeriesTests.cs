using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Listening.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Integrations.Logic.Common;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.MusicBrainz;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    // Following an audio play series: search, follow, what is proposed and told. MusicBrainz is a fake.
    [TestClass]
    public sealed class AudioSeriesTests
    {
        private const string Series = "91dd066a-901e-4536-94a9-34af32915152";
        private const string Follow = "/api/v1/audiobooks/series-follows/" + Series;
        private const string Episodes = "/api/v1/audiobooks/new-episodes";

        [TestMethod]
        public async Task Series_IsSearched_AndFollowedWithItsEntries()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var source = new FakeSeries();
            source.Add(1, "1", Day(-400));
            await using var host = await CreateHostAsync(storage.Path, source);

            var found = await ReadAsync<SeriesSourceV1[]>(host, "/api/v1/audiobooks/series-sources?query=die%20drei");
            Assert.AreEqual((Series, "Die drei ???", "audio plays"), (found.Single().Id, found.Single().Name, found.Single().Disambiguation));

            await FollowAsync(host);
            await FollowAsync(host);
            Assert.AreEqual(1, source.SeriesReads);
            Assert.AreEqual("1|Episode 1", await host.ScalarAsync("SELECT \"Number\" || '|' || \"Title\" FROM \"AudioSeriesEntries\""));
            var follow = (await ReadAsync<PageResult<SeriesFollowV1>>(host, "/api/v1/audiobooks/series-follows")).Items.Single();
            Assert.AreEqual((Series, "Die drei ???"), (follow.SeriesId, follow.Name));

            using var unknown = await host.SendAsync(HttpMethod.Put, "/api/v1/audiobooks/series-follows/00000000-0000-0000-0000-000000000000", new SaveSeriesFollowDataV1());
            Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);
        }

        [TestMethod]
        public async Task Episodes_OutAfterFollowing_AreProposedAndToldOnce_AndStayPutAway()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var source = new FakeSeries();
            await using var host = await CreateHostAsync(storage.Path, source);
            await using var people = await BaseSessionTests.BasePeople.CreateAsync(host);
            var person = await people.SignInAsync("Listener");
            await host.Fixture.RunSqlAsync($"INSERT INTO \"AccountBaseUsers\" (\"AccountId\", \"BaseUserId\") VALUES (41, '{person.Person.Id}')");
            source.Add(1, "1", Day(-100));
            source.Add(2, "2", Day(-5));
            source.Add(3, "3", Day(10));
            source.Add(4, "4", null);
            source.Add(5, "5", DateTime.UtcNow.Year + "-02-30");
            source.Add(6, "6", DateTime.UtcNow.AddMonths(-1).ToString("yyyy-MM"));
            source.Add(7, "7", DateTime.UtcNow.AddYears(1).ToString("yyyy"));
            await FollowAsync(host);
            await host.Fixture.RunSqlAsync("UPDATE \"AudioSeriesFollows\" SET \"FollowedAt\" = now() - interval '90 days'");

            await MusicArtistTests.RunAsync(host);
            await MusicArtistTests.RunAsync(host);
            var episodes = (await ReadAsync<PageResult<NewEpisodeV1>>(host, Episodes)).Items;
            CollectionAssert.AreEqual(new[] { "Episode 2", "Episode 6" }, episodes.Select(episode => episode.Title).ToArray());
            Assert.AreEqual((Series, "Die drei ???", "2", false), (episodes[0].SeriesId, episodes[0].SeriesName, episodes[0].Number, episodes[0].IsInLibrary));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM base.notifications"));
            using var cover = await host.SendAsync(HttpMethod.Get, episodes[0].CoverUrl + "?w=250");
            Assert.AreEqual(HttpStatusCode.OK, cover.StatusCode, await cover.Content.ReadAsStringAsync());

            using var away = await host.SendAsync(HttpMethod.Delete, Episodes + "/" + episodes[0].Id);
            Assert.AreEqual(HttpStatusCode.OK, away.StatusCode, await away.Content.ReadAsStringAsync());
            // Read again after a day: what was put away stays away, and what had a date ahead comes on its day.
            source.Add(3, "3", Day(-1));
            await host.Fixture.RunSqlAsync("UPDATE \"AudioSeries\" SET \"ReadAt\" = now() - interval '2 days'");
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual(2, source.SeriesReads);
            CollectionAssert.AreEqual(new[] { "Episode 3", "Episode 6" }, (await ReadAsync<PageResult<NewEpisodeV1>>(host, Episodes)).Items.Select(episode => episode.Title).ToArray());
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM base.notifications"));
            var told = (string)(await host.ScalarAsync("SELECT title || '|' || body FROM base.notifications ORDER BY id DESC LIMIT 1"))!;
            Assert.IsTrue(told is "Episode 3|Neue Folge von Die drei ???." or "Episode 3|New episode of Die drei ???.", told);
        }

        [TestMethod]
        public async Task FollowsAndProposals_AreTheProfilesOwn()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var source = new FakeSeries();
            source.Add(1, "1", Day(-2));
            await using var host = await CreateHostAsync(storage.Path, source);
            await FollowAsync(host);
            // Only another profile follows now.
            await host.Fixture.RunSqlAsync("""UPDATE "AudioSeriesFollows" SET "ProfileId" = 202, "AccountId" = 42, "FollowedAt" = now() - interval '30 days'""");
            await MusicArtistTests.RunAsync(host);
            var others = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"AudioSeriesProposals\" WHERE \"ProfileId\" = 202"))!;

            Assert.AreEqual(0, (await ReadAsync<PageResult<SeriesFollowV1>>(host, "/api/v1/audiobooks/series-follows")).Items.Count);
            Assert.AreEqual(0, (await ReadAsync<PageResult<NewEpisodeV1>>(host, Episodes)).Items.Count);
            using var cover = await host.SendAsync(HttpMethod.Get, Episodes + "/" + others + "/cover");
            Assert.AreEqual(HttpStatusCode.NotFound, cover.StatusCode);
            using var away = await host.SendAsync(HttpMethod.Delete, Episodes + "/" + others);
            Assert.AreEqual(HttpStatusCode.NotFound, away.StatusCode);
            using var ended = await host.SendAsync(HttpMethod.Delete, Follow);
            Assert.AreEqual(HttpStatusCode.OK, ended.StatusCode, await ended.Content.ReadAsStringAsync());
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"AudioSeriesProposals\" WHERE \"ProfileId\" = 202 AND \"DismissedAt\" IS NULL"));
        }

        [TestMethod]
        public async Task FailingMusicBrainz_KeepsEntriesAndProposals()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var source = new FakeSeries();
            source.Add(1, "1", Day(0));
            await using var host = await CreateHostAsync(storage.Path, source);
            await FollowAsync(host);
            await MusicArtistTests.RunAsync(host);

            source.IsAway = true;
            await host.Fixture.RunSqlAsync("UPDATE \"AudioSeries\" SET \"ReadAt\" = now() - interval '2 days'");
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual("Episode 1", (await ReadAsync<PageResult<NewEpisodeV1>>(host, Episodes)).Items.Single().Title);
            // Due again on the next pass.
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"ReadAt\" < now() - interval '1 day' FROM \"AudioSeries\""));

            using var follow = await host.SendAsync(HttpMethod.Put, "/api/v1/audiobooks/series-follows/11111111-0000-0000-0000-000000000000", new SaveSeriesFollowDataV1());
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, follow.StatusCode);
        }

        [TestMethod]
        public async Task Request_MakesOneWorkOfTheSeries_AndOneRequestForTheAudiobookOnly()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var source = new FakeSeries();
            source.Add(1, "242", Day(0));
            await using var host = await CreateHostAsync(storage.Path, source);
            await FollowAsync(host);
            await MusicArtistTests.RunAsync(host);
            var episode = (await ReadAsync<PageResult<NewEpisodeV1>>(host, Episodes)).Items.Single();
            Assert.IsFalse(episode.IsRequested);

            var first = await RequestAsync(host, episode.Id);
            var second = await RequestAsync(host, episode.Id);
            Assert.AreEqual(first, second);
            Assert.AreEqual("false|true|101|41", await host.ScalarAsync("""
                SELECT "IsEbookWanted"::text || '|' || "IsAudiobookWanted" || '|' || "RequestedByProfileId" || '|' || "RequestedByAccountId" FROM "AcquisitionRequests"
                """));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Works\""));
            Assert.AreEqual($"3||Episode 1|{DateTime.UtcNow.Year}|https://coverartarchive.org/release-group/dddddddd-0000-0000-0000-000000000001/front-500", await host.ScalarAsync("""
                SELECT "MediaTypeId" || '|' || coalesce("MediaSubtypeId"::text, '') || '|' || "CanonicalTitle" || '|' || "ReleaseYear" || '|' || "ImageUrl" FROM "Works"
                """));
            Assert.AreEqual("Die drei ???|musicbrainz|242.00", await host.ScalarAsync("""
                SELECT franchise."Name" || '|' || identity."Namespace" || '|' || work."FranchisePosition"
                FROM "Works" AS work
                JOIN "Franchises" AS franchise ON franchise."Id" = work."FranchiseId"
                JOIN "FranchiseExternalIdentities" AS identity ON identity."FranchiseId" = franchise."Id"
                """));
            Assert.IsTrue((await ReadAsync<PageResult<NewEpisodeV1>>(host, Episodes)).Items.Single().IsRequested);

            // The wish knows it is this episode of the series.
            var wantedId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"WantedItems\""))!;
            await using (var sql = new SqlContext(host.Fixture.Database))
            {
                await sql.BeginAsync(SqlAccessMode.ReadOnly);
                var target = await new LogicContext(sql).ReadWantedTargetAsync(wantedId, default);
                Assert.AreEqual((true, "Die drei ???", (decimal?)242m), (target.IsAudioPlayEpisode, target.SeriesName, target.SeriesPosition));
                var intent = AcquisitionSelectionLogic.ReadIntent(target, AcquisitionKind.Audiobook, null);
                CollectionAssert.IsSubsetOf(new[] { "Die drei ??? 242", "Die drei Fragezeichen 242" }, intent.Aliases!.ToArray());
            }

            // The release group is no catalog entry of the book: nothing refreshes it as one.
            var workId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Works\""))!;
            using var refreshed = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/works/{workId}/metadata");
            Assert.AreEqual(HttpStatusCode.BadRequest, refreshed.StatusCode, await refreshed.Content.ReadAsStringAsync());
        }

        [TestMethod]
        public async Task Request_OfAForeignOrRefusedEpisode_LeavesNothing()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var source = new FakeSeries();
            source.Add(1, "1", Day(-2));
            source.Add(2, "2", Day(-1));
            await using var host = await CreateHostAsync(storage.Path, source);
            await FollowAsync(host);
            await host.Fixture.RunSqlAsync("""UPDATE "AudioSeriesFollows" SET "FollowedAt" = now() - interval '30 days'""");
            await MusicArtistTests.RunAsync(host);
            var mine = (await ReadAsync<PageResult<NewEpisodeV1>>(host, Episodes)).Items.ToDictionary(episode => episode.Title, episode => episode.Id);

            // A user now, whose requests wait, one in the period.
            await host.Fixture.RunSqlAsync("""
                UPDATE "Accounts" SET "AccountRoleTypeId" = 2 WHERE "Id" = 41;
                UPDATE "RequestRules" SET "IsAutomaticApproval" = FALSE, "RequestLimit" = 1 WHERE "IsDefault";
                """);
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            await RequestAsync(host, mine["Episode 1"]);
            using var over = await host.SendAsync(HttpMethod.Post, $"{Episodes}/{mine["Episode 2"]}/request");
            Assert.AreEqual(HttpStatusCode.BadRequest, over.StatusCode);
            StringAssert.Contains(await over.Content.ReadAsStringAsync(), "request_limit");

            await host.Fixture.RunSqlAsync("""INSERT INTO "ProfileMediaRules" ("ProfileId", "MediaTypeId", "IsBlocked") VALUES (101, 3, TRUE)""");
            using var unseen = await host.SendAsync(HttpMethod.Post, $"{Episodes}/{mine["Episode 2"]}/request");
            Assert.AreEqual(HttpStatusCode.NotFound, unseen.StatusCode);

            await host.Fixture.RunSqlAsync("""
                INSERT INTO "AudioSeriesFollows" ("ProfileId", "SeriesId", "AccountId") SELECT 202, "SeriesId", 42 FROM "AudioSeriesFollows";
                INSERT INTO "AudioSeriesProposals" ("ProfileId", "SeriesId", "ReleaseGroupId") SELECT 202, "SeriesId", "ReleaseGroupId" FROM "AudioSeriesProposals" WHERE "ProfileId" = 101;
                """);
            var theirs = (long)(await host.ScalarAsync("""SELECT "Id" FROM "AudioSeriesProposals" WHERE "ProfileId" = 202 AND "ReleaseGroupId" LIKE '%2'"""))!;
            using var foreign = await host.SendAsync(HttpMethod.Post, $"{Episodes}/{theirs}/request");
            Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Works\""));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionRequests\""));
        }

        [TestMethod]
        public async Task SwitchOff_RequestsNothing_SwitchOn_RequestsEachNewEpisodeOnce()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var source = new FakeSeries();
            source.Add(1, "1", Day(-3));
            await using var host = await CreateHostAsync(storage.Path, source);
            await FollowAsync(host);
            await host.Fixture.RunSqlAsync("""UPDATE "AudioSeriesFollows" SET "FollowedAt" = now() - interval '30 days'""");
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionRequests\""));

            await FollowAsync(host, loadsAtOnce: true);
            Assert.IsTrue((await ReadAsync<PageResult<SeriesFollowV1>>(host, "/api/v1/audiobooks/series-follows")).Items.Single().LoadsAtOnce);
            // Episode 2 is an album here, so its request is refused; 3 is requested all the same, and 1 was proposed before the switch.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") OVERRIDING SYSTEM VALUE VALUES (900, 6, 'Episode 2');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (900, 'musicbrainz', 'dddddddd-0000-0000-0000-000000000002');
                UPDATE "AudioSeries" SET "ReadAt" = now() - interval '2 days';
                """);
            source.Add(2, "2", Day(-2));
            source.Add(3, "3", Day(-1));
            await MusicArtistTests.RunAsync(host);
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual("Episode 3|false|true", await host.ScalarAsync("""
                SELECT string_agg(work."CanonicalTitle" || '|' || request."IsEbookWanted"::text || '|' || request."IsAudiobookWanted", ',')
                FROM "AcquisitionRequests" AS request JOIN "Works" AS work ON work."Id" = request."WorkId"
                """));
            var episodes = (await ReadAsync<PageResult<NewEpisodeV1>>(host, Episodes)).Items;
            CollectionAssert.AreEqual(new[] { "Episode 3|True", "Episode 2|False", "Episode 1|False" },
                episodes.Select(episode => episode.Title + "|" + episode.IsRequested).ToArray());

            // Once: withdrawn, it is not asked for again. Another profile gets the same Work.
            await host.Fixture.RunSqlAsync("""
                UPDATE "AcquisitionRequests" SET "AcquisitionRequestStatusTypeId" = 9;
                INSERT INTO "AudioSeriesFollows" ("ProfileId", "SeriesId", "AccountId", "LoadsAtOnceSince") SELECT 202, "SeriesId", 42, now() - interval '1 day' FROM "AudioSeriesFollows";
                INSERT INTO "AudioSeriesProposals" ("ProfileId", "SeriesId", "ReleaseGroupId")
                    SELECT 202, "SeriesId", "ReleaseGroupId" FROM "AudioSeriesProposals" WHERE "ReleaseGroupId" LIKE '%3';
                """);
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual("101|9,202|1", await host.ScalarAsync("""
                SELECT string_agg("RequestedByProfileId" || '|' || CASE "AcquisitionRequestStatusTypeId" WHEN 9 THEN 9 ELSE 1 END, ',' ORDER BY "RequestedByProfileId")
                FROM "AcquisitionRequests"
                """));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Works\" WHERE \"MediaTypeId\" = 3"));
        }

        private static async Task<long> RequestAsync(Host host, long episodeId)
        {
            using var requested = await host.SendAsync(HttpMethod.Post, $"{Episodes}/{episodeId}/request");
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            return (await requested.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        }

        private static string Day(int fromToday) => DateTime.UtcNow.AddDays(fromToday).ToString("yyyy-MM-dd");

        private static Task<Host> CreateHostAsync(string storage, FakeSeries source) => LibraryTests.CreateHostAsync(storage, services: services =>
        {
            services.AddSingleton(new RequestPace<MusicBrainzClient>(TimeSpan.Zero));
            services.AddHttpClient<MusicBrainzClient>().ConfigurePrimaryHttpMessageHandler(() => source);
            services.AddHttpClient<CoverClient>().ConfigurePrimaryHttpMessageHandler(() => source);
        });

        private static async Task FollowAsync(Host host, bool loadsAtOnce = false)
        {
            using var followed = await host.SendAsync(HttpMethod.Put, Follow, new SaveSeriesFollowDataV1(loadsAtOnce));
            Assert.AreEqual(HttpStatusCode.OK, followed.StatusCode, await followed.Content.ReadAsStringAsync());
        }

        private static async Task<T> ReadAsync<T>(Host host, string path)
        {
            using var read = await host.SendAsync(HttpMethod.Get, path);
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            return (await read.Content.ReadFromJsonAsync<T>())!;
        }

        private sealed class FakeSeries : HttpMessageHandler
        {
            private readonly SortedDictionary<int, (string Number, string? Date)> _entries = [];

            public int SeriesReads { get; private set; }
            public bool IsAway { get; set; }

            public void Add(int episode, string number, string? date) => _entries[episode] = (number, date);

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var uri = request.RequestUri!;
                if (uri.Host == "coverartarchive.org")
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[64]]) });
                }

                if (IsAway)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                }

                if (uri.AbsolutePath == "/ws/2/series")
                {
                    return Json(new
                    {
                        series = new object[]
                        {
                            new { id = Series, name = "Die drei ???", disambiguation = "audio plays", type = "Release group series" },
                            new { id = "22222222-0000-0000-0000-000000000000", name = "Die drei ???", disambiguation = "novels", type = "Work series" }
                        }
                    });
                }

                if (uri.AbsolutePath != "/ws/2/series/" + Series)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                }

                SeriesReads++;
                var relations = _entries.Select(entry => new Dictionary<string, object>
                {
                    ["attribute-values"] = new { number = entry.Value.Number },
                    ["release_group"] = new Dictionary<string, object?>
                    {
                        ["id"] = $"dddddddd-0000-0000-0000-{entry.Key:000000000000}",
                        ["title"] = "Episode " + entry.Key,
                        ["first-release-date"] = entry.Value.Date ?? ""
                    }
                });
                return Json(new { id = Series, name = "Die drei ???", type = "Release group series", relations });
            }

            private static Task<HttpResponseMessage> Json(object body) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") });
        }
    }
}
