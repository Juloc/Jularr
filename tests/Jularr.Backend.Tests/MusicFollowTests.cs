using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Data.User.Request.V1;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    // Following an artist: what is proposed, told and requested. The discography is written into the tables, so no test depends on today's date.
    [TestClass]
    public sealed class MusicFollowTests
    {
        private const string Follow = "/api/v1/music/artists/1/follow";
        private const string NewReleases = "/api/v1/music/new-releases";

        [TestMethod]
        public async Task Releases_AreProposedOnce_OnlyWhenOutAfterFollowing_OfTheKindsThatCount()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var sources = new MusicArtistTests.FakeArtistSources();
            await using var host = await CreateHostAsync(storage.Path, sources);
            await SaveAsync(host, new SaveMusicFollowDataV1());
            await host.Fixture.RunSqlAsync("UPDATE \"PersonFollows\" SET \"FollowedAt\" = now() - interval '90 days'");

            await AddReleaseAsync(host, 1, "Before", Day(-100));
            await AddReleaseAsync(host, 2, "New", Day(-5));
            await AddReleaseAsync(host, 3, "Ahead", Day(10));
            await AddReleaseAsync(host, 4, "Undated", "NULL");
            await AddReleaseAsync(host, 9, "No Such Day", "to_char(current_date, 'YYYY') || '-02-30'");
            await AddReleaseAsync(host, 5, "Single", Day(-3), kind: 3);
            await AddReleaseAsync(host, 6, "Live", Day(-3), secondary: "1");
            await AddReleaseAsync(host, 7, "Last Month", "to_char(current_date - interval '1 month', 'YYYY-MM')");
            await AddReleaseAsync(host, 8, "This Year Or Later", "to_char(current_date + interval '1 year', 'YYYY')");

            await MusicArtistTests.RunAsync(host);
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual("Last Month,New", await ProposedAsync(host));

            // A later date does not propose again; what had a date ahead comes on its day.
            await host.Fixture.RunSqlAsync($"UPDATE \"MusicArtistReleases\" SET \"FirstReleaseDate\" = {Day(-1)} WHERE \"Title\" IN ('New', 'Ahead')");
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual("Ahead,Last Month,New", await ProposedAsync(host));

            await SaveAsync(host, new SaveMusicFollowDataV1(includesSingles: true, includesLive: true));
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual("Ahead,Last Month,Live,New,Single", await ProposedAsync(host));
            Assert.AreEqual(0, sources.ArtistReads);

            // A followed artist is read again after a day.
            await host.Fixture.RunSqlAsync("UPDATE \"MusicArtists\" SET \"ReadAt\" = now() - interval '2 days'");
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual(1, sources.ArtistReads);
        }

        [TestMethod]
        public async Task NewReleases_AreTheProfilesOwn_NewestFirst_AndCanBePutAway()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, new MusicArtistTests.FakeArtistSources());

            // Another profile follows the same artist.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "PersonFollows" ("ProfileId", "PersonId", "PersonRoleId", "AccountId", "IsOwnerSession", "FollowedAt") VALUES (202, 1, 9, 42, FALSE, now() - interval '30 days');
                """);
            await AddReleaseAsync(host, 1, "Older", Day(-9));
            await AddReleaseAsync(host, 2, "Newer", Day(-2));
            await MusicArtistTests.RunAsync(host);
            var others = (long)(await host.ScalarAsync("SELECT min(\"Id\") FROM \"FollowedReleases\" WHERE \"ProfileId\" = 202"))!;

            Assert.IsFalse((await ReadAsync<MusicFollowV1>(host, Follow)).IsFollowing);
            Assert.AreEqual(0, (await ReadAsync<PageResult<MusicFollowedArtistV1>>(host, "/api/v1/music/following")).Items.Count);
            Assert.AreEqual(0, (await ReadAsync<PageResult<MusicNewReleaseV1>>(host, NewReleases)).Items.Count);
            using var foreign = await host.SendAsync(HttpMethod.Delete, NewReleases + "/" + others);
            Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode);
            using var ended = await host.SendAsync(HttpMethod.Delete, Follow);
            Assert.AreEqual(HttpStatusCode.OK, ended.StatusCode, await ended.Content.ReadAsStringAsync());
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"FollowedReleases\" WHERE \"ProfileId\" = 202 AND \"DismissedAt\" IS NULL"));

            await SaveAsync(host, new SaveMusicFollowDataV1());
            await host.Fixture.RunSqlAsync("UPDATE \"PersonFollows\" SET \"FollowedAt\" = now() - interval '30 days' WHERE \"ProfileId\" = 101");
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual(1L, (await ReadAsync<PageResult<MusicFollowedArtistV1>>(host, "/api/v1/music/following")).Items.Single().PersonId);
            var first = (await ReadAsync<PageResult<MusicNewReleaseV1>>(host, NewReleases + "?pageSize=1")).Items.Single();
            Assert.AreEqual(("Newer", "Example Band"), (first.Title, first.ArtistName));
            Assert.AreEqual("Older", (await ReadAsync<PageResult<MusicNewReleaseV1>>(host, NewReleases + "?page=2&pageSize=1")).Items.Single().Title);

            using var away = await host.SendAsync(HttpMethod.Delete, NewReleases + "/" + first.Id);
            Assert.AreEqual(HttpStatusCode.OK, away.StatusCode, await away.Content.ReadAsStringAsync());
            var left = (await ReadAsync<PageResult<MusicNewReleaseV1>>(host, NewReleases)).Items.Single();
            Assert.AreEqual("Older", left.Title);

            // Requested by the profile: no longer proposed.
            using var opened = await host.SendAsync(HttpMethod.Post, $"/api/v1/music/artists/1/missing/{left.ReleaseGroupId}/work");
            var work = (await opened.Content.ReadFromJsonAsync<MusicAlbumWorkV1>())!.WorkId;
            using var requested = await host.SendAsync(HttpMethod.Post, $"/api/v1/works/{work}/requests", new CreateRequestDataV1(1));
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            Assert.AreEqual(0, (await ReadAsync<PageResult<MusicNewReleaseV1>>(host, NewReleases)).Items.Count);
        }

        [TestMethod]
        public async Task NewReleases_AreToldOnce_SeveralOfOneRunAsOneNotice()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, new MusicArtistTests.FakeArtistSources());
            await using var people = await BaseSessionTests.BasePeople.CreateAsync(host);
            var person = await people.SignInAsync("Listener");
            await host.Fixture.RunSqlAsync($"INSERT INTO \"AccountBaseUsers\" (\"AccountId\", \"BaseUserId\") VALUES (41, '{person.Person.Id}')");
            await SaveAsync(host, new SaveMusicFollowDataV1());
            await host.Fixture.RunSqlAsync("UPDATE \"PersonFollows\" SET \"FollowedAt\" = now() - interval '30 days'");
            await AddReleaseAsync(host, 1, "First", Day(-4));
            await AddReleaseAsync(host, 2, "Second", Day(-3));

            await MusicArtistTests.RunAsync(host);
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM base.notifications"));
            StringAssert.StartsWith((string)(await host.ScalarAsync("SELECT title FROM base.notifications"))!, "2 ");

            await AddReleaseAsync(host, 3, "Third", Day(-1));
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM base.notifications"));
            Assert.AreEqual("Third", await host.ScalarAsync("SELECT title FROM base.notifications ORDER BY id DESC LIMIT 1"));
        }

        [TestMethod]
        public async Task LoadsAtOnce_GoesAsARequestOfThePerson_WithApprovalAndLimit()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, new MusicArtistTests.FakeArtistSources());
            await SaveAsync(host, new SaveMusicFollowDataV1(loadsAtOnce: true));
            // A user now, whose requests wait for approval, one in the period.
            await host.Fixture.RunSqlAsync("""
                UPDATE "PersonFollows" SET "FollowedAt" = now() - interval '30 days', "LoadsAtOnceSince" = now() - interval '30 days';
                UPDATE "Accounts" SET "AccountRoleTypeId" = 2 WHERE "Id" = 41;
                UPDATE "RequestRules" SET "IsAutomaticApproval" = FALSE, "RequestLimit" = 1 WHERE "IsDefault";
                """);
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));

            await AddReleaseAsync(host, 1, "Wanted", Day(-4));
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual("41|101|1", await host.ScalarAsync("""
                SELECT "RequestedByAccountId" || '|' || "RequestedByProfileId" || '|' || "AcquisitionRequestStatusTypeId" FROM "AcquisitionRequests"
                """));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"WantedItems\""));

            await AddReleaseAsync(host, 2, "Over", Day(-3));
            await MusicArtistTests.RunAsync(host);
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionRequests\""));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"FollowedReleases\" WHERE \"LoadTriedAt\" IS NULL"));
            Assert.AreEqual("Over", (await ReadAsync<PageResult<MusicNewReleaseV1>>(host, NewReleases)).Items.Single().Title);
        }

        [TestMethod]
        public async Task ReleaseThatIsAnAudiobook_IsNeitherOpenedNorLoadedAsAnAlbum()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, new MusicArtistTests.FakeArtistSources());
            await SaveAsync(host, new SaveMusicFollowDataV1(loadsAtOnce: true));
            await host.Fixture.RunSqlAsync("""
                UPDATE "PersonFollows" SET "FollowedAt" = now() - interval '30 days', "LoadsAtOnceSince" = now() - interval '30 days';
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") OVERRIDING SYSTEM VALUE VALUES (900, 3, 'Episode');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (900, 'musicbrainz', 'dddddddd-0000-0000-0000-000000000001');
                """);
            await AddReleaseAsync(host, 1, "Episode", Day(-4));
            await MusicArtistTests.RunAsync(host);

            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionRequests\""));
            Assert.IsNull((await ReadAsync<PageResult<MusicNewReleaseV1>>(host, NewReleases)).Items.Single().WorkId);
            using var opened = await host.SendAsync(HttpMethod.Post, "/api/v1/music/artists/1/missing/dddddddd-0000-0000-0000-000000000001/work");
            Assert.AreEqual(HttpStatusCode.NotFound, opened.StatusCode, await opened.Content.ReadAsStringAsync());
        }

        private static string Day(int fromToday) => $"to_char(current_date + {fromToday}, 'YYYY-MM-DD')";

        private static Task AddReleaseAsync(Host host, int number, string title, string date, int kind = 1, string secondary = "") => host.Fixture.RunSqlAsync($"""
            INSERT INTO "MusicArtistReleases" ("PersonId", "ReleaseGroupId", "Title", "AlbumKindId", "SecondaryKindIds", "FirstReleaseDate")
            VALUES (1, 'dddddddd-0000-0000-0000-{number:000000000000}', '{title}', {kind}, ARRAY[{secondary}]::smallint[], {date});
            """);

        private static async Task<string> ProposedAsync(Host host) => (string)(await host.ScalarAsync("""
            SELECT string_agg(release."Title", ',' ORDER BY release."Title")
            FROM "FollowedReleases" AS item JOIN "MusicArtistReleases" AS release ON release."ReleaseGroupId" = item."ReleaseKey"
            """))!;

        // The artist of MusicArtistTests, read just now, so a run asks no provider.
        private static async Task<Host> CreateHostAsync(string storage, MusicArtistTests.FakeArtistSources sources)
        {
            var host = await MusicArtistTests.CreateHostAsync(storage, sources);
            await host.Fixture.RunSqlAsync("INSERT INTO \"MusicArtists\" (\"PersonId\") VALUES (1)");
            return host;
        }

        private static async Task SaveAsync(Host host, SaveMusicFollowDataV1 data)
        {
            using var saved = await host.SendAsync(HttpMethod.Put, Follow, data);
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
        }

        private static async Task<T> ReadAsync<T>(Host host, string path)
        {
            using var read = await host.SendAsync(HttpMethod.Get, path);
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            return (await read.Content.ReadFromJsonAsync<T>())!;
        }
    }
}
