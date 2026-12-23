using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Listening.V1;
using Jularr.Integrations.Logic.Common;
using Jularr.Integrations.Logic.Dnb;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    // Following a book author: search, follow, what is proposed and told. The DNB is a fake.
    [TestClass]
    public sealed class BookAuthorTests
    {
        private const string Follow = "/api/v1/audiobooks/author-follows/" + FakeDnb.Fitzek;
        private const string Follows = "/api/v1/audiobooks/author-follows";
        private const string New = "/api/v1/audiobooks/new-audiobooks";

        [TestMethod]
        public async Task Author_IsSearched_AndFollowedWithTheirTitles()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var dnb = new FakeDnb();
            dnb.Add("Die Therapie", "2006", narrator: "Jäger, Simon");
            await using var host = await CreateHostAsync(storage.Path, dnb);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "People" ("Id", "Name") OVERRIDING SYSTEM VALUE VALUES (900, 'Sebastian Fitzek');
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") OVERRIDING SYSTEM VALUE VALUES (900, 3, 'Das Kind');
                INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (900, 900, 7, 1);
                """);

            var found = await ReadAsync<AuthorSourceV1[]>(host, "/api/v1/audiobooks/author-sources?query=sebastian%20fitzek");
            Assert.AreEqual((FakeDnb.Fitzek, "Sebastian Fitzek", "1971-", 1), (found.Single().AuthorId, found.Single().Name, found.Single().LifeDates, found.Single().RecordCount));

            await FollowAsync(host);
            var reads = dnb.Queries.Count;
            await FollowAsync(host, loadsAtOnce: true);
            Assert.AreEqual(reads, dnb.Queries.Count);
            var follow = (await ReadAsync<PageResult<AuthorFollowV1>>(host, Follows)).Items.Single();
            Assert.AreEqual((FakeDnb.Fitzek, "Sebastian Fitzek", (long?)900, true), (follow.AuthorId, follow.Name, follow.PersonId, follow.LoadsAtOnce));
            Assert.AreEqual("therapie|2006|Simon Jäger", await host.ScalarAsync("SELECT \"TitleKey\" || '|' || \"FirstReleaseDate\" || '|' || \"Narrators\"[1] FROM \"BookAuthorEntries\""));

            using var unknown = await host.SendAsync(HttpMethod.Put, "/api/v1/audiobooks/author-follows/999999999", new SaveAuthorFollowDataV1());
            Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);
        }

        [TestMethod]
        public async Task NewTitles_AreProposedAndToldOnce_ReissuesNever_AnnouncedInTheirMonth_PutAwayStaysAway()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var dnb = new FakeDnb();
            await using var host = await CreateHostAsync(storage.Path, dnb);
            await using var people = await BaseSessionTests.BasePeople.CreateAsync(host);
            var person = await people.SignInAsync("Listener");
            await host.Fixture.RunSqlAsync($"INSERT INTO \"AccountBaseUsers\" (\"AccountId\", \"BaseUserId\") VALUES (41, '{person.Person.Id}')");
            dnb.Add("Die Therapie", "2006");
            dnb.Add("Die Therapie (Ungekürzte Lesung)", Month(0));
            dnb.Add("Noah", Month(0), isbn: "9783839822814");
            dnb.Add("Der Nachbar", Month(1)[..4], announced: Month(1).Replace("-", ""));
            dnb.Add("Splitter", Month(0));
            dnb.Add("Splitter (Das Hörspiel)", Month(0));
            dnb.Add("Nur Jahr", DateTime.UtcNow.Year.ToString());
            await FollowAsync(host);
            // Followed on the first of last month: this month is after it, next month is not there yet.
            await host.Fixture.RunSqlAsync("UPDATE \"BookAuthorFollows\" SET \"FollowedAt\" = date_trunc('month', now()) - interval '1 month'");
            // The library hears "Splitter" as a reading, and has an audio file of Noah's ISBN under another name.
            var rootId = await LibraryTests.CreateRootAsync(host, await LibraryTests.CreateMountAsync(host), "Books", MediaType.Book);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "People" ("Id", "Name") OVERRIDING SYSTEM VALUE VALUES (900, 'Sebastian Fitzek');
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") OVERRIDING SYSTEM VALUE VALUES (900, 3, 'Splitter'), (901, 3, 'Anders');
                INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (900, 900, 7, 1);
                INSERT INTO "WorkEditions" ("Id", "WorkId", "EditionFormatId") OVERRIDING SYSTEM VALUE VALUES (900, 900, 3), (901, 901, 3);
                INSERT INTO "WorkEditionExternalIdentities" ("WorkEditionId", "Namespace", "Value") VALUES (901, 'isbn', '978-3-8398-2281-4');
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") OVERRIDING SYSTEM VALUE VALUES (900, 900, 900), (901, 901, 901);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") OVERRIDING SYSTEM VALUE VALUES (900, 900, 900, 2), (901, 901, 901, 2);
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId")
                    VALUES ({rootId}, 'a/900', 1, now(), now(), 900), ({rootId}, 'a/901', 1, now(), now(), 901);
                """);

            await MusicArtistTests.RunAsync(host);
            await MusicArtistTests.RunAsync(host);
            var proposed = (await ReadAsync<PageResult<NewAudiobookV1>>(host, New)).Items;
            Assert.AreEqual("Noah|Audiobook|True,Splitter|AudioPlay|False,Splitter|Audiobook|True",
                string.Join(",", proposed.Select(item => item.Title + "|" + item.Kind + "|" + item.IsInLibrary).Order(StringComparer.Ordinal)));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM base.notifications"));
            var told = (string)(await host.ScalarAsync("SELECT title || '|' || body FROM base.notifications"))!;
            Assert.IsTrue(told is "Splitter|Neu von Sebastian Fitzek." or "Splitter|New from Sebastian Fitzek.", told);

            var play = proposed.Single(item => item.Kind == EditionFormat.AudioPlay);
            using var away = await host.SendAsync(HttpMethod.Delete, New + "/" + play.Id);
            Assert.AreEqual(HttpStatusCode.OK, away.StatusCode, await away.Content.ReadAsStringAsync());
            // Read again after a day: the announced month has come; what was put away stays away.
            dnb.Clear();
            dnb.Add("Splitter (Das Hörspiel)", Month(0));
            dnb.Add("Der Nachbar", Month(0)[..4], announced: Month(0).Replace("-", ""));
            await host.Fixture.RunSqlAsync("UPDATE \"BookAuthors\" SET \"ReadAt\" = now() - interval '2 days'");
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual("Der Nachbar", (await ReadAsync<PageResult<NewAudiobookV1>>(host, New)).Items.Single().Title);
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM base.notifications"));
        }

        [TestMethod]
        public async Task FollowsAndProposals_AreTheProfilesOwn()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var dnb = new FakeDnb();
            dnb.Add("Noah", Month(0));
            await using var host = await CreateHostAsync(storage.Path, dnb);
            await FollowAsync(host);
            // Only another profile follows now.
            await host.Fixture.RunSqlAsync("""UPDATE "BookAuthorFollows" SET "ProfileId" = 202, "AccountId" = 42, "FollowedAt" = now() - interval '60 days'""");
            await MusicArtistTests.RunAsync(host);
            var others = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"BookAuthorProposals\" WHERE \"ProfileId\" = 202"))!;

            Assert.AreEqual(0, (await ReadAsync<PageResult<AuthorFollowV1>>(host, Follows)).Items.Count);
            Assert.AreEqual(0, (await ReadAsync<PageResult<NewAudiobookV1>>(host, New)).Items.Count);
            using var away = await host.SendAsync(HttpMethod.Delete, New + "/" + others);
            Assert.AreEqual(HttpStatusCode.NotFound, away.StatusCode);
            using var ended = await host.SendAsync(HttpMethod.Delete, Follow);
            Assert.AreEqual(HttpStatusCode.OK, ended.StatusCode, await ended.Content.ReadAsStringAsync());
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"BookAuthorProposals\" WHERE \"ProfileId\" = 202 AND \"DismissedAt\" IS NULL"));
        }

        [TestMethod]
        public async Task FailingDnb_KeepsTitlesAndProposals()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var dnb = new FakeDnb();
            dnb.Add("Noah", Month(0));
            await using var host = await CreateHostAsync(storage.Path, dnb);
            await FollowAsync(host);
            await host.Fixture.RunSqlAsync("""UPDATE "BookAuthorFollows" SET "FollowedAt" = now() - interval '60 days'""");
            await MusicArtistTests.RunAsync(host);

            dnb.Status = HttpStatusCode.ServiceUnavailable;
            await host.Fixture.RunSqlAsync("UPDATE \"BookAuthors\" SET \"ReadAt\" = now() - interval '2 days'");
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual("Noah", (await ReadAsync<PageResult<NewAudiobookV1>>(host, New)).Items.Single().Title);
            // Due again on the next pass.
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"ReadAt\" < now() - interval '1 day' FROM \"BookAuthors\""));

            using var follow = await host.SendAsync(HttpMethod.Put, "/api/v1/audiobooks/author-follows/999999999", new SaveAuthorFollowDataV1());
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, follow.StatusCode);
        }

        // "yyyy-MM", this month or one ahead.
        private static string Month(int ahead) => DateTime.UtcNow.AddMonths(ahead).ToString("yyyy-MM");

        private static Task<Host> CreateHostAsync(string storage, FakeDnb dnb) => LibraryTests.CreateHostAsync(storage, services: services =>
        {
            services.AddSingleton(new RequestPace<DnbClient>(TimeSpan.Zero));
            services.AddHttpClient<DnbClient>().ConfigurePrimaryHttpMessageHandler(() => dnb);
        });

        private static async Task FollowAsync(Host host, bool loadsAtOnce = false)
        {
            using var followed = await host.SendAsync(HttpMethod.Put, Follow, new SaveAuthorFollowDataV1(loadsAtOnce));
            Assert.AreEqual(HttpStatusCode.OK, followed.StatusCode, await followed.Content.ReadAsStringAsync());
        }

        private static async Task<T> ReadAsync<T>(Host host, string path)
        {
            using var read = await host.SendAsync(HttpMethod.Get, path);
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            return (await read.Content.ReadFromJsonAsync<T>())!;
        }
    }
}
