using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using AdminMedia = Jularr.Backend.Data.Admin.Media.V1;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    // A match by hand reads the new entry first and changes everything at once: what goes wrong leaves the title as it was, and only what the new entry lacks and
    // holds no file goes.
    public sealed partial class DiscoverTests
    {
        private static async Task<AdminMedia.WorkDetailsV1> ImportWorkAsync(Host host, MediaType type, string id, string? catalog = null)
        {
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new AdminMedia.ImportMetadataWorkDataV1(type, id, null, catalog, monitor: true));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            return (await imported.Content.ReadFromJsonAsync<AdminMedia.WorkDetailsV1>())!;
        }

        // Everything a match could touch of a title, as one text.
        private static async Task<string> StateOfAsync(Host host, long workId) => (string)(await host.ScalarAsync($"""
            SELECT concat_ws('|',
                (SELECT "Version" || ' ' || "CanonicalTitle" FROM "Works" WHERE "Id" = {workId}),
                (SELECT string_agg("Namespace" || ':' || "Value", ',' ORDER BY "Namespace") FROM "WorkExternalIdentities" WHERE "WorkId" = {workId}),
                (SELECT string_agg("FactKey" || ':' || "Value", ',' ORDER BY "FactKey", "Value") FROM "WorkMetadataFacts" WHERE "WorkId" = {workId}),
                (SELECT string_agg("Title", ',' ORDER BY "Title") FROM "WorkTitles" WHERE "WorkId" = {workId}),
                (SELECT string_agg("Id" || ' ' || coalesce("Title", '') || ' ' || "IsMonitored"::text, ',' ORDER BY "Id") FROM "WorkUnits" WHERE "WorkId" = {workId}))
            """))!;

        private static Task<HttpResponseMessage> RematchAsync(Host host, AdminMedia.WorkDetailsV1 work, string catalog, string id, string route = "/match") =>
            host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/" + work.Id + route, new AdminMedia.RematchWorkDataV1(catalog, id, "Another Title", 2003, work.Version));

        [TestMethod]
        public async Task Rematch_ACatalogThatIsSilentOrDoesNotKnowTheEntry_ChangesNothing()
        {
            var tmdb = new FakeTmdb();
            await using var host = await CreateHostAsync(fake: tmdb);
            var work = await ImportWorkAsync(host, MediaType.Movie, "603");
            var before = await StateOfAsync(host, work.Id);

            using var unknown = await RematchAsync(host, work, "tmdb_movie", "999999");
            Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);
            Assert.AreEqual(before, await StateOfAsync(host, work.Id));

            tmdb.IsUnavailable = true;
            foreach (var route in new[] { "/match", "/match/plan" })
            {
                using var silent = await RematchAsync(host, work, "tmdb_movie", "604", route);
                Assert.AreEqual(HttpStatusCode.ServiceUnavailable, silent.StatusCode, route);
                Assert.AreEqual(before, await StateOfAsync(host, work.Id));
            }
        }

        [TestMethod]
        public async Task Rematch_AnImportThatFailsHalfWay_LeavesTheOldState()
        {
            await using var host = await CreateHostAsync();
            var work = await ImportWorkAsync(host, MediaType.Movie, "603");
            var before = await StateOfAsync(host, work.Id);
            // the store fails after the old match was taken away and the title written
            await host.Fixture.RunSqlAsync("""
                CREATE FUNCTION fail_facts() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RAISE EXCEPTION ''made up''; END';
                CREATE TRIGGER fail_facts BEFORE INSERT ON "WorkMetadataFacts" FOR EACH ROW EXECUTE FUNCTION fail_facts();
                """);

            using var failed = await RematchAsync(host, work, "tmdb_movie", "604");

            Assert.IsFalse(failed.IsSuccessStatusCode);
            Assert.AreEqual(before, await StateOfAsync(host, work.Id));
        }

        [TestMethod]
        public async Task Rematch_ASeries_KeepsTheEpisodesTheNewEntryHasAndThoseWithAFile()
        {
            var tvdb = new FakeTvdb();
            await using var host = await CreateHostAsync(tvdb: tvdb);
            var work = await ImportWorkAsync(host, MediaType.Series, "81189", "tvdb");
            string Unit(int season, int episode) => $"""(SELECT episode."Id" FROM "WorkUnits" AS episode JOIN "WorkUnits" AS season ON season."Id" = episode."ParentWorkUnitId" WHERE episode."WorkId" = {work.Id} AND season."Number" = {season} AND episode."Number" = {episode})""";
            // the title stands on a wrong entry that has an episode 13 and a third season the right one lacks; one of those holds a file
            await host.Fixture.RunSqlAsync($"""
                UPDATE "WorkExternalIdentities" SET "Value" = '1' WHERE "WorkId" = {work.Id} AND "Namespace" = 'tvdb';
                INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number") VALUES ({work.Id}, 1, 3);
                INSERT INTO "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "Title")
                    SELECT {work.Id}, "Id", 2, 13, 'Old thirteen' FROM "WorkUnits" WHERE "WorkId" = {work.Id} AND "WorkUnitTypeId" = 1 AND "Number" = 1;
                INSERT INTO "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number")
                    SELECT {work.Id}, "Id", 2, number FROM "WorkUnits" CROSS JOIN (VALUES (1), (2)) AS made (number) WHERE "WorkId" = {work.Id} AND "WorkUnitTypeId" = 1 AND "Number" = 3;
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (900, {work.Id});
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (900, {work.Id}, 900);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId", "WorkUnitId") VALUES (900, {work.Id}, 900, 1, {Unit(3, 2)});
                UPDATE "WorkUnits" SET "IsMonitored" = FALSE WHERE "Id" = {Unit(1, 1)};
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "IsCompleted")
                    SELECT "Id", {work.Id}, {Unit(2, 5)}, 1, 1234, FALSE FROM "Profiles" LIMIT 1;
                """);
            var kept = (string)(await host.ScalarAsync($"SELECT concat({Unit(1, 1)}, ' ', {Unit(2, 5)}, ' ', {Unit(3, 2)})"))!;
            var version = (long)(await host.ScalarAsync($"SELECT \"Version\" FROM \"Works\" WHERE \"Id\" = {work.Id}"))!;

            using var asked = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/" + work.Id + "/match/plan", new AdminMedia.RematchWorkDataV1("tvdb", "81189", "The Matrix Show", 2020, version));
            var loss = (await asked.Content.ReadFromJsonAsync<BaseDataList<AdminMedia.RematchLossV1>>())!;
            // 26 units of the entry and four more: episode 13 of the first season and the empty episode of the third
            Assert.AreEqual((1, WorkUnitType.Episode, 2), (loss.Count, loss[0].WorkUnitTypeId, loss[0].Count));
            Assert.AreEqual(30L, await host.ScalarAsync($"SELECT count(*) FROM \"WorkUnits\" WHERE \"WorkId\" = {work.Id}"), "asking changes nothing");

            using var matched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/" + work.Id + "/match", new AdminMedia.RematchWorkDataV1("tvdb", "81189", "The Matrix Show", 2020, version));
            Assert.AreEqual(HttpStatusCode.OK, matched.StatusCode, await matched.Content.ReadAsStringAsync());

            Assert.AreEqual(kept, await host.ScalarAsync($"SELECT concat({Unit(1, 1)}, ' ', {Unit(2, 5)}, ' ', {Unit(3, 2)})"), "the same season and number stay the same unit, as does one with a file");
            Assert.AreEqual(false, await host.ScalarAsync($"SELECT \"IsMonitored\" FROM \"WorkUnits\" WHERE \"Id\" = {Unit(1, 1)}"));
            Assert.AreEqual(1234L, await host.ScalarAsync($"SELECT \"PositionMs\" FROM \"MediaProgress\" WHERE \"WorkUnitId\" = {Unit(2, 5)}"));
            Assert.AreEqual(0L, await host.ScalarAsync($"SELECT count(*) FROM \"WorkUnits\" WHERE \"WorkId\" = {work.Id} AND \"Title\" = 'Old thirteen'"));
            // 24 episodes and 2 seasons of the entry, and the third season with its one episode that holds a file
            Assert.AreEqual(28L, await host.ScalarAsync($"SELECT count(*) FROM \"WorkUnits\" WHERE \"WorkId\" = {work.Id}"));
        }
    }
}
