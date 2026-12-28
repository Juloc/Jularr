using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Wanted.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;
using AdminRequest = Jularr.Backend.Data.Admin.Request.V1.RequestDetailsV1;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    // Asking for single seasons and episodes of a series (#1205).
    [TestClass]
    public sealed class RequestUnitTests
    {
        private const string Looked = """
            SELECT coalesce(string_agg(season."Number"::integer || 'x' || unit."Number"::integer, ' ' ORDER BY season."Number", unit."Number"), '')
            FROM "WorkUnits" AS unit JOIN "WorkUnits" AS season ON season."Id" = unit."ParentWorkUnitId" WHERE unit."WorkId" = 50 AND unit."IsMonitored"
            """;

        [TestMethod]
        public async Task PartsOfASeries_AreLookedForAlone_AndTheRestComesAndGoesWithItsRequest()
        {
            await using var host = await CreateHostAsync();

            // Season 1 of a series nobody looks for: only that. Asked again, it is the same request.
            var first = await AskAsync(host, 501);
            Assert.AreEqual("1x1 1x2", await LookedAsync(host));
            Assert.AreEqual(false, await host.ScalarAsync("SELECT \"MonitorsNewUnits\" FROM \"WantedItems\""));
            Assert.AreEqual(first, await AskAsync(host, 501));
            Assert.AreEqual(first, await AskAsync(host, 512), "An episode of an asked season is asked for already.");

            // One more episode comes on top as a request of its own and goes with it.
            var episode = await AskAsync(host, 501, 522);
            Assert.AreNotEqual(first, episode);
            Assert.AreEqual("1x1 1x2 2x2", await LookedAsync(host));
            using (var list = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/requests"))
            {
                var keys = (await list.Content.ReadFromJsonAsync<PageResult<AdminRequest>>())!.Items.ToDictionary(item => item.Id, item => string.Join(' ', item.UnitKeys));
                Assert.AreEqual("1", keys[first]);
                Assert.AreEqual("2x2", keys[episode]);
            }

            await WithdrawAsync(host, episode);
            Assert.AreEqual("1x1 1x2", await LookedAsync(host));

            // The whole series beside it, taken back again: season 1 is left. Specials are looked for only where someone asks for them.
            var whole = await AskAsync(host);
            Assert.AreEqual("1x1 1x2 2x1 2x2", await LookedAsync(host));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"MonitorsNewUnits\" FROM \"WantedItems\""));
            await WithdrawAsync(host, whole);
            Assert.AreEqual("1x1 1x2", await LookedAsync(host));
            Assert.AreEqual(false, await host.ScalarAsync("SELECT \"MonitorsNewUnits\" FROM \"WantedItems\""));

            // The last one taken back: nothing is looked for. Asked again, it goes on.
            await WithdrawAsync(host, first);
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"IsPaused\" FROM \"WantedItems\""));
            await AskAsync(host, 502);
            Assert.AreEqual(false, await host.ScalarAsync("SELECT \"IsPaused\" FROM \"WantedItems\""));
            Assert.AreEqual("2x1 2x2", await LookedAsync(host));

            // A unit of another title, or none at all, is refused.
            using var foreign = await host.SendAsync(HttpMethod.Post, "/api/v1/works/50/requests", new CreateRequestDataV1(1, workUnitIds: [601]));
            Assert.AreEqual(HttpStatusCode.BadRequest, foreign.StatusCode);
        }

        [TestMethod]
        public async Task PartsOfATitleAnAdministratorLooksFor_OnlyComeOnTop_AndAPauseStays()
        {
            await using var host = await CreateHostAsync();
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "WantedItems" ("Id", "WorkId", "IsPaused") VALUES (900, 50, TRUE);
                UPDATE "WorkUnits" SET "IsMonitored" = FALSE WHERE "Id" = 511;
                """);
            var request = await AskAsync(host, 501);
            Assert.AreEqual("1x1 1x2 2x1 2x2", await LookedAsync(host));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"IsPaused\" FROM \"WantedItems\""), "Only an administrator ends a pause of theirs.");
            await WithdrawAsync(host, request);
            Assert.AreEqual("1x2 2x1 2x2", await LookedAsync(host), "Only what the request had switched on goes with it.");
        }

        [TestMethod]
        public async Task ASeasonThatIsHere_EndsItsRequest_AndLaterEpisodesOfItStillCome()
        {
            await using var host = await CreateHostAsync();
            var first = await AskAsync(host, 501);
            var other = await AskAsync(host, 521);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (900, 'Shows', 3, '/shows', FALSE);
                INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES (900, 'Shows', 2, 900, 'shows');
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (900, 50);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (900, 50, 900);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (911, 50, 900, 511, 1), (912, 50, 900, 512, 1);
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt")
                SELECT 900, 'Show/' || asset."Id" || '.mkv', 10, now(), asset."Id", now() FROM "MediaAssets" AS asset;
                """);

            // Any change of what is looked for checks what is complete: season 1 is here, the episode of season 2 is not.
            var wanted = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"WantedItems\""))!;
            using var changed = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/wanted/" + wanted + "/units/522", new UpdateWantedUnitDataV1(false));
            Assert.AreEqual(HttpStatusCode.OK, changed.StatusCode, await changed.Content.ReadAsStringAsync());
            Assert.AreEqual((short)6, await host.ScalarAsync("SELECT \"AcquisitionRequestStatusTypeId\" FROM \"AcquisitionRequests\" WHERE \"Id\" = " + first));
            Assert.AreEqual((short)2, await host.ScalarAsync("SELECT \"AcquisitionRequestStatusTypeId\" FROM \"AcquisitionRequests\" WHERE \"Id\" = " + other));
            using (var seasons = await host.SendAsync(HttpMethod.Get, "/api/v1/works/50/seasons"))
            {
                var open = (await seasons.Content.ReadFromJsonAsync<BaseDataList<WorkSeasonV1>>())!.ToDictionary(season => season.SeasonNumber, season => season.OpenCount);
                Assert.AreEqual((0, 1, 1), (open[1], open[2], open[0]));
            }

            // The catalog names a third episode of season 1, one of season 2 and a season 3.
            await using var sql = new SqlContext(host.Fixture.Database);
            var context = new LogicContext(sql);
            context.SetTransactionalAccessCheck((_, _, _) => Task.CompletedTask);
            await context.ExecuteBatchAsync((ctx, ct) => ctx.SaveWorkMetadataAsync(new WorkMetadataData(MediaType.Series, null, "tvdb", "5050", "Series", null, 2020, "[]",
                """
                [{"Season":1},{"Season":1,"Episode":3},{"Season":2},{"Season":2,"Episode":3},{"Season":3},{"Season":3,"Episode":1}]
                """, "[]", "tvdb", null), ct));
            Assert.AreEqual("1x1 1x2 1x3 2x1", await LookedAsync(host));
        }

        private static async Task<string> LookedAsync(Host host) => (string)(await host.ScalarAsync(Looked))!;

        private static async Task<long> AskAsync(Host host, params long[] units)
        {
            using var response = await host.SendAsync(HttpMethod.Post, "/api/v1/works/50/requests", new CreateRequestDataV1(1, workUnitIds: units));
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<CreateRequestResultV1>())!.Id;
        }

        private static async Task WithdrawAsync(Host host, long request)
        {
            using var response = await host.SendAsync(HttpMethod.Put, "/api/v1/requests/" + request + "/withdraw");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        private static async Task<Host> CreateHostAsync()
        {
            var host = await Host.CreateAsync(media: true);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "DetailedAt") VALUES (50, 2, 'Series', now()), (60, 2, 'Other', now());
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (50, 'tvdb', '5050');
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") VALUES (500, 50, 1, 0), (501, 50, 1, 1), (502, 50, 1, 2), (601, 60, 1, 1);
                INSERT INTO "WorkUnits" ("Id", "WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "ReleasedOn", "IsMonitored") VALUES
                    (510, 50, 500, 2, 1, '2020-01-01', FALSE), (511, 50, 501, 2, 1, '2020-01-01', TRUE), (512, 50, 501, 2, 2, '2020-01-08', TRUE),
                    (521, 50, 502, 2, 1, '2021-01-01', TRUE), (522, 50, 502, 2, 2, '2021-01-08', TRUE);
                """);
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode, await login.Content.ReadAsStringAsync());
            return host;
        }
    }
}
