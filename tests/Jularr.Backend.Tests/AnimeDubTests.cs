using System.Net;
using System.Net.Http.Json;
using System.Text;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Service.System.Media.V1;
using Jularr.Integrations.Logic.MyDubList;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    // MyDubList's German dub list: its two files, the daily load and the mark a title page shows.
    [TestClass]
    public sealed class AnimeDubTests
    {
        private const string List = """{"_license":"CC BY 4.0","language":"German","dubbed":[1,21,30,"x",-4]}""";
        private const string Mapping = "{\"mal_id\":1,\"anilist_id\":1}\n{\"mal_id\":21,\"anilist_id\":21}\n{\"mal_id\":5,\"anilist_id\":5}\n{\"mal_id\":30,\"anilist_id\":31}\n";

        [TestMethod]
        public void Parse_TakesTheAniListEntriesOfDubbedMyAnimeListIds()
        {
            CollectionAssert.AreEqual(new[] { 1, 21, 31 }, MyDubListClient.Parse(Encoding.UTF8.GetBytes(List), Encoding.UTF8.GetBytes(Mapping)).ToArray());
        }

        [TestMethod]
        [DataRow("""{"language":"German"}""", "{\"mal_id\":1,\"anilist_id\":1}")]
        [DataRow("""[1,2]""", "{\"mal_id\":1,\"anilist_id\":1}")]
        [DataRow("""{"dubbed":[1]}""", "{\"mal_id\":2,\"anilist_id\":2}")]
        public void Parse_UnknownFormatOrNoEntry_IsRefused(string list, string mapping)
        {
            Assert.ThrowsExactly<InvalidDataException>(() => MyDubListClient.Parse(Encoding.UTF8.GetBytes(list), Encoding.UTF8.GetBytes(mapping)));
        }

        [TestMethod]
        public async Task Sync_LoadsTheList_KeepsItWhenUnchangedFailedOrOdd_AndTheTitlePageShowsTheDub()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var files = new FakeFiles();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true, services: services => services.AddHttpClient<MyDubListClient>().ConfigurePrimaryHttpMessageHandler(() => files));
            const string Rows = "SELECT string_agg(\"AniListId\"::text, ',' ORDER BY \"AniListId\") FROM \"AnimeGermanDubs\"";

            // Off with the AniList module: nothing is asked.
            await Assert.ThrowsExactlyAsync<System.Security.SecurityException>(() => RunAsync(host));
            Assert.AreEqual(0, files.Requests.Count);
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = TRUE WHERE \"Key\" = 'AniList'");

            // The first load takes the entries and both ETags.
            Assert.IsTrue(await RunAsync(host));
            Assert.AreEqual("1,21,31", await host.ScalarAsync(Rows));
            Assert.AreEqual("\"l1\"|\"m1\"", await host.ScalarAsync("SELECT \"ListETag\" || '|' || \"MappingETag\" FROM \"AnimeDubSources\""));

            // Unchanged, neither file is downloaded again.
            files.Requests.Clear();
            Assert.IsFalse(await RunAsync(host));
            CollectionAssert.AreEqual(new[] { "list:\"l1\"", "mapping:\"m1\"" }, files.Requests);

            // A failed download and a much smaller list leave the loaded rows as they are.
            files.ListETag = "\"l2\"";
            files.Status = HttpStatusCode.InternalServerError;
            await Assert.ThrowsExactlyAsync<ServiceUnavailableException>(() => RunAsync(host));
            (files.Status, files.List) = (HttpStatusCode.OK, """{"dubbed":[1]}""");
            await Assert.ThrowsExactlyAsync<ServiceUnavailableException>(() => RunAsync(host));
            Assert.AreEqual("1,21,31", await host.ScalarAsync(Rows));

            // Only the list changed: the mapping is fetched whole again with it.
            files.List = """{"dubbed":[1,21,5]}""";
            files.Requests.Clear();
            Assert.IsTrue(await RunAsync(host));
            Assert.AreEqual("1,5,21", await host.ScalarAsync(Rows));
            CollectionAssert.AreEqual(new[] { "list:\"l1\"", "mapping:\"m1\"", "mapping:" }, files.Requests);

            // A title with a dubbed AniList entry, a series whose TheTVDB seasons hold one, and one without.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleaseYear") VALUES (10, 2, 1, 'Dubbed', 2020), (11, 2, 1, 'Series', 2021), (12, 2, 1, 'Subbed', 2022);
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (10, 'anilist', '21'), (11, 'tvdb', '950'), (12, 'anilist', '99');
                INSERT INTO "AnimeMappings" ("AniListId", "TvdbId", "SeasonNumber", "AniListEpisode", "FirstEpisode", "LastEpisode") VALUES (98, 950, 1, 1, 1, 12), (5, 950, 2, 1, 1, 12);
                """);
            Assert.IsTrue(await HasDubAsync(host, 10));
            Assert.IsTrue(await HasDubAsync(host, 11));
            Assert.IsFalse(await HasDubAsync(host, 12));
            StringAssert.Contains(await PageAsync(host, "/Details/10"), "German dub");
            Assert.IsFalse((await PageAsync(host, "/Details/12")).Contains("German dub", StringComparison.Ordinal));
        }

        private static async Task<bool> RunAsync(Host host)
        {
            await using var scope = host.Services.CreateAsyncScope();
            return (await scope.ServiceProvider.GetRequiredService<SyncAnimeDubsV1>().ExecuteAsync<UpdateResult>(new MediaMatchParametersV1(), default)).Success;
        }

        private static async Task<bool> HasDubAsync(Host host, long workId)
        {
            using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + workId);
            return (await read.Content.ReadFromJsonAsync<WorkDetailsV1>())!.HasGermanDub;
        }

        private static async Task<string> PageAsync(Host host, string path)
        {
            using var page = await host.SendAsync(HttpMethod.Get, path);
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            return html;
        }

        // Serves the list and the mapping with their ETags, nothing new to a request that names the current one; notes each file and the ETag it named.
        private sealed class FakeFiles : HttpMessageHandler
        {
            public string ListETag { get; set; } = "\"l1\"";
            public string List { get; set; } = AnimeDubTests.List;
            public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
            public List<string> Requests { get; } = [];

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var path = request.RequestUri!.AbsolutePath;
                var isList = path == "/Joelis57/MyDubList/main/dubs/" + MyDubListClient.ListFile;
                Assert.IsTrue(isList || path == "/Joelis57/MyDubList/main/dubs/" + MyDubListClient.MappingFile, path);
                var named = request.Headers.IfNoneMatch.FirstOrDefault()?.ToString();
                Requests.Add((isList ? "list:" : "mapping:") + named);
                var (etag, body) = isList ? (ListETag, List) : ("\"m1\"", Mapping);
                if (Status != HttpStatusCode.OK)
                {
                    return Task.FromResult(new HttpResponseMessage(Status));
                }

                if (named == etag)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
                }

                var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                response.Headers.ETag = System.Net.Http.Headers.EntityTagHeaderValue.Parse(etag);
                return Task.FromResult(response);
            }
        }
    }
}
