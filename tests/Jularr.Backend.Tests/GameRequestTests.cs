using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Request.V1;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    // A game is open for a request while one of its platforms is neither here nor already requested by the person (docs/plans/games.md, trap 8).
    // Game 20 is listed for SNES (701) and Switch (702) and has a SNES file; game 21 lists no platform; film 22 has a file.
    [TestClass]
    public sealed class GameRequestTests
    {
        [TestMethod]
        public async Task OnePlatformHere_TheOtherIsRequested_AndThenNothingIsLeft()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage);

            Assert.IsTrue((await ReadWorkAsync(host, 20)).IsRequestable);
            CollectionAssert.AreEqual(new[] { "SNES:True:False", "Switch:False:False" }, await PlatformsAsync(host));

            var locale = (long)(await host.ScalarAsync("""SELECT "Id"::bigint FROM "UiLocales" WHERE "Locale" = 'de-DE'"""))!;
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/works/20/requests", new CreateRequestDataV1(locale, 702));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());

            Assert.IsFalse((await ReadWorkAsync(host, 20)).IsRequestable);
            CollectionAssert.AreEqual(new[] { "SNES:True:False", "Switch:False:True" }, await PlatformsAsync(host));

            // A request that is over leaves its platform open again.
            await host.Fixture.RunSqlAsync("""UPDATE "AcquisitionRequests" SET "AcquisitionRequestStatusTypeId" = 8""");
            Assert.IsTrue((await ReadWorkAsync(host, 20)).IsRequestable);
        }

        [TestMethod]
        public async Task AllPlatformsHere_IsNotRequestable_UntilAFileIsMissing()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (23, 20, 20);
                INSERT INTO "GameReleases" ("WorkVersionId", "GamePlatformId") VALUES (23, 702);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") SELECT 23, 20, 23, "MediaAssetTypeId" FROM "MediaAssets" WHERE "Id" = 20;
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt")
                SELECT "LibraryRootId", 'quest.nsp', 1, now(), 23, now() FROM "StoredFiles" WHERE "MediaAssetId" = 20;
                """);

            Assert.IsFalse((await ReadWorkAsync(host, 20)).IsRequestable);
            CollectionAssert.AreEqual(new[] { "SNES:True:False", "Switch:True:False" }, await PlatformsAsync(host));

            await host.Fixture.RunSqlAsync("""UPDATE "StoredFiles" SET "MissingSince" = now() WHERE "MediaAssetId" = 23""");
            Assert.IsTrue((await ReadWorkAsync(host, 20)).IsRequestable);
            CollectionAssert.AreEqual(new[] { "SNES:True:False", "Switch:False:False" }, await PlatformsAsync(host));
        }

        [TestMethod]
        public async Task AnotherPersonsRequest_LeavesThePlatformOpen()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage);
            await host.Fixture.RunSqlAsync("""
                BEGIN;
                INSERT INTO "Profiles" ("Id", "OwnerAccountId", "DisplayName", "UiLocaleId") SELECT 900, "OwnerAccountId", 'Other', "UiLocaleId" FROM "Profiles" LIMIT 1;
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") SELECT "OwnerAccountId", 900 FROM "Profiles" WHERE "Id" = 900;
                COMMIT;
                INSERT INTO "AcquisitionRequests" ("WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId", "GamePlatformId")
                SELECT 20, "Id", "OwnerAccountId", "UiLocaleId", 702 FROM "Profiles" WHERE "Id" = 900;
                """);

            Assert.IsTrue((await ReadWorkAsync(host, 20)).IsRequestable);
            CollectionAssert.AreEqual(new[] { "SNES:True:False", "Switch:False:False" }, await PlatformsAsync(host));
        }

        [TestMethod]
        public async Task AGameWithoutListedPlatforms_AndAFilmWithAFile_AreAsBefore()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage);

            Assert.IsTrue((await ReadWorkAsync(host, 21)).IsRequestable);
            Assert.IsFalse((await ReadWorkAsync(host, 22)).IsRequestable);
        }

        private static async Task<Host> CreateAsync(TemporaryDirectory storage)
        {
            var host = await LibraryTests.CreateHostAsync(storage.Path);
            var mount = await LibraryTests.CreateMountAsync(host);
            var games = await LibraryTests.CreateRootAsync(host, mount, "Games", MediaType.Game);
            var movies = await LibraryTests.CreateRootAsync(host, mount, "Movies", MediaType.Movie);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "UiLocales" ("Locale", "Name") VALUES ('de-DE', 'Deutsch') ON CONFLICT ("Locale") DO NOTHING;
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (20, 7, 'Example Quest'), (21, 7, 'Example Unlisted'), (22, 1, 'Example Film');
                INSERT INTO "GamePlatforms" ("Id", "Name") OVERRIDING SYSTEM VALUE VALUES (701, 'SNES'), (702, 'Switch');
                INSERT INTO "WorkPlatforms" ("WorkId", "GamePlatformId") VALUES (20, 701), (20, 702);
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (20, 20), (22, 22);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (20, 20, 20), (22, 22, 22);
                INSERT INTO "GameReleases" ("WorkVersionId", "GamePlatformId") VALUES (20, 701);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (20, 20, 20, {(int)MediaAssetType.Game}), (22, 22, 22, {(int)MediaAssetType.Video});
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt")
                VALUES ({games}, 'quest.sfc', 1, now(), 20, now()), ({movies}, 'film.mkv', 1, now(), 22, now());
                """);
            return host;
        }

        private static async Task<WorkDetailsV1> ReadWorkAsync(Host host, long workId)
        {
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + workId);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<WorkDetailsV1>())!;
        }

        private static async Task<string[]> PlatformsAsync(Host host)
        {
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/works/20/platforms");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            var platforms = (await response.Content.ReadFromJsonAsync<BaseDataList<GamePlatformV1>>())!;
            return [.. platforms.Select(platform => $"{platform.Name}:{platform.IsAvailable}:{platform.IsRequested}")];
        }
    }
}
