using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Listening.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Integrations.Logic.Apple;
using Jularr.Integrations.Logic.Common;
using Jularr.Integrations.Logic.Dnb;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    // Following a book author: search, follow, what is proposed and told. The DNB and Apple are fakes.
    [TestClass]
    public sealed class BookAuthorTests
    {
        private const string Follow = "/api/v1/audiobooks/author-follows/" + FakeDnb.Fitzek;
        private const string Follows = "/api/v1/audiobooks/author-follows";
        private const string New = "/api/v1/audiobooks/new-audiobooks";

        [TestMethod]
        public async Task Follow_ReadsOnePage_AndTheJobReadsTheTitlesOnce()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var dnb = new FakeDnb();
            dnb.Add("Die Therapie", "2006", narrator: "Jäger, Simon");
            for (var i = 0; i < 100; i++) dnb.Add("Filler " + i, "2001", content: "txt");
            await using var host = await CreateHostAsync(storage.Path, dnb);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "People" ("Id", "Name") OVERRIDING SYSTEM VALUE VALUES (900, 'Sebastian Fitzek');
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") OVERRIDING SYSTEM VALUE VALUES (900, 3, 'Das Kind');
                INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (900, 900, 7, 1);
                """);

            var found = await ReadAsync<AuthorSourceV1[]>(host, "/api/v1/audiobooks/author-sources?query=sebastian%20fitzek");
            Assert.AreEqual((FakeDnb.Fitzek, "Sebastian Fitzek", "1971-", 100), (found.Single().AuthorId, found.Single().Name, found.Single().LifeDates, found.Single().RecordCount));

            dnb.Queries.Clear();
            await FollowAsync(host);
            await FollowAsync(host, loadsAtOnce: true);
            Assert.AreEqual(1, dnb.Queries.Count);
            var follow = (await ReadAsync<PageResult<AuthorFollowV1>>(host, Follows)).Items.Single();
            Assert.AreEqual((FakeDnb.Fitzek, "Sebastian Fitzek", (long?)900, true), (follow.AuthorId, follow.Name, follow.PersonId, follow.LoadsAtOnce));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"ReadAt\" IS NULL AND NOT EXISTS (SELECT 1 FROM \"BookAuthorEntries\") FROM \"BookAuthors\""));
            // A second profile follows before the job ran.
            await host.Fixture.RunSqlAsync("""INSERT INTO "BookAuthorFollows" ("ProfileId", "AuthorId", "AccountId", "IsOwnerSession") SELECT 202, "Id", 42, FALSE FROM "BookAuthors";""");

            // Away at first: still unread, so the next run asks again.
            dnb.Status = HttpStatusCode.ServiceUnavailable;
            await MusicArtistTests.RunAsync(host);
            dnb.Status = HttpStatusCode.OK;
            dnb.Queries.Clear();
            await MusicArtistTests.RunAsync(host);
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual(2, dnb.Queries.Count);
            Assert.AreEqual("therapie|2006|Simon Jäger|true", await host.ScalarAsync(
                "SELECT \"TitleKey\" || '|' || \"FirstReleaseDate\" || '|' || \"Narrators\"[1] || '|' || (\"SeenAt\" IS NULL)::text FROM \"BookAuthorEntries\""));

            using var unknown = await host.SendAsync(HttpMethod.Put, "/api/v1/audiobooks/author-follows/999999999", new SaveAuthorFollowDataV1());
            Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);
        }

        [TestMethod]
        public async Task NewTitles_AreProposedAndToldOnce_FromTheMonthOfFollowing_AYearOnlyWhenItAppearsLater()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var dnb = new FakeDnb();
            await using var host = await CreateHostAsync(storage.Path, dnb);
            await using var people = await BaseSessionTests.BasePeople.CreateAsync(host);
            var person = await people.SignInAsync("Listener");
            await host.Fixture.RunSqlAsync($"INSERT INTO \"AccountBaseUsers\" (\"AccountId\", \"BaseUserId\") VALUES (41, '{person.Person.Id}')");
            var year = DateTime.UtcNow.Year;
            dnb.Add("Die Therapie", "2006");
            dnb.Add("Die Therapie (Ungekürzte Lesung)", Month(0));
            dnb.Add("Vormonat", Month(-1)[..4], announced: Month(-1).Replace("-", ""));
            dnb.Add("Noah", Month(0), isbn: "9783839822814");
            dnb.Add("Der Nachbar", Month(1)[..4], announced: Month(1).Replace("-", ""));
            dnb.Add("Splitter", Month(0));
            dnb.Add("Splitter (Das Hörspiel)", Month(0));
            dnb.Add("Nur Jahr", year.ToString());
            await FollowAsync(host);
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
            Assert.AreEqual("Noah|Audiobook|True,Splitter|AudioPlay|False,Splitter|Audiobook|True", Listed(proposed));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM base.notifications"));
            var told = (string)(await host.ScalarAsync("SELECT title || '|' || body FROM base.notifications"))!;
            Assert.IsTrue(told is "Splitter|Neu von Sebastian Fitzek." or "Splitter|New from Sebastian Fitzek.", told);

            var play = proposed.Single(item => item.Kind == EditionFormat.AudioPlay);
            using var away = await host.SendAsync(HttpMethod.Delete, New + "/" + play.Id);
            Assert.AreEqual(HttpStatusCode.OK, away.StatusCode, await away.Content.ReadAsStringAsync());
            // Read again after a day: the announced month has come, a year's title appeared; what was put away stays away.
            dnb.Clear();
            dnb.Add("Splitter (Das Hörspiel)", Month(0));
            dnb.Add("Der Nachbar", Month(0)[..4], announced: Month(0).Replace("-", ""));
            dnb.Add("Nur Jahr", year.ToString());
            dnb.Add("Neu im Jahr", year.ToString());
            dnb.Add("Aus dem Vorjahr", (year - 1).ToString());
            await host.Fixture.RunSqlAsync("UPDATE \"BookAuthors\" SET \"TriedAt\" = now() - interval '2 days'");
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual("Der Nachbar|Audiobook|False,Neu im Jahr|Audiobook|False", Listed((await ReadAsync<PageResult<NewAudiobookV1>>(host, New)).Items));
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM base.notifications"));
            // Read once more: what appeared keeps when it did.
            const string appeared = "SELECT string_agg(\"Title\" || \"SeenAt\"::text, ',' ORDER BY \"Title\") FROM \"BookAuthorEntries\" WHERE \"SeenAt\" IS NOT NULL";
            var seen = (string)(await host.ScalarAsync(appeared))!;
            StringAssert.StartsWith(seen, "Aus dem Vorjahr");
            StringAssert.Contains(seen, "Neu im Jahr");
            await host.Fixture.RunSqlAsync("UPDATE \"BookAuthors\" SET \"TriedAt\" = now() - interval '2 days'");
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual(seen, await host.ScalarAsync(appeared));
        }

        private static string Listed(IEnumerable<NewAudiobookV1> items) =>
            string.Join(",", items.Select(item => item.Title + "|" + item.Kind + "|" + item.IsInLibrary).Order(StringComparer.Ordinal));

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
            await host.Fixture.RunSqlAsync("UPDATE \"BookAuthors\" SET \"TriedAt\" = now() - interval '2 days'");
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual("Noah", (await ReadAsync<PageResult<NewAudiobookV1>>(host, New)).Items.Single().Title);
            // Due again on the next pass.
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"TriedAt\" < now() - interval '1 day' FROM \"BookAuthors\""));

            using var follow = await host.SendAsync(HttpMethod.Put, "/api/v1/audiobooks/author-follows/999999999", new SaveAuthorFollowDataV1());
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, follow.StatusCode);
        }

        [TestMethod]
        public async Task Request_MakesOneBook_AndOneGermanAudiobookRequest()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var dnb = new FakeDnb();
            dnb.Add("Noah (Ungekürzte Lesung)", Month(0));
            dnb.Add("Noah (Das Hörspiel)", Month(0));
            await using var host = await CreateHostAsync(storage.Path, dnb);
            var proposed = await ProposeAsync(host);
            var reading = proposed.Single(item => item.Kind == EditionFormat.Audiobook);
            var play = proposed.Single(item => item.Kind == EditionFormat.AudioPlay);

            Assert.IsFalse(reading.IsRequested);
            var first = await RequestAsync(host, reading.Id);
            Assert.AreEqual(first, await RequestAsync(host, reading.Id));
            // The book has one audiobook wish so far: the play is not answered with the reading's request.
            using var beside = await host.SendAsync(HttpMethod.Post, $"{New}/{play.Id}/request");
            Assert.AreEqual(HttpStatusCode.BadRequest, beside.StatusCode);
            StringAssert.Contains(await beside.Content.ReadAsStringAsync(), "in_use");
            Assert.AreEqual("false|true|3|de|101|41", await host.ScalarAsync("""
                SELECT "IsEbookWanted"::text || '|' || "IsAudiobookWanted" || '|' || "AudioEditionFormatId" || '|' || "ContentLanguage" || '|' || "RequestedByProfileId" || '|' || "RequestedByAccountId" FROM "AcquisitionRequests"
                """));
            Assert.AreEqual($"3|Noah|{DateTime.UtcNow.Year}|Sebastian Fitzek", await host.ScalarAsync("""
                SELECT string_agg(work."MediaTypeId" || '|' || work."CanonicalTitle" || '|' || work."ReleaseYear" || '|' || creator."Creator", ',')
                FROM "Works" AS work JOIN "WorkCreators" AS creator ON creator."WorkId" = work."Id"
                """));

            var listed = (await ReadAsync<PageResult<NewAudiobookV1>>(host, New)).Items.ToDictionary(item => item.Id, item => item.IsRequested);
            Assert.AreEqual((true, false), (listed[reading.Id], listed[play.Id]));

            // The search gets the author, the plain title and German.
            var wantedId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"WantedItems\""))!;
            await using var sql = new SqlContext(host.Fixture.Database);
            await sql.BeginAsync(SqlAccessMode.ReadOnly);
            var target = await new LogicContext(sql).ReadWantedTargetAsync(wantedId, default);
            Assert.AreEqual(("Noah", "Sebastian Fitzek", "de"), (target.CanonicalTitle, target.Author, target.RequestedLocales.Single()));
        }

        [TestMethod]
        public async Task Request_OfAPlay_IsSearchedAsAPlay_AndBringsNoReading()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var dnb = new FakeDnb();
            dnb.Add("Noah (Ungekürzte Lesung)", Month(0));
            dnb.Add("Noah (Das Hörspiel)", Month(0));
            await using var host = await CreateHostAsync(storage.Path, dnb);
            var proposed = await ProposeAsync(host);
            var play = proposed.Single(item => item.Kind == EditionFormat.AudioPlay);

            var first = await RequestAsync(host, play.Id);
            Assert.AreEqual(first, await RequestAsync(host, play.Id));
            using var beside = await host.SendAsync(HttpMethod.Post, $"{New}/{proposed.Single(item => item.Kind == EditionFormat.Audiobook).Id}/request");
            Assert.AreEqual(HttpStatusCode.BadRequest, beside.StatusCode);

            var wantedId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"WantedItems\""))!;
            await using var sql = new SqlContext(host.Fixture.Database);
            await sql.BeginAsync(SqlAccessMode.ReadOnly);
            var target = await new LogicContext(sql).ReadWantedTargetAsync(wantedId, default);
            Assert.AreEqual(EditionFormat.AudioPlay, target.AudioEditionFormatId);
            Assert.AreEqual("Noah Hörspiel", AcquisitionSelectionLogic.ReadIntent(target, AcquisitionKind.Audiobook, null).Aliases[0]);
        }

        [TestMethod]
        public async Task Request_OfABookTheLibraryHas_MakesNoSecondWork()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var dnb = new FakeDnb();
            dnb.Add("Die Therapie", Month(0));
            dnb.Add("Splitter", Month(0), isbn: "9783785782361");
            await using var host = await CreateHostAsync(storage.Path, dnb);
            var proposed = (await ProposeAsync(host)).ToDictionary(item => item.Title, item => item.Id);
            // One e-book by its title, with the genre it carries, and one by its ISBN under another title.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "People" ("Id", "Name") OVERRIDING SYSTEM VALUE VALUES (900, 'Sebastian Fitzek');
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") OVERRIDING SYSTEM VALUE VALUES (900, 3, 'Die Therapie: Psychothriller'), (901, 3, 'Splinter');
                INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (900, 900, 7, 1);
                INSERT INTO "WorkEditions" ("Id", "WorkId") OVERRIDING SYSTEM VALUE VALUES (901, 901);
                INSERT INTO "WorkEditionExternalIdentities" ("WorkEditionId", "Namespace", "Value") VALUES (901, 'isbn', '978-3-7857-8236-1');
                """);

            await RequestAsync(host, proposed["Die Therapie"]);
            await RequestAsync(host, proposed["Splitter"]);
            Assert.AreEqual("900,901", await host.ScalarAsync("""SELECT string_agg("WorkId"::text, ',' ORDER BY "WorkId") FROM "AcquisitionRequests" """));
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"Works\""));
        }

        [TestMethod]
        public async Task Request_WithoutTheRight_LeavesNothing()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var dnb = new FakeDnb();
            dnb.Add("Noah", Month(0));
            dnb.Add("Splitter", Month(0));
            await using var host = await CreateHostAsync(storage.Path, dnb);
            var proposed = (await ProposeAsync(host)).ToDictionary(item => item.Title, item => item.Id);
            // A user now, whose requests wait, one in the period.
            await host.Fixture.RunSqlAsync("""
                UPDATE "Accounts" SET "AccountRoleTypeId" = 2 WHERE "Id" = 41;
                UPDATE "RequestRules" SET "IsAutomaticApproval" = FALSE, "RequestLimit" = 1 WHERE "IsDefault";
                """);
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            await RequestAsync(host, proposed["Noah"]);
            using var over = await host.SendAsync(HttpMethod.Post, $"{New}/{proposed["Splitter"]}/request");
            Assert.AreEqual(HttpStatusCode.BadRequest, over.StatusCode);
            StringAssert.Contains(await over.Content.ReadAsStringAsync(), "request_limit");

            await host.Fixture.RunSqlAsync("""INSERT INTO "ProfileMediaRules" ("ProfileId", "MediaTypeId", "IsBlocked") VALUES (101, 3, TRUE)""");
            using var blocked = await host.SendAsync(HttpMethod.Post, $"{New}/{proposed["Splitter"]}/request");
            Assert.AreEqual(HttpStatusCode.NotFound, blocked.StatusCode);
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'Requests'");
            using var off = await host.SendAsync(HttpMethod.Post, $"{New}/{proposed["Splitter"]}/request");
            Assert.AreEqual(HttpStatusCode.Forbidden, off.StatusCode);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Works\""));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionRequests\""));
        }

        [TestMethod]
        public async Task SwitchOff_RequestsNothing_SwitchOn_RequestsEachNewTitleOnce()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var dnb = new FakeDnb();
            dnb.Add("Vor dem Schalter", Month(0));
            await using var host = await CreateHostAsync(storage.Path, dnb);
            await ProposeAsync(host);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionRequests\""));

            await FollowAsync(host, loadsAtOnce: true);
            // One of the new titles is excluded here, so its request is refused; the other is requested all the same.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "People" ("Id", "Name") OVERRIDING SYSTEM VALUE VALUES (900, 'Sebastian Fitzek');
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") OVERRIDING SYSTEM VALUE VALUES (900, 3, 'Abgelehnt');
                INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (900, 900, 7, 1);
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (900, 'openlibrary', 'OL1W');
                INSERT INTO "WorkExclusions" ("Id", "MediaTypeId", "Title") OVERRIDING SYSTEM VALUE VALUES (1, 3, 'Abgelehnt');
                INSERT INTO "WorkExclusionIdentities" ("WorkExclusionId", "Namespace", "Value") VALUES (1, 'openlibrary', 'OL1W');
                UPDATE "BookAuthors" SET "TriedAt" = now() - interval '2 days';
                """);
            dnb.Add("Abgelehnt", Month(0));
            dnb.Add("Danach", Month(0));
            dnb.Add("Nur gespielt (Das Hörspiel)", Month(0));
            await MusicArtistTests.RunAsync(host);
            await MusicArtistTests.RunAsync(host);
            const string requested = """
                SELECT string_agg(work."CanonicalTitle" || '|' || request."AudioEditionFormatId", ',' ORDER BY work."CanonicalTitle")
                FROM "AcquisitionRequests" AS request JOIN "Works" AS work ON work."Id" = request."WorkId"
                """;
            Assert.AreEqual("Danach|3,Nur gespielt|5", await host.ScalarAsync(requested));
            Assert.AreEqual(3L, await host.ScalarAsync("SELECT count(*) FROM \"BookAuthorProposals\" WHERE \"LoadTriedAt\" IS NOT NULL"));

            // Once: withdrawn, it is not asked for again.
            await host.Fixture.RunSqlAsync("UPDATE \"AcquisitionRequests\" SET \"AcquisitionRequestStatusTypeId\" = 9");
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionRequests\""));
        }

        [TestMethod]
        public async Task Apple_JoinsTheDnbsEntries_AndItsFirstReadBringsNoOldTitle()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var dnb = new FakeDnb();
            dnb.Add("Die Therapie", "2006");
            dnb.Add("Noah (Ungekürzte Lesung)", DateTime.UtcNow.Year.ToString());
            var apple = new FakeApple();
            // A new edition of an old book, an old title only Apple has, a title of this month in both stores.
            apple.Add("Die Therapie", Month(0) + "-01");
            apple.Add("Alt bei Apple", "2015-05-01");
            apple.Add("Noah", Month(0) + "-01");
            apple.Add("Noah", Month(0) + "-02", store: "US");
            await using var host = await CreateHostAsync(storage.Path, dnb, apple);
            await FollowAsync(host);
            await MusicArtistTests.RunAsync(host);

            var proposed = (await ReadAsync<PageResult<NewAudiobookV1>>(host, New)).Items.Single();
            Assert.AreEqual(("Noah", "de", Month(0)), (proposed.Title, proposed.Language, proposed.FirstReleaseDate));
            const string entries = """
                SELECT string_agg("Title" || '|' || "Language" || '|' || "FirstReleaseDate" || '|' || "FromDnb"::text || "FromApple"::text || ("SeenAt" IS NULL)::text, ',' ORDER BY "Title")
                FROM "BookAuthorEntries"
                """;
            Assert.AreEqual($"Alt bei Apple|de|2015-05|falsetruetrue,Die Therapie|de|2006|truetruetrue,Noah|de|{Month(0)}|truetruetrue", await host.ScalarAsync(entries));

            // Gone at Apple: what only Apple had goes, what the DNB has stays with its own date. A title that appears later is marked as such.
            apple.Clear();
            apple.Add("Später", Month(0) + "-01");
            await host.Fixture.RunSqlAsync("UPDATE \"BookAuthors\" SET \"AppleTriedAt\" = now() - interval '2 days'");
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual($"Die Therapie|de|2006|truefalsetrue,Noah|de|{DateTime.UtcNow.Year}|truefalsetrue,Später|de|{Month(0)}|falsetruefalse", await host.ScalarAsync(entries));
        }

        [TestMethod]
        public async Task ATitleWithItsSubtitle_IsTheSameBook_AndProposedOnce()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var dnb = new FakeDnb();
            dnb.Add("Zehn Nächte", "2010");
            var apple = new FakeApple();
            apple.Add("Zehn Nächte: Kurze Geschichten", Month(0) + "-01");      // the DNB's old book again
            apple.Add("Der Morgen", Month(0) + "-01");
            apple.Add("Der Morgen – Wer ist da?", Month(0) + "-01");
            apple.Add("Der Unfall – Wem traust du?", Month(0) + "-01");
            apple.Add("Insel", "2015-05-01");
            apple.Add("Insel: Die Rückkehr", Month(0) + "-01");                 // years later: a book of its own
            await using var host = await CreateHostAsync(storage.Path, dnb, apple);
            await FollowAsync(host);
            await MusicArtistTests.RunAsync(host);
            string[] expected = ["Der Morgen", "Der Unfall – Wem traust du?", "Insel: Die Rückkehr"];
            async Task<string[]> TitlesAsync() => [.. (await ReadAsync<PageResult<NewAudiobookV1>>(host, New)).Items.Select(item => item.Title).Order(StringComparer.Ordinal)];
            CollectionAssert.AreEqual(expected, await TitlesAsync());

            // The DNB lists it later, without the subtitle.
            dnb.Add("Der Unfall", Month(0)[..4]);
            await host.Fixture.RunSqlAsync("UPDATE \"BookAuthors\" SET \"TriedAt\" = now() - interval '2 days'");
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual("1", await host.ScalarAsync("""SELECT count(*)::text FROM "BookAuthorEntries" WHERE "Title" = 'Der Unfall' AND "SeenAt" IS NOT NULL"""));
            CollectionAssert.AreEqual(expected, await TitlesAsync());
        }

        [TestMethod]
        public async Task Titles_AreProposedInTheProfilesLanguages_AndRequestedInTheTitlesLanguage()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var dnb = new FakeDnb();
            dnb.Add("Anderes", "2001", content: "txt");
            var apple = new FakeApple();
            apple.Add("Noah", Month(0) + "-01");
            apple.Add("Noah", Month(0) + "-01", description: FakeApple.English, store: "US");
            apple.Add("The Gift", Month(0) + "-01", description: FakeApple.English, store: "US");
            await using var host = await CreateHostAsync(storage.Path, dnb, apple);
            await FollowAsync(host);
            await host.Fixture.RunSqlAsync("""
                UPDATE "Profiles" SET "FirstContentLanguage" = 'en' WHERE "Id" = 101;
                INSERT INTO "BookAuthorFollows" ("ProfileId", "AuthorId", "AccountId", "IsOwnerSession") SELECT 202, "Id", 42, FALSE FROM "BookAuthors";
                """);
            await MusicArtistTests.RunAsync(host);
            const string proposals = """
                SELECT string_agg("ProfileId" || '|' || "TitleKey" || '|' || "Language", ',' ORDER BY "ProfileId", "TitleKey", "Language") FROM "BookAuthorProposals"
                """;
            Assert.AreEqual("101|gift|en,101|noah|en,202|noah|de", await host.ScalarAsync(proposals));

            // German as the second language: its titles are proposed too.
            await host.Fixture.RunSqlAsync("""UPDATE "Profiles" SET "SecondContentLanguage" = 'de' WHERE "Id" = 101""");
            await MusicArtistTests.RunAsync(host);
            var proposed = (await ReadAsync<PageResult<NewAudiobookV1>>(host, New)).Items;
            var english = proposed.Single(item => item.Title == "Noah" && item.Language == "en");
            var german = proposed.Single(item => item.Language == "de");

            await RequestAsync(host, english.Id);
            Assert.AreEqual("en", await host.ScalarAsync("SELECT \"ContentLanguage\" FROM \"AcquisitionRequests\""));
            var wantedId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"WantedItems\""))!;
            await using (var sql = new SqlContext(host.Fixture.Database))
            {
                await sql.BeginAsync(SqlAccessMode.ReadOnly);
                Assert.AreEqual("en", (await new LogicContext(sql).ReadWantedTargetAsync(wantedId, default)).RequestedLocales.Single());
            }

            var listed = (await ReadAsync<PageResult<NewAudiobookV1>>(host, New)).Items.ToDictionary(item => item.Id, item => item.IsRequested);
            Assert.AreEqual((true, false), (listed[english.Id], listed[german.Id]));
            // The same book in German is not answered with the English request.
            using var beside = await host.SendAsync(HttpMethod.Post, $"{New}/{german.Id}/request");
            Assert.AreEqual(HttpStatusCode.BadRequest, beside.StatusCode);
            StringAssert.Contains(await beside.Content.ReadAsStringAsync(), "in_use");
        }

        [TestMethod]
        public async Task EachSource_IsReadAlone_WhileTheOtherIsAway()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var dnb = new FakeDnb();
            dnb.Add("Noah", Month(0));
            var apple = new FakeApple { Status = HttpStatusCode.TooManyRequests };
            apple.Add("Splitter", Month(0) + "-01");
            await using var host = await CreateHostAsync(storage.Path, dnb, apple);
            await FollowAsync(host);
            await MusicArtistTests.RunAsync(host);
            const string read = "SELECT (\"ReadAt\" IS NOT NULL)::text || (\"AppleReadAt\" IS NOT NULL)::text || (\"AppleTriedAt\" IS NOT NULL)::text FROM \"BookAuthors\"";
            Assert.AreEqual("truefalsefalse", await host.ScalarAsync(read));
            Assert.AreEqual("Noah", (await ReadAsync<PageResult<NewAudiobookV1>>(host, New)).Items.Single().Title);

            apple.Status = HttpStatusCode.OK;
            dnb.Status = HttpStatusCode.ServiceUnavailable;
            await host.Fixture.RunSqlAsync("UPDATE \"BookAuthors\" SET \"TriedAt\" = now() - interval '2 days'");
            await MusicArtistTests.RunAsync(host);
            Assert.AreEqual("truetruetrue", await host.ScalarAsync(read));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"TriedAt\" < now() - interval '1 day' FROM \"BookAuthors\""));
            Assert.AreEqual("Noah,Splitter", string.Join(",", (await ReadAsync<PageResult<NewAudiobookV1>>(host, New)).Items.Select(item => item.Title).Order()));
        }

        private static async Task<NewAudiobookV1[]> ProposeAsync(Host host)
        {
            await FollowAsync(host);
            await host.Fixture.RunSqlAsync("""UPDATE "BookAuthorFollows" SET "FollowedAt" = now() - interval '60 days'""");
            await MusicArtistTests.RunAsync(host);
            return [.. (await ReadAsync<PageResult<NewAudiobookV1>>(host, New)).Items];
        }

        private static async Task<long> RequestAsync(Host host, long proposalId)
        {
            using var requested = await host.SendAsync(HttpMethod.Post, $"{New}/{proposalId}/request");
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            return (await requested.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        }

        // "yyyy-MM", this month or one ahead.
        private static string Month(int ahead) => DateTime.UtcNow.AddMonths(ahead).ToString("yyyy-MM");

        private static Task<Host> CreateHostAsync(string storage, FakeDnb dnb, FakeApple? apple = null) => LibraryTests.CreateHostAsync(storage, services: services =>
        {
            apple ??= new FakeApple();
            services.AddSingleton(new RequestPace<AppleBooksClient>(TimeSpan.Zero));
            services.AddHttpClient<AppleBooksClient>().ConfigurePrimaryHttpMessageHandler(() => apple);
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
