using System.Net;
using System.Net.Http.Json;
using System.Text;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Admin.Wanted.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Service.Admin.Wanted.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Data.System.Acquisition.V1;
using Jularr.Backend.Service.System.Acquisition.V1;
using Jularr.Integrations.Logic.Newznab;
using Jularr.Integrations.Logic.Sabnzbd;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    // The audiobook of a book is wished for apart from its e-book (docs/plans/audiobooks.md). Made-up titles.
    [TestClass]
    public sealed class AudiobookWishTests
    {
        private const string Release = "Example Author - Example Book GERMAN ";

        [TestMethod]
        public async Task Request_ForBoth_MakesTwoWishes_AndEachTakesItsOwnKindOfRelease()
        {
            using var storage = new TemporaryDirectory();
            var sources = new FakeSources();
            await using var host = await CreateAsync(storage, sources);

            // One request for both; the same again asks for nothing new, nor does one for a part of it.
            foreach (var kind in new[] { BookWantType.Both, BookWantType.Both, BookWantType.Audiobook })
            {
                using var requested = await host.SendAsync(HttpMethod.Post, "/api/v1/works/10/requests", new CreateRequestDataV1(await ReadLocaleAsync(host), bookWantTypeId: kind));
                Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            }

            Assert.AreEqual("1:2", await host.ScalarAsync("""SELECT (SELECT count(*) FROM "AcquisitionRequests") || ':' || (SELECT count(*) FROM "WantedItems")"""));
            // The ordinary request names no recording: a reading is taken as before and an audio play waits (below).
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(\"AudioEditionFormatId\") FROM \"AcquisitionRequests\""));

            // Manga is wished for as before.
            using var refused = await host.SendAsync(HttpMethod.Post, "/api/v1/works/12/requests", new CreateRequestDataV1(await ReadLocaleAsync(host), bookWantTypeId: BookWantType.Audiobook));
            Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode, await refused.Content.ReadAsStringAsync());

            var audio = await SearchAsync(host, true);
            Assert.AreEqual(ReleaseDecisionType.Eligible, audio[Release + "Unabridged M4B"].ReleaseDecisionTypeId, audio[Release + "Unabridged M4B"].ReasonCode);
            Assert.AreEqual("M4B", audio[Release + "Unabridged M4B"].QualityKey);
            Assert.AreEqual((ReleaseDecisionType.ManualReview, "Abridged"), Decision(audio[Release + "Abridged M4B"]));
            Assert.AreEqual((ReleaseDecisionType.ManualReview, "AudioPlay"), Decision(audio[Release + "Hoerspiel MP3"]));
            Assert.AreEqual((ReleaseDecisionType.Rejected, "EbookNotWanted"), Decision(audio[Release + "EPUB"]));
            CollectionAssert.AreEqual(new[] { "3030" }, sources.Categories.Distinct().ToArray());

            sources.Categories.Clear();
            var ebook = await SearchAsync(host, false);
            Assert.AreEqual(ReleaseDecisionType.Eligible, ebook[Release + "EPUB"].ReleaseDecisionTypeId, ebook[Release + "EPUB"].ReasonCode);
            Assert.AreEqual((ReleaseDecisionType.Rejected, "AudiobookNotWanted"), Decision(ebook[Release + "Unabridged M4B"]));
            Assert.IsFalse(sources.Categories.Any(categories => categories.Contains("3030", StringComparison.Ordinal)));

            await using (var scope = host.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<SearchDueWantedV1>().ExecuteAsync<UpdateResult>(new AcquisitionCycleParametersV1(), default);
            }

            CollectionAssert.AreEquivalent(new[] { "https://indexer.example.test/getnzb/epub", "https://indexer.example.test/getnzb/m4b" }, sources.Grabbed);
        }

        [TestMethod]
        public async Task EachWish_CountsOnlyItsOwnKindOfFile_AndARequestForBothWaitsForBoth()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage, new FakeSources());

            // 10 has only its e-book, 11 only its audiobook; both are wished as both.
            var books = (long)(await host.ScalarAsync("""SELECT min("Id")::bigint FROM "LibraryRoots" """))!;
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WantedItems" ("Id", "WorkId", "IsAudiobook") VALUES (810, 10, FALSE), (910, 10, TRUE), (811, 11, FALSE), (911, 11, TRUE);
                INSERT INTO "WorkEditions" ("Id", "WorkId", "LanguageCode", "EditionFormatId") VALUES (1, 10, 'de', 2), (2, 11, 'de', 3);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 10, 1), (2, 11, 2);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (1, 10, 1, 3), (2, 11, 2, 2);
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "ReleaseLanguages")
                VALUES ({books}, 'first.epub', 1, now(), 1, now(), ARRAY['de']::varchar[]), ({books}, 'second.m4b', 1, now(), 2, now(), ARRAY['de']::varchar[]);
                INSERT INTO "AcquisitionRequests" ("Id", "WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId", "AcquisitionRequestStatusTypeId", "DecidedByAccountId", "DecidedAt", "IsAudiobookWanted")
                VALUES (700, 10, 202, 42, {await ReadLocaleAsync(host)}, 2, 41, now(), TRUE);
                INSERT INTO "RequestTargets" ("AcquisitionRequestId", "WantedItemId") VALUES (700, 810), (700, 910);
                """);

            await UseAsync(host, async ctx => { await ctx.RefreshWantedStatesAsync(default); await ctx.CompleteRequestsAsync(new WantedItemParameters(810), default); });

            Assert.AreEqual("810:t,811:f,910:f,911:t",
                await host.ScalarAsync("""SELECT string_agg("WantedItemId" || ':' || left("HasMedia"::text, 1), ',' ORDER BY "WantedItemId") FROM "WantedItemStates" """));
            Assert.AreEqual("810:de:t,811:de:f,910:de:f,911:de:t",
                await host.ScalarAsync("""SELECT string_agg("WantedItemId" || ':' || "Language" || ':' || left("IsCovered"::text, 1), ',' ORDER BY "WantedItemId") FROM "WantedBookLanguages" """));
            Assert.AreEqual("10:2,11:2", await host.ScalarAsync("""SELECT string_agg("Id" || ':' || "WorkListStatusId", ',' ORDER BY "Id") FROM "WorkListEntries" WHERE "Id" IN (10, 11)"""));
            Assert.AreEqual((short)2, await host.ScalarAsync("""SELECT "AcquisitionRequestStatusTypeId" FROM "AcquisitionRequests" """));

            // A paused wish of the other kind asks for nothing.
            await host.Fixture.RunSqlAsync("""UPDATE "WantedItems" SET "IsPaused" = TRUE WHERE "Id" = 910""");
            Assert.AreEqual("10:1", await host.ScalarAsync("""SELECT string_agg("Id" || ':' || "WorkListStatusId", ',') FROM "WorkListEntries" WHERE "Id" = 10"""));
        }

        [TestMethod]
        public async Task Feed_AsksForAudiobooks_OnlyWhileOneIsWishedFor()
        {
            using var storage = new TemporaryDirectory();
            var sources = new FakeSources();
            await using var host = await CreateAsync(storage, sources);
            await host.Fixture.RunSqlAsync("""INSERT INTO "WantedItems" ("Id", "WorkId", "IsAudiobook", "IsPaused") VALUES (810, 10, FALSE, FALSE), (910, 10, TRUE, TRUE)""");

            foreach (var expected in new[] { false, true })
            {
                sources.Categories.Clear();
                await using (var scope = host.Services.CreateAsyncScope())
                {
                    await scope.ServiceProvider.GetRequiredService<SyncFeedsV1>().ExecuteAsync<UpdateResult>(new AcquisitionCycleParametersV1(), default);
                }

                Assert.IsTrue(sources.Categories.Count > 0);
                Assert.AreEqual(expected, sources.Categories.Any(categories => categories.Contains("3030", StringComparison.Ordinal)), string.Join(" ", sources.Categories));
                await host.Fixture.RunSqlAsync("""UPDATE "WantedItems" SET "IsPaused" = FALSE; DELETE FROM "FeedReleases" """);
            }
        }

        [TestMethod]
        public void Language_GermanAudiobookWords_SayGerman_UnlessALanguageIsNamed()
        {
            // The title is known in both languages, so it says nothing by itself.
            var search = new BookSearch(false, new Dictionary<string, QualitySize>(), true) { WantsAudiobook = true, LanguageTitles = [("de", "Example Book"), ("en", "Example Book")] };
            string Languages(string mark) => string.Join(',', BookReleaseJudge.Judge(["Example Book"], "Example Author",
                new ReleaseOffer("Example Author - Example Book " + mark, 1, "Indexer", 10, mark, new Uri("https://indexer.example.test/" + Uri.EscapeDataString(mark)), null, 1, null, []) { IsAudiobook = true },
                null, search).Languages);

            foreach (var mark in new[] { "Hörbuch", "Hoerbuch MP3", "Ungekürzt M4B", "gekuerzt MP3", "Lesung", "gelesen von Example Reader", "Hörspiel" })
            {
                Assert.AreEqual("DE", Languages(mark), mark);
            }

            Assert.AreEqual("", Languages("M4B"));
            Assert.AreEqual("EN", Languages("ENGLISH Ungekuerzt M4B"));
        }

        [TestMethod]
        public async Task Monitoring_ABook_CanBeItsAudiobook_AMangaCannot()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage, new FakeSources());

            using var book = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/10/monitoring?bookWantTypeId=2");
            Assert.AreEqual(HttpStatusCode.OK, book.StatusCode, await book.Content.ReadAsStringAsync());
            using var manga = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/12/monitoring?bookWantTypeId=2");
            Assert.AreEqual(HttpStatusCode.BadRequest, manga.StatusCode, await manga.Content.ReadAsStringAsync());

            Assert.AreEqual("10:t:f", await host.ScalarAsync("""SELECT string_agg("WorkId" || ':' || left("IsAudiobook"::text, 1) || ':' || left("IsPaused"::text, 1), ',') FROM "WantedItems" """));
        }

        [TestMethod]
        public void Feed_AnAudiobookEntry_MeetsOnlyAudiobookWishes()
        {
            FeedTargetData Target(long id, bool isAudiobook) => new(id, MediaType.Book, "Example Book", [], [], "Example Author", isAudiobook);
            IReadOnlyList<FeedTargetData> targets = [Target(1, false), Target(2, true)];
            long[] Ids(string title, int category) => [.. FeedMatcher.Match(new FeedEntry(title, category, null, null, null), targets).Select(match => match.Target.WantedItemId)];

            CollectionAssert.AreEqual(new long[] { 2 }, Ids(Release + "Unabridged M4B", 3030));
            CollectionAssert.AreEqual(new long[] { 1 }, Ids(Release + "EPUB", 7020));
        }

        private static (ReleaseDecisionType, string?) Decision(WantedReleaseCandidateV1 candidate) => (candidate.ReleaseDecisionTypeId, candidate.ReasonCode);

        private static async Task<Dictionary<string, WantedReleaseCandidateV1>> SearchAsync(Host host, bool isAudiobook)
        {
            var id = (long)(await host.ScalarAsync($"""SELECT "Id"::bigint FROM "WantedItems" WHERE "IsAudiobook" = {isAudiobook}"""))!;
            using var searched = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/wanted/{id}/search", new SearchWantedDataV1());
            Assert.AreEqual(HttpStatusCode.OK, searched.StatusCode, await searched.Content.ReadAsStringAsync());
            return (await searched.Content.ReadFromJsonAsync<BaseDataList<WantedReleaseCandidateV1>>())!.ToDictionary(candidate => candidate.Title);
        }

        private static async Task<long> ReadLocaleAsync(Host host) => (long)(await host.ScalarAsync("""SELECT "Id"::bigint FROM "UiLocales" WHERE "Locale" = 'de-DE'"""))!;

        // Three books without files (12 is a manga), one indexer and one client.
        internal static async Task<Host> CreateAsync(TemporaryDirectory storage, FakeSources sources, string? downloads = null)
        {
            var host = await LibraryTests.CreateHostAsync(storage.Path, services: services =>
            {
                services.AddHttpClient<NewznabClient>().ConfigurePrimaryHttpMessageHandler(() => sources);
                services.AddHttpClient<SabnzbdClient>().ConfigurePrimaryHttpMessageHandler(() => sources);
            });
            var mount = await LibraryTests.CreateMountAsync(host);
            await LibraryTests.CreateRootAsync(host, mount, "Books", MediaType.Book);
            await LibraryTests.CreateRootAsync(host, mount, "Manga", MediaType.Book, MediaSubtype.Manga);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "UiLocales" ("Locale", "Name") VALUES ('de-DE', 'Deutsch') ON CONFLICT ("Locale") DO NOTHING;
                UPDATE "Profiles" SET "UiLocaleId" = (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'de-DE');
                UPDATE "StorageMounts" SET "IsReadOnly" = FALSE;
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle") VALUES
                    (10, {(int)MediaType.Book}, NULL, 'Example Book'), (11, {(int)MediaType.Book}, NULL, 'Example Other'), (12, {(int)MediaType.Book}, {(int)MediaSubtype.Manga}, 'Example Manga');
                INSERT INTO "People" ("Id", "Name") VALUES (900, 'Example Author');
                INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (10, 900, {(int)PersonRole.Author}, 1);
                """);
            foreach (var data in new[]
            {
                new SaveAcquisitionConnectionDataV1("Indexer", AcquisitionConnectionType.Newznab, "https://indexer.example.test/", "indexer-key", true, 10, [], null, null, null),
                new SaveAcquisitionConnectionDataV1("SAB", AcquisitionConnectionType.Sabnzbd, "https://sab.example.test", "client-key", true, 10, [], "books", "/downloads", downloads ?? storage.Path)
            })
            {
                using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections", data);
                Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            }

            return host;
        }

        private static async Task UseAsync(Host host, Func<LogicContext, Task> use)
        {
            await using var sql = new SqlContext(host.Services.GetRequiredService<SqlDatabase>().DataSource);
            await sql.BeginAsync(SqlAccessMode.ReadWrite);
            await use(new LogicContext(sql));
            await sql.CommitAsync();
        }

        internal sealed class FakeSources : HttpMessageHandler
        {
            public List<string> Grabbed { get; } = [];
            public List<string> Categories { get; } = [];
            public string History { get; set; } = """{"history":{"slots":[]}}""";

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var uri = request.RequestUri!;
                if (uri.Host == "indexer.example.test")
                {
                    var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                    if (query["t"] == "caps")
                    {
                        return Xml("""
                            <caps><limits max="100" default="100" /><searching><search available="yes" supportedParams="q" /></searching>
                              <categories><category id="3000" name="Audio"><subcat id="3030" name="Audiobook" /></category><category id="7000" name="Books"><subcat id="7020" name="EBook" /></category></categories></caps>
                            """);
                    }

                    Categories.Add(query["cat"] ?? "");
                    return Xml("<rss xmlns:newznab=\"http://www.newznab.com/DTD/2010/feeds/attributes/\"><channel>"
                        + Item("Unabridged M4B", "m4b", 3030, 300000000) + Item("Abridged M4B", "abridged", 3030, 200000000) + Item("Hoerspiel MP3", "play", 3030, 150000000)
                        + Item("EPUB", "epub", 7020, 2000000) + "</channel></rss>");
                }

                var form = System.Web.HttpUtility.ParseQueryString(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
                switch (form["mode"])
                {
                    case "addurl":
                        Grabbed.Add(form["name"]!);
                        return Json($$"""{"status":true,"nzo_ids":["SABnzbd_nzo_{{Grabbed.Count}}"]}""");
                    case "queue":
                        return Json("""{"queue":{"paused":false,"slots":[]}}""");
                    case "history":
                        return Json(History);
                    default:
                        return Json("""{"version":"4.5.0"}""");
                }
            }

            private static string Item(string mark, string guid, int category, long size) =>
                $"<item><title>{Release}{mark}</title><guid>{guid}</guid><link>https://indexer.example.test/getnzb/{guid}</link><size>{size}</size><newznab:attr name=\"category\" value=\"{category}\" /></item>";

            private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

            private static HttpResponseMessage Xml(string xml) => new(HttpStatusCode.OK) { Content = new StringContent(xml, Encoding.UTF8, "application/rss+xml") };
        }
    }
}
