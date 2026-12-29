using Jularr.Backend.Data.Admin.Activity.V1;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Admin.Request.V1;
using Jularr.Backend.Data.Admin.Provider.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.System.Acquisition.V1;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Service.System.Acquisition.V1;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Logic.Media;
using Jularr.Integrations.Logic.Igdb;
using Jularr.Integrations.Logic.Libretro;
using Jularr.Integrations.Logic.Newznab;
using Jularr.Integrations.Logic.Sabnzbd;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed partial class GameTests
    {
        private const string ClientId = "twitch-client-id";
        private const string ClientSecret = "twitch-client-secret";

        [TestMethod]
        public async Task Game_DiscoverFilter_AsksIgdbForTheGenresPlatformsAndYears()
        {
            const string discoverClient = "twitch-discover-client";
            const string discoverSecret = "twitch-discover-secret";
            var igdb = new FakeIgdb(discoverClient, discoverSecret);
            await using var host = await Host.CreateAsync(razor: true, library: true, services: services => services.AddHttpClient<IgdbClient>().ConfigurePrimaryHttpMessageHandler(() => igdb));
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            var provider = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = 'igdb'"))!;
            using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/providers/" + provider + "/secret", new SaveProviderSecretDataV1(discoverSecret, discoverClient));
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());

            // Games offer genres, years and IGDB's platforms; the platforms need no extra call.
            using var options = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/filter-options", new ReadDiscoverFilterOptionsDataV1("games", false));
            Assert.AreEqual(HttpStatusCode.OK, options.StatusCode, await options.Content.ReadAsStringAsync());
            var offered = (await options.Content.ReadFromJsonAsync<DiscoverFilterOptionsV1>())!;
            CollectionAssert.AreEquivalent(new[] { DiscoverFilter.Genre, DiscoverFilter.Year, DiscoverFilter.Site }, offered.Filters);
            CollectionAssert.Contains(offered.GenreIds, Genre.RolePlaying);
            Assert.AreEqual("PC", offered.Sites.Single(site => site.Id == 6).Name);

            // A role-playing game for PC from 2017, by rating: each genre is one condition, a genre of several IGDB genres any of them.
            using var found = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/filtered", new ReadDiscoverFilteredDataV1("games", 2, DiscoverSort.Score,
                genreIds: [Genre.RolePlaying, Genre.Strategy], siteIds: [6, 999], yearFrom: 2017, yearTo: 2017));
            Assert.AreEqual(HttpStatusCode.OK, found.StatusCode, await found.Content.ReadAsStringAsync());
            Assert.AreEqual("1022", (await found.Content.ReadFromJsonAsync<DiscoverFilteredV1>())!.CatalogItems.Single().ExternalId);
            var body = igdb.Bodies.Last();
            StringAssert.Contains(body, "genres = (12) & genres = (15,11,16,24)");
            StringAssert.Contains(body, "platforms = (6)");
            StringAssert.Contains(body, "first_release_date >= 1483228800 & first_release_date < 1514764800");
            StringAssert.Contains(body, "sort total_rating desc; limit 20; offset 20;");

            // Games' own lists: the soonest awaited first, and the retro games from before 2000 by popularity.
            using var upcoming = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Game, DiscoverFeedType.Upcoming));
            Assert.AreEqual(HttpStatusCode.OK, upcoming.StatusCode, await upcoming.Content.ReadAsStringAsync());
            Assert.AreEqual("1022", (await upcoming.Content.ReadFromJsonAsync<BaseDataList<DiscoverCatalogItemV1>>())!.Single().ExternalId);
            StringAssert.Contains(igdb.Bodies.Last(), "hypes > 0");
            StringAssert.Contains(igdb.Bodies.Last(), "sort first_release_date asc;");
            using var retro = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Game, DiscoverFeedType.Retro));
            Assert.AreEqual(HttpStatusCode.OK, retro.StatusCode, await retro.Content.ReadAsStringAsync());
            StringAssert.Contains(igdb.Bodies.Last(), "first_release_date < 946684800");
            StringAssert.Contains(igdb.Bodies.Last(), "sort total_rating_count desc;");
        }

        [TestMethod]
        public async Task Game_IgdbApplicationSearchAndImport_KeepsPlatformsAsIdentities()
        {
            var igdb = new FakeIgdb();
            await using var host = await Host.CreateAsync(razor: true, library: true, services: services => services.AddHttpClient<IgdbClient>().ConfigurePrimaryHttpMessageHandler(() => igdb));
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            var search = new SearchMetadataDataV1(MediaType.Game, "Example Quest");

            // Without the Twitch application there is no games provider.
            using var unavailable = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/metadata/search", search);
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            var provider = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = 'igdb'"))!;
            using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/providers/" + provider + "/secret", new SaveProviderSecretDataV1(ClientSecret, ClientId));
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            using var providers = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/providers");
            Assert.IsFalse((await providers.Content.ReadAsStringAsync()).Contains(ClientSecret, StringComparison.Ordinal));

            // IGDB names the game, its developer and platforms.
            using var found = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/metadata/search", search);
            Assert.AreEqual(HttpStatusCode.OK, found.StatusCode, await found.Content.ReadAsStringAsync());
            var result = (await found.Content.ReadFromJsonAsync<BaseDataList<MetadataSearchResultV1>>())!.Single();
            Assert.AreEqual("1022", result.ExternalId);
            Assert.AreEqual("Example Studio", result.Author);
            Assert.AreEqual(2017, result.ReleaseYear);

            // A hit shows its cover in the list, before anybody opens it: Discover's search keeps IGDB's address as the title's image.
            Assert.AreEqual("https://images.igdb.com/igdb/image/upload/t_cover_big/co1abc.jpg", result.PosterUrl);
            using var catalog = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/search", new SearchDiscoverCatalogDataV1(MediaType.Game, "Example Quest"));
            Assert.AreEqual(HttpStatusCode.OK, catalog.StatusCode, await catalog.Content.ReadAsStringAsync());
            Assert.AreEqual("https://images.igdb.com/igdb/image/upload/t_cover_big/co1abc.jpg",
                (await catalog.Content.ReadFromJsonAsync<BaseDataList<DiscoverCatalogItemV1>>())!.Single().PosterUrl);

            // Import keeps the platforms as shared identities; a repeat changes nothing.
            for (var attempt = 0; attempt < 2; attempt++)
            {
                using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Game, "1022"));
                Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            }

            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Works\" WHERE \"MediaTypeId\" = 7"));
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"GamePlatforms\""));
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"WorkPlatforms\""));
            Assert.AreEqual("Switch", await host.ScalarAsync("SELECT \"Abbreviation\" FROM \"GamePlatforms\" WHERE \"IgdbId\" = 130"));
            Assert.AreEqual("Example Studio", await host.ScalarAsync("SELECT person.\"Name\" FROM \"WorkPeople\" AS credit JOIN \"People\" AS person ON person.\"Id\" = credit.\"PersonId\" WHERE credit.\"PersonRoleId\" = 10"));
            Assert.AreEqual("https://images.igdb.com/igdb/image/upload/t_cover_big/co1abc.jpg", await host.ScalarAsync("SELECT \"Value\" FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Poster'"));

            // One Twitch token serves every request; IGDB only sees the application id.
            Assert.AreEqual(1, igdb.TokenRequests);
            Assert.IsTrue(igdb.ApiClientIds.All(id => id == ClientId));
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Providers");
            StringAssert.Contains(await page.Content.ReadAsStringAsync(), "ClientId");
        }

        [TestMethod]
        public async Task Game_RequestedPlatform_IsSearchedGrabbedAndImportedForThatPlatform()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            using var downloads = new LibraryTests.TemporaryDirectory();
            var igdb = new FakeIgdb();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, services: services =>
            {
                services.AddHttpClient<IgdbClient>().ConfigurePrimaryHttpMessageHandler(() => igdb);
                services.AddHttpClient<NewznabClient>().ConfigurePrimaryHttpMessageHandler(() => igdb);
                services.AddHttpClient<SabnzbdClient>().ConfigurePrimaryHttpMessageHandler(() => igdb);
            });
            var mountId = await LibraryTests.CreateMountAsync(host);
            await host.Fixture.RunSqlAsync("UPDATE \"StorageMounts\" SET \"IsReadOnly\" = FALSE");
            Directory.CreateDirectory(Path.Combine(storage.Path, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Games"));
            await LibraryTests.CreateRootAsync(host, mountId, "Games", MediaType.Game);
            foreach (var data in new[]
            {
                new SaveAcquisitionConnectionDataV1("Indexer", AcquisitionConnectionType.Newznab, "https://indexer.example.test/", "indexer-key", true, 10, [], null, null, null),
                new SaveAcquisitionConnectionDataV1("SAB", AcquisitionConnectionType.Sabnzbd, "https://sab.example.test", "client-key", true, 10, [], "games", "/downloads", downloads.Path)
            })
            {
                using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections", data);
                Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            }

            var provider = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = 'igdb'"))!;
            using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/providers/" + provider + "/secret", new SaveProviderSecretDataV1(ClientSecret, ClientId));
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Game, "1022"));
            var work = (await imported.Content.ReadFromJsonAsync<Jularr.Backend.Data.Admin.Media.V1.WorkDetailsV1>())!;
            using var listed = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + work.Id + "/platforms");
            var platforms = (await listed.Content.ReadFromJsonAsync<BaseDataList<GamePlatformV1>>())!;
            var nsw = platforms.Single(platform => platform.Name == "Nintendo Switch");

            // A game request names one of the game's platforms.
            using var missing = await host.SendAsync(HttpMethod.Post, "/api/v1/works/" + work.Id + "/requests", new CreateRequestDataV1(1));
            Assert.AreEqual(HttpStatusCode.BadRequest, missing.StatusCode);
            using var foreign = await host.SendAsync(HttpMethod.Post, "/api/v1/works/" + work.Id + "/requests", new CreateRequestDataV1(1, 999_999));
            Assert.AreEqual(HttpStatusCode.BadRequest, foreign.StatusCode);
            using var requested = await host.SendAsync(HttpMethod.Post, "/api/v1/works/" + work.Id + "/requests", new CreateRequestDataV1(1, nsw.Id));
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            // The Owner's own request needs no approval.
            Assert.AreEqual((short)2, await host.ScalarAsync("SELECT \"AcquisitionRequestStatusTypeId\" FROM \"AcquisitionRequests\""));
            Assert.AreEqual(nsw.Id, (long)(await host.ScalarAsync("SELECT \"GamePlatformId\" FROM \"WantedItems\""))!);

            // Only the wanted platform's release is taken; the best form wins.
            await RunAsync<SearchDueWantedV1>(host);
            CollectionAssert.AreEqual(new[] { "https://indexer.example.test/getnzb/nsp" }, igdb.Grabbed);

            // The release lands below its platform and tags the version.
            var job = Directory.CreateDirectory(Path.Combine(downloads.Path, "Example.Quest.Switch.NSP-GRP2")).FullName;
            File.WriteAllBytes(Path.Combine(job, "example.quest.nsp"), new byte[5000]);
            File.WriteAllText(Path.Combine(job, "grp2.nfo"), "release notes");
            igdb.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Game","status":"Completed","storage":"/downloads/Example.Quest.Switch.NSP-GRP2"}]}}""";
            await RunAsync<MonitorDownloadsV1>(host);
            var folder = Path.Combine(storage.Path, "1", "Games", "Nintendo Switch", "Example Quest (2017) {igdb-1022}");
            CollectionAssert.AreEqual(new[] { "Example Quest {igdb-1022}.nsp" }, Directory.GetFiles(folder).Select(Path.GetFileName).ToArray());
            Assert.AreEqual(nsw.Id, (long)(await host.ScalarAsync("SELECT \"GamePlatformId\" FROM \"GameReleases\""))!);
            Assert.AreEqual((short)6, await host.ScalarAsync("SELECT \"AcquisitionRequestStatusTypeId\" FROM \"AcquisitionRequests\""));

            // A scanned copy takes the platform its folder names; details list every platform on hand.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt")
                SELECT "Id", 'PC/Example Quest (2017)/setup.iso', 10, now(), now() FROM "LibraryRoots"
                """);
            var scanned = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE 'PC/%'"))!;
            using var identified = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + scanned + "/assignment", new AssignLibraryFileDataV1(work.Id, null, null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, identified.StatusCode, await identified.Content.ReadAsStringAsync());
            using var details = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + work.Id);
            CollectionAssert.AreEqual(new[] { "Nintendo Switch", "PC (Microsoft Windows)" }, (await details.Content.ReadFromJsonAsync<Jularr.Backend.Data.User.Media.V1.WorkDetailsV1>())!.Platforms);
        }

        [TestMethod]
        public async Task Game_PcInstallerDownload_IsImportedAndSurvivesAScan()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            using var downloads = new LibraryTests.TemporaryDirectory();
            var igdb = new FakeIgdb();
            await using var host = await CreateDownloadHostAsync(storage, downloads, igdb);
            var job = await GrabPcGameAsync(host, igdb, downloads);
            File.WriteAllBytes(Path.Combine(job, "setup.exe"), new byte[300]);
            File.WriteAllBytes(Path.Combine(job, "setup-1.bin"), new byte[5000]);
            await RunAsync<MonitorDownloadsV1>(host);

            await AssertGameAssetSurvivesScanAsync(host, "/setup.exe");
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"MediaAssets\""));
            var folder = Directory.GetFiles(Path.Combine(storage.Path, "1", "Games"), "setup-1.bin", SearchOption.AllDirectories);
            Assert.AreEqual(1, folder.Length);
        }

        [TestMethod]
        public async Task Game_DownloadSettledByHand_PlacesTheReleaseAndRefusesAMissingPlatform()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            using var downloads = new LibraryTests.TemporaryDirectory();
            var igdb = new FakeIgdb();
            await using var host = await CreateDownloadHostAsync(storage, downloads, igdb);
            var job = await GrabPcGameAsync(host, igdb, downloads);
            File.WriteAllBytes(Path.Combine(job, "start.dat"), new byte[300]);
            File.WriteAllBytes(Path.Combine(job, "data.dat"), new byte[5000]);
            File.WriteAllText(Path.Combine(job, "quest.nfo"), "release notes");
            await RunAsync<MonitorDownloadsV1>(host);
            var operationId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"))!;
            var address = "/api/v1/admin/activity/" + operationId + "/manual-import";

            using var read = await host.SendAsync(HttpMethod.Post, address + "/files");
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            var files = (await read.Content.ReadFromJsonAsync<ManualImportDownloadV1>())!.Files;
            CollectionAssert.AreEquivalent(new[] { "data.dat", "start.dat" }, files.Select(file => file.Path).ToArray());
            Assert.IsTrue(files.All(file => file.MediaTypeId == MediaType.Game && file.WantedItemId is not null));
            var choices = new BaseDataList<ManualImportChoiceV1>(files.Select(file => new ManualImportChoiceV1(file.Path, true, null, null)));

            var platform = (long)(await host.ScalarAsync("SELECT \"GamePlatformId\" FROM \"WantedItems\""))!;
            await host.Fixture.RunSqlAsync("UPDATE \"WantedItems\" SET \"GamePlatformId\" = NULL");
            using var refused = await host.SendAsync(HttpMethod.Post, address, new RunManualImportDownloadDataV1(choices));
            Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode);
            StringAssert.Contains(await refused.Content.ReadAsStringAsync(), "import_platform_required");
            Assert.IsTrue(File.Exists(Path.Combine(job, "start.dat")));
            await host.Fixture.RunSqlAsync($"UPDATE \"WantedItems\" SET \"GamePlatformId\" = {platform}");

            using var imported = await host.SendAsync(HttpMethod.Post, address, new RunManualImportDownloadDataV1(choices));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            var result = (await imported.Content.ReadFromJsonAsync<ManualImportResultV1>())!;
            Assert.AreEqual(1, result.Imported);
            Assert.IsTrue(result.FinishedDownload);
            Assert.IsTrue(result.Files.All(file => file.FailureKey is null));
            await AssertGameAssetSurvivesScanAsync(host, "/data.dat");
        }

        private static async Task AssertGameAssetSurvivesScanAsync(Host host, string suffix)
        {
            var main = $"""
                SELECT count(*) FROM "StoredFiles" AS file JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId"
                WHERE file."RelativePath" LIKE '%{suffix}' AND asset."MediaAssetTypeId" = 5 AND file."MissingSince" IS NULL
                """;
            Assert.AreEqual(1L, await host.ScalarAsync(main));
            await LibraryTests.ScanAsync(host, (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"LibraryRoots\""))!);
            Assert.AreEqual(1L, await host.ScalarAsync(main));
        }

        private static async Task<Host> CreateDownloadHostAsync(LibraryTests.TemporaryDirectory storage, LibraryTests.TemporaryDirectory downloads, FakeIgdb igdb)
        {
            var host = await LibraryTests.CreateHostAsync(storage.Path, services: services =>
            {
                services.AddHttpClient<IgdbClient>().ConfigurePrimaryHttpMessageHandler(() => igdb);
                services.AddHttpClient<NewznabClient>().ConfigurePrimaryHttpMessageHandler(() => igdb);
                services.AddHttpClient<SabnzbdClient>().ConfigurePrimaryHttpMessageHandler(() => igdb);
            });
            var mountId = await LibraryTests.CreateMountAsync(host);
            await host.Fixture.RunSqlAsync("UPDATE \"StorageMounts\" SET \"IsReadOnly\" = FALSE");
            Directory.CreateDirectory(Path.Combine(storage.Path, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Games"));
            await LibraryTests.CreateRootAsync(host, mountId, "Games", MediaType.Game);
            foreach (var data in new[]
            {
                new SaveAcquisitionConnectionDataV1("Indexer", AcquisitionConnectionType.Newznab, "https://indexer.example.test/", "indexer-key", true, 10, [], null, null, null),
                new SaveAcquisitionConnectionDataV1("SAB", AcquisitionConnectionType.Sabnzbd, "https://sab.example.test", "client-key", true, 10, [], "games", "/downloads", downloads.Path)
            })
            {
                using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections", data);
                Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            }

            return host;
        }

        // A requested PC game that its download client has finished; the folder returned holds what the test puts in it.
        private static async Task<string> GrabPcGameAsync(Host host, FakeIgdb igdb, LibraryTests.TemporaryDirectory downloads, string clientId = ClientId, string clientSecret = ClientSecret)
        {
            var provider = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = 'igdb'"))!;
            using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/providers/" + provider + "/secret", new SaveProviderSecretDataV1(clientSecret, clientId));
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Game, "1022"));
            var work = (await imported.Content.ReadFromJsonAsync<Jularr.Backend.Data.Admin.Media.V1.WorkDetailsV1>())!;
            using var listed = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + work.Id + "/platforms");
            var pc = (await listed.Content.ReadFromJsonAsync<BaseDataList<GamePlatformV1>>())!.Single(platform => platform.Name.StartsWith("PC", StringComparison.Ordinal));
            using var requested = await host.SendAsync(HttpMethod.Post, "/api/v1/works/" + work.Id + "/requests", new CreateRequestDataV1(1, pc.Id));
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            await RunAsync<SearchDueWantedV1>(host);
            var job = Directory.CreateDirectory(Path.Combine(downloads.Path, "Example.Quest-CODEX")).FullName;
            igdb.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Game","status":"Completed","storage":"/downloads/Example.Quest-CODEX"}]}}""";
            return job;
        }

        [TestMethod]
        public async Task Game_ScannedRoms_AreIdentifiedByTheirVerifiedDump()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var rom = new byte[1024];
            Encoding.ASCII.GetBytes("example quest cartridge").CopyTo(rom, 0);
            var unknown = Encoding.ASCII.GetBytes("unknown adventure cartridge");
            var libretro = new FakeLibretro($$"""
                clrmamepro (
                	name "Nintendo - Super Nintendo Entertainment System"
                	version "2026.10.07"
                )

                game (
                	name "Example Quest, The (USA) (Rev 1)"
                	rom ( name "Example Quest, The (USA) (Rev 1).sfc" size 1024 crc 00000000 md5 00 sha1 {{Convert.ToHexString(SHA1.HashData(rom))}} )
                )
                game (
                	name "Unknown Adventure (Japan)"
                	rom ( name "Unknown Adventure (Japan).sfc" size 27 crc 00000000 md5 00 sha1 {{Convert.ToHexString(SHA1.HashData(unknown))}} )
                )
                """);
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, services: services => services.AddHttpClient<LibretroClient>().ConfigurePrimaryHttpMessageHandler(() => libretro));
            var mountId = await LibraryTests.CreateMountAsync(host);
            var retro = Path.Combine(storage.Path, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Games", "Retro");
            Directory.CreateDirectory(retro);
            File.WriteAllBytes(Path.Combine(retro, "eq.sfc"), rom);
            File.WriteAllBytes(Path.Combine(retro, "eq-copier.smc"), [.. new byte[512], .. rom]);
            File.WriteAllText(Path.Combine(retro, "README.md"), "notes");
            File.WriteAllBytes(Path.Combine(retro, "ua.sfc"), unknown);
            File.WriteAllBytes(Path.Combine(retro, "homebrew (Europe).sfc"), Encoding.ASCII.GetBytes("homebrew"));
            File.WriteAllBytes(Path.Combine(retro, "Homebrew [!].gba"), Encoding.ASCII.GetBytes("homebrew advance"));
            File.WriteAllBytes(Path.Combine(retro, "Twin Game.sfc"), Encoding.ASCII.GetBytes("twin"));
            File.WriteAllBytes(Path.Combine(retro, "disc.chd"), Encoding.ASCII.GetBytes("disc"));
            using (var archive = ZipFile.Open(Path.Combine(retro, "eq-copy.zip"), ZipArchiveMode.Create))
            {
                await using var entry = archive.CreateEntry("eq.smc").Open();
                await entry.WriteAsync(rom);
            }

            using (var archive = ZipFile.Open(Path.Combine(retro, "unknown.zip"), ZipArchiveMode.Create))
            {
                await using var entry = archive.CreateEntry("readme.txt").Open();
                await entry.WriteAsync(Encoding.ASCII.GetBytes("not a game"));
            }

            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Games", MediaType.Game);
            await host.Fixture.RunSqlAsync("""
                WITH work AS (INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (7, 'The Example Quest') RETURNING "Id")
                INSERT INTO "WorkTitles" ("WorkId", "Title", "IsManual") SELECT "Id", 'The Example Quest', TRUE FROM work;
                WITH work AS (INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (7, 'Twin Game'), (7, 'Twin Game') RETURNING "Id")
                INSERT INTO "WorkTitles" ("WorkId", "Title", "IsManual") SELECT "Id", 'Twin Game', TRUE FROM work
                """);

            // The platform's DAT names every copy, also behind a copier header or in an archive; their title finds the single game and the DAT its platform.
            await LibraryTests.ScanAsync(host, rootId);
            Assert.AreEqual(2, libretro.Requests);
            Assert.AreEqual(3L, await host.ScalarAsync("""
                SELECT count(*) FROM "StoredFiles" AS file JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId" JOIN "Works" AS work ON work."Id" = asset."WorkId"
                WHERE work."CanonicalTitle" = 'The Example Quest'
                """));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%.md'"));
            Assert.AreEqual(Convert.ToHexStringLower(SHA1.HashData(rom)), await host.ScalarAsync("SELECT \"Sha1\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%eq-copy.zip'"));

            // Every other ROM becomes a game of its own, named by its verified dump or its cleaned file name, on the platform its dump or extension names.
            var games = await host.ScalarAsync("""
                SELECT string_agg(lower(work."CanonicalTitle") || ':' || platform."Abbreviation", ',' ORDER BY lower(work."CanonicalTitle"), platform."Abbreviation")
                FROM "StoredFiles" AS file
                    JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId"
                    JOIN "Works" AS work ON work."Id" = asset."WorkId"
                    JOIN "GameReleases" AS release ON release."WorkVersionId" = asset."WorkVersionId"
                    JOIN "GamePlatforms" AS platform ON platform."Id" = release."GamePlatformId"
                WHERE work."CanonicalTitle" <> 'The Example Quest'
                """);
            Assert.AreEqual("homebrew:GBA,homebrew:SNES,unknown adventure:SNES", games);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Works\" WHERE lower(\"CanonicalTitle\") = 'homebrew'"));

            // Two games of one title, an archive without a known ROM and a disc image keep their files for a person.
            using var unmatched = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/library/files?onlyUnmatched=true");
            var files = (await unmatched.Content.ReadFromJsonAsync<PageResult<LibraryFileDetailsV1>>())!.Items;
            CollectionAssert.AreEquivalent(new[] { "Twin Game.sfc", "disc.chd", "unknown.zip" }, files.Select(file => Path.GetFileName(file.RelativePath)).ToArray());

            // A fresh DAT and unchanged files need no second pass, and a game made from a file is not made again.
            await LibraryTests.ScanAsync(host, rootId);
            Assert.AreEqual(2, libretro.Requests);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Works\" WHERE lower(\"CanonicalTitle\") = 'homebrew'"));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"ProbedAt\" IS NULL AND \"RelativePath\" ~* '\\.(sfc|smc|gba|zip)$'"));
        }

        [TestMethod]
        public async Task Game_PlaysInTheBrowserWithSavesAndPlayTimeOfTheProfile()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var rom = new byte[1024];
            Encoding.ASCII.GetBytes("example quest cartridge").CopyTo(rom, 0);
            var libretro = new FakeLibretro($$"""
                clrmamepro (
                	name "Nintendo - Super Nintendo Entertainment System"
                	version "2026.10.07"
                )

                game (
                	name "Example Quest, The (USA)"
                	rom ( name "Example Quest, The (USA).sfc" size 1024 crc 00000000 md5 00 sha1 {{Convert.ToHexString(SHA1.HashData(rom))}} )
                )
                """);
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true, services: services => services.AddHttpClient<LibretroClient>().ConfigurePrimaryHttpMessageHandler(() => libretro));
            var mountId = await LibraryTests.CreateMountAsync(host);
            var retro = Path.Combine(storage.Path, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Games", "Retro");
            Directory.CreateDirectory(retro);
            File.WriteAllBytes(Path.Combine(retro, "eq.sfc"), rom);
            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Games", MediaType.Game);
            await host.Fixture.RunSqlAsync("""
                WITH work AS (INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (7, 'The Example Quest') RETURNING "Id")
                INSERT INTO "WorkTitles" ("WorkId", "Title", "IsManual") SELECT "Id", 'The Example Quest', TRUE FROM work
                """);
            await LibraryTests.ScanAsync(host, rootId);
            var asset = (long)(await host.ScalarAsync("SELECT \"MediaAssetId\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%eq.sfc'"))!;
            var workId = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"MediaAssets\" WHERE \"Id\" = " + asset))!;
            var api = "/api/v1/games/assets/" + asset;

            // The SNES platform plays in snes9x; the file keeps its name for the emulator.
            var game = await ReadAsync<GameV1>(host, api);
            Assert.AreEqual("snes9x", game.Emulator);
            Assert.AreEqual("eq.sfc", game.FileName);
            Assert.AreEqual(0L, game.PlayedMs);
            using var file = await host.SendAsync(HttpMethod.Get, api + "/files/eq.sfc");
            Assert.AreEqual(HttpStatusCode.OK, file.StatusCode);
            CollectionAssert.AreEqual(rom, await file.Content.ReadAsByteArrayAsync());
            using var head = await host.SendAsync(HttpMethod.Head, api + "/files/eq.sfc");
            Assert.AreEqual(HttpStatusCode.OK, head.StatusCode);
            Assert.AreEqual(rom.Length, head.Content.Headers.ContentLength);
            using var otherName = await host.SendAsync(HttpMethod.Get, api + "/files/other.sfc");
            Assert.AreEqual(HttpStatusCode.NotFound, otherName.StatusCode);

            // Save memory and the state belong to the profile and come back unchanged.
            using var noSave = await host.SendAsync(HttpMethod.Get, api + "/saves/Memory");
            Assert.AreEqual(HttpStatusCode.NotFound, noSave.StatusCode);
            byte[] memory = [1, 2, 3, 4];
            byte[] state = [.. Enumerable.Range(0, 4096).Select(index => (byte)index)];
            using var savedMemory = await host.SendAsync(HttpMethod.Put, api + "/saves/Memory", new UpdateGameSaveDataV1(memory));
            Assert.AreEqual(HttpStatusCode.OK, savedMemory.StatusCode, await savedMemory.Content.ReadAsStringAsync());
            using var savedState = await host.SendAsync(HttpMethod.Put, api + "/saves/State", new UpdateGameSaveDataV1(state));
            Assert.AreEqual(HttpStatusCode.OK, savedState.StatusCode, await savedState.Content.ReadAsStringAsync());
            CollectionAssert.AreEqual(memory, (await ReadAsync<GameSaveV1>(host, api + "/saves/Memory")).Data);
            CollectionAssert.AreEqual(state, (await ReadAsync<GameSaveV1>(host, api + "/saves/State")).Data);
            using var emptySave = await host.SendAsync(HttpMethod.Put, api + "/saves/Memory", new UpdateGameSaveDataV1([]));
            Assert.AreEqual(HttpStatusCode.BadRequest, emptySave.StatusCode);

            // Play time adds up in the game's progress, never as a resume position or a Continue entry.
            foreach (var seconds in new[] { 60, 45 })
            {
                using var played = await host.SendAsync(HttpMethod.Post, api + "/play-time", new RecordGamePlayDataV1(seconds));
                Assert.AreEqual(HttpStatusCode.OK, played.StatusCode, await played.Content.ReadAsStringAsync());
            }

            using var tooLong = await host.SendAsync(HttpMethod.Post, api + "/play-time", new RecordGamePlayDataV1(301));
            Assert.AreEqual(HttpStatusCode.BadRequest, tooLong.StatusCode);
            game = await ReadAsync<GameV1>(host, api);
            Assert.AreEqual(105_000L, game.PlayedMs);
            Assert.IsFalse((await ReadAsync<BaseDataList<ContinueItemV1>>(host, "/api/v1/continue")).Any(item => item.MediaAssetId == asset));

            // Details offers the game; its page starts EmulatorJS from Jularr only.
            using var details = await host.SendAsync(HttpMethod.Get, "/Details/" + workId);
            var detailsHtml = await details.Content.ReadAsStringAsync();
            StringAssert.Contains(detailsHtml, "href=\"/Game/" + asset + "\"");
            Assert.IsFalse(detailsHtml.Contains("/Player/" + asset, StringComparison.Ordinal));
            using var page = await host.SendAsync(HttpMethod.Get, "/Game/" + asset);
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            StringAssert.Contains(html, "data-emulator=\"snes9x\"");
            StringAssert.Contains(html, string.Format(System.Globalization.CultureInfo.CurrentCulture, "Played {0} min", 1));
            StringAssert.Contains(html, "data-file=\"" + api + "/files/eq.sfc\"");
            StringAssert.Contains(page.Headers.GetValues("Content-Security-Policy").Single(), "connect-src 'self'");

            // Switched off, nothing plays and Details offers nothing.
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'Emulation'");
            using var disabled = await host.SendAsync(HttpMethod.Get, api + "/files/eq.sfc");
            Assert.AreEqual(HttpStatusCode.Forbidden, disabled.StatusCode);
            using var detailsOff = await host.SendAsync(HttpMethod.Get, "/Details/" + workId);
            Assert.IsFalse((await detailsOff.Content.ReadAsStringAsync()).Contains("/Game/" + asset, StringComparison.Ordinal));
        }

        [TestMethod]
        public async Task Game_FilesOfTheGamesLibrary_PlayWithOrWithoutTheirGame()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var libretro = new FakeLibretro("""
                clrmamepro (
                	name "Nintendo"
                )

                game (
                	name "Other Game (USA)"
                	rom ( name "Other Game (USA).sfc" size 4 crc 00000000 md5 00 sha1 0000000000000000000000000000000000000000 )
                )
                """);
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true, services: services => services.AddHttpClient<LibretroClient>().ConfigurePrimaryHttpMessageHandler(() => libretro));
            var mountId = await LibraryTests.CreateMountAsync(host);
            var retro = Path.Combine(storage.Path, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Games", "Retro");
            Directory.CreateDirectory(retro);
            File.WriteAllBytes(Path.Combine(retro, "Twin Game.sfc"), Encoding.ASCII.GetBytes("twin rom"));
            File.WriteAllBytes(Path.Combine(retro, "homebrew.gba"), Encoding.ASCII.GetBytes("homebrew"));
            File.WriteAllBytes(Path.Combine(retro, "disc.chd"), Encoding.ASCII.GetBytes("disc"));
            await host.Fixture.RunSqlAsync("""
                WITH work AS (INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (7, 'Twin Game'), (7, 'Twin Game') RETURNING "Id")
                INSERT INTO "WorkTitles" ("WorkId", "Title", "IsManual") SELECT "Id", 'Twin Game', TRUE FROM work
                """);
            await LibraryTests.ScanAsync(host, await LibraryTests.CreateRootAsync(host, mountId, "Games", MediaType.Game));

            // The list names every file with its system; one with its game plays as the game, one without by its extension, a disc image needs a BIOS.
            var files = (await ReadAsync<PageResult<GameLibraryFileV1>>(host, "/api/v1/games/files")).Items;
            CollectionAssert.AreEqual(new[] { "disc.chd", "homebrew.gba", "Twin Game.sfc" }, files.Select(file => file.FileName).ToArray());
            var disc = files[0];
            var homebrew = files[1];
            var twin = files[2];
            Assert.IsTrue(disc is { Emulator: null, System: null, NeedsBios: true, MediaAssetId: null });
            Assert.IsTrue(homebrew is { Emulator: "mgba", System: "GBA", NeedsBios: false, Title: "homebrew", MediaAssetId: not null });
            Assert.IsTrue(twin is { Emulator: "snes9x", System: "SNES", MediaAssetId: null, WorkId: null, SizeBytes: 8 });

            // A file without its game streams under its own name, also in ranges; another name or a file the browser cannot play is not found.
            var content = "/api/v1/games/files/" + twin.StoredFileId + "/content/";
            using var whole = await host.SendAsync(HttpMethod.Get, content + "Twin%20Game.sfc");
            Assert.AreEqual(HttpStatusCode.OK, whole.StatusCode);
            Assert.AreEqual("twin rom", await whole.Content.ReadAsStringAsync());
            using var range = new HttpRequestMessage(HttpMethod.Get, content + "Twin%20Game.sfc");
            range.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(5, 7);
            range.Headers.Add("Cookie", string.Join("; ", host.Cookies.Select(cookie => cookie.Key + "=" + cookie.Value)));
            using var partial = await host.Client.SendAsync(range);
            Assert.AreEqual(HttpStatusCode.PartialContent, partial.StatusCode);
            Assert.AreEqual("rom", await partial.Content.ReadAsStringAsync());
            using var otherName = await host.SendAsync(HttpMethod.Get, content + "other.sfc");
            Assert.AreEqual(HttpStatusCode.NotFound, otherName.StatusCode);
            using var discContent = await host.SendAsync(HttpMethod.Get, "/api/v1/games/files/" + disc.StoredFileId + "/content/disc.chd");
            Assert.AreEqual(HttpStatusCode.NotFound, discContent.StatusCode);

            // The page lists them with Play or the reason; a file without its game opens the player with browser saves, one with its game goes to the game.
            using var list = await host.SendAsync(HttpMethod.Get, "/Games/Files");
            var listHtml = await list.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, list.StatusCode, listHtml);
            StringAssert.Contains(listHtml, "href=\"/Game/Files/" + twin.StoredFileId + "\"");
            StringAssert.Contains(listHtml, "href=\"/Game/" + homebrew.MediaAssetId + "\"");
            StringAssert.Contains(listHtml, "Needs a BIOS");
            using var library = await host.SendAsync(HttpMethod.Get, "/Library?type=games");
            StringAssert.Contains(await library.Content.ReadAsStringAsync(), "href=\"/Games/Files\"");
            using var player = await host.SendAsync(HttpMethod.Get, "/Game/Files/" + twin.StoredFileId);
            var playerHtml = await player.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, player.StatusCode, playerHtml);
            StringAssert.Contains(playerHtml, "data-emulator=\"snes9x\"");
            StringAssert.Contains(playerHtml, "data-file=\"" + content + "Twin%20Game.sfc\"");
            Assert.IsFalse(playerHtml.Contains("data-api=", StringComparison.Ordinal));
            using var toGame = await host.SendAsync(HttpMethod.Get, "/Game/Files/" + homebrew.StoredFileId);
            Assert.AreEqual(HttpStatusCode.Redirect, toGame.StatusCode);
            Assert.AreEqual("/Game/" + homebrew.MediaAssetId, toGame.Headers.Location!.OriginalString);

            // A profile without games sees none of them, nor their files.
            await host.Fixture.RunSqlAsync("INSERT INTO \"ProfileMediaRules\" (\"ProfileId\", \"MediaTypeId\", \"IsBlocked\") SELECT \"Id\", 7, TRUE FROM \"Profiles\"");
            Assert.AreEqual(0, (await ReadAsync<PageResult<GameLibraryFileV1>>(host, "/api/v1/games/files")).Items.Count);
            using var blocked = await host.SendAsync(HttpMethod.Get, content + "Twin%20Game.sfc");
            Assert.AreEqual(HttpStatusCode.NotFound, blocked.StatusCode);

            // Switched off, nothing plays.
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'Emulation'");
            using var disabled = await host.SendAsync(HttpMethod.Get, "/api/v1/games/files");
            Assert.AreEqual(HttpStatusCode.Forbidden, disabled.StatusCode);
        }

        // A games library with one game and the platforms of the files below; returns the game.
        private static async Task<long> CreateGameShelfAsync(Host host, LibraryTests.TemporaryDirectory storage)
        {
            var mountId = await LibraryTests.CreateMountAsync(host);
            Directory.CreateDirectory(Path.Combine(storage.Path, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Games"));
            await LibraryTests.CreateRootAsync(host, mountId, "Games", MediaType.Game);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "GamePlatforms" ("IgdbId", "Name", "Abbreviation")
                VALUES (18, 'Nintendo Entertainment System', 'NES'), (19, 'Super Nintendo Entertainment System', 'SNES'), (24, 'Game Boy Advance', 'GBA'), (29, 'Sega Mega Drive/Genesis', 'Genesis');
                INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (7, 'Quest')
                """);
            return (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Works\""))!;
        }

        private static async Task<long> AddGameFileAsync(Host host, string relativePath, string? sha1 = null)
        {
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "ProbedAt", "Sha1")
                SELECT "Id", '{relativePath}', 10, now(), now(), now(), {(sha1 is null ? "NULL" : "'" + sha1 + "'")} FROM "LibraryRoots"
                """);
            return (long)(await host.ScalarAsync($"SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" = '{relativePath}'"))!;
        }

        private static async Task AssignAsync(Host host, long storedFileId, long workId)
        {
            using var assigned = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + storedFileId + "/assignment", new AssignLibraryFileDataV1(workId, null, null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, assigned.StatusCode, await assigned.Content.ReadAsStringAsync());
        }

        private static async Task UnassignAsync(Host host, long storedFileId)
        {
            using var removed = await host.SendAsync(HttpMethod.Delete, "/api/v1/admin/library/files/" + storedFileId + "/assignment");
            Assert.AreEqual(HttpStatusCode.OK, removed.StatusCode, await removed.Content.ReadAsStringAsync());
        }

        private static async Task<string?> PlatformAsync(Host host, long storedFileId) => await host.ScalarAsync($"""
            SELECT platform."Abbreviation"
            FROM "StoredFiles" AS file
                JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId"
                JOIN "GameReleases" AS release ON release."WorkVersionId" = asset."WorkVersionId"
                JOIN "GamePlatforms" AS platform ON platform."Id" = release."GamePlatformId"
            WHERE file."Id" = {storedFileId}
            """) as string;

        private static async Task<T> ReadAsync<T>(Host host, string path)
        {
            using var response = await host.SendAsync(HttpMethod.Get, path);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }

        [TestMethod]
        public async Task Game_FileOfAnotherSystem_DoesNotKeepThePlatformOfTheFileTakenOff()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var workId = await CreateGameShelfAsync(host, storage);
            var snes = await AddGameFileAsync(host, "SNES/quest.sfc");
            var genesis = await AddGameFileAsync(host, "Genesis/quest.gen");

            await AssignAsync(host, snes, workId);
            Assert.AreEqual("SNES", await PlatformAsync(host, snes));
            await UnassignAsync(host, snes);

            // The second file takes the free version, not the first file's platform.
            await AssignAsync(host, genesis, workId);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"WorkVersions\""));
            Assert.AreEqual("Genesis", await PlatformAsync(host, genesis));
        }

        [TestMethod]
        public async Task Game_ReusedVersion_TakesThePlatformOfItsNewFileOnly()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var workId = await CreateGameShelfAsync(host, storage);
            var first = await AddGameFileAsync(host, "SNES/quest.sfc");
            await AssignAsync(host, first, workId);

            // A loose ROM is named by its extension; a file nothing names stays without a platform.
            foreach (var (path, expected) in new (string, string?)[] { ("Retro/quest.gba", "GBA"), ("Retro/quest.iso", null), ("loose.sfc", "SNES") })
            {
                await UnassignAsync(host, first);
                var next = await AddGameFileAsync(host, path);
                await AssignAsync(host, next, workId);
                Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"WorkVersions\""));
                Assert.AreEqual(expected, await PlatformAsync(host, next), path);
                await UnassignAsync(host, next);
                await AssignAsync(host, first, workId);
                Assert.AreEqual("SNES", await PlatformAsync(host, first));
            }
        }

        [TestMethod]
        public async Task Game_VerifiedDumpBeatsTheFolder_AndTheFolderBeatsTheExtension()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var libretro = new FakeLibretro("""
                clrmamepro (
                	name "Nintendo - Game Boy Advance"
                )

                game (
                	name "Other Game (USA)"
                	rom ( name "Other Game (USA).gba" size 4 crc 00000000 md5 00 sha1 0000000000000000000000000000000000000000 )
                )
                """);
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, services: services => services.AddHttpClient<LibretroClient>().ConfigurePrimaryHttpMessageHandler(() => libretro));
            var workId = await CreateGameShelfAsync(host, storage);
            var sha1 = new string('a', 40);
            await host.Fixture.RunSqlAsync($"""
                WITH catalog AS (INSERT INTO "GameRomCatalogs" ("Name", "GamePlatformId", "Version", "ImportedAt") SELECT 'Test', "Id", '1', now() FROM "GamePlatforms" WHERE "IgdbId" = 24 RETURNING "Id")
                INSERT INTO "GameRoms" ("Sha1", "GameRomCatalogId", "Name") SELECT '{sha1}', "Id", 'Quest' FROM catalog
                """);
            var dumped = await AddGameFileAsync(host, "SNES/dumped.sfc", sha1);
            await AssignAsync(host, dumped, workId);
            Assert.AreEqual("GBA", await PlatformAsync(host, dumped));

            // A scan follows the same order: the folder names the platform of an unverified ROM before its extension does.
            var folder = Path.Combine(storage.Path, "1", "Games", "SNES");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "homebrew.gba"), Encoding.ASCII.GetBytes("homebrew"));
            await LibraryTests.ScanAsync(host, (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"LibraryRoots\""))!);
            var scanned = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" = 'SNES/homebrew.gba'"))!;
            Assert.AreEqual("SNES", await PlatformAsync(host, scanned));
        }

        [TestMethod]
        public async Task Game_PlatformFolder_IsReadHoweverTheSystemIsSpelled()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var workId = await CreateGameShelfAsync(host, storage);
            foreach (var (folder, expected) in new (string, string?)[]
            {
                ("SuperNintendo", "SNES"), ("Super Nintendo Entertainment System", "SNES"), ("s.n.e.s", "SNES"), ("Nintendo Entertainment System", "NES"),
                ("gba", "GBA"), ("Game-Boy Advance", "GBA"), ("Nintendo", null)
            })
            {
                // A disc image's extension names no system, so only the folder can.
                var file = await AddGameFileAsync(host, folder + "/quest.iso");
                await AssignAsync(host, file, workId);
                Assert.AreEqual(expected, await PlatformAsync(host, file), folder);
            }
        }

        [TestMethod]
        public void Game_RomNames_NameTheirGame()
        {
            Assert.AreEqual("The Legend of Zelda - A Link to the Past", GameRomMatching.Title("Legend of Zelda, The - A Link to the Past (USA) [b]"));
            Assert.AreEqual("Super Mario World", GameRomMatching.Title("Super Mario World (USA)"));
            Assert.AreEqual(GameRomMatching.Key("The Legend of Zelda: A Link to the Past"), GameRomMatching.Key("The Legend of Zelda - A Link to the Past"));
            Assert.AreEqual("Nintendo - Game Boy Color", GameRomMatching.System("Retro/Game.GBC")!.Dat);
            Assert.IsNull(GameRomMatching.System("PC/setup.iso"));

            // Every emulated platform starts a bundled core; Mega Drive is named by system because its core also serves Master System.
            Assert.AreEqual("segaMD", GameRomMatching.Emulated(29)!.Emulator);
            Assert.AreEqual("genesis_plus_gx", GameRomMatching.Emulated(64)!.Emulator);
            Assert.IsNull(GameRomMatching.Emulated(6));
            Assert.AreEqual(GameRomMatching.Systems.Count, GameRomMatching.EmulatedPlatforms.Distinct().Count());
        }

        [TestMethod]
        [DataRow("Example.Quest.Switch.NSP-GRP2", 130, "Matches")]
        [DataRow("Example.Quest.PS4-DUPLEX", 130, "WrongPlatform")]
        [DataRow("Example.Quest-CODEX", 130, "AmbiguousTitle")]
        [DataRow("Example.Quest-CODEX", 6, "Matches")]
        [DataRow("Example.Quest.Update.v1.2.NSW-GRP", 130, "AmbiguousTitle")]
        [DataRow("Example.Quest.2.NSW-GRP", 130, "AmbiguousTitle")]
        [DataRow("Example.Quest.XBOX.ONE-GRP", 49, "Matches")]
        [DataRow("Other.Game.NSW-GRP", 130, "WrongTitle")]
        [DataRow("Example.Quest.XBOX.ONE-GRP", 11, "WrongPlatform")]
        [DataRow("Example.Quest.XBOX360-GRP", 11, "WrongPlatform")]
        [DataRow("Example.Quest.XBOX-GRP", 11, "Matches")]
        [DataRow("Example.Quest.Wii.U-GRP", 5, "WrongPlatform")]
        [DataRow("Example.Quest.v1.0.3-CODEX", 6, "Matches")]
        [DataRow("Example.Quest.Amiga-GRP", 16, "Matches")]
        [DataRow("Example.Quest.Xbox.Series.X-GRP", 169, "Matches")]
        public void Game_ReleaseNames_AreJudgedForTheWantedPlatform(string release, int platform, string expected) =>
            Assert.AreEqual(expected, GameReleaseJudge.Judge(["Example Quest"], platform, platform == 16 ? "Amiga" : null,
                new ReleaseOffer(release, 1, "Indexer", 25, "guid", new Uri("https://indexer.example.test/guid"), null, 1_000_000, DateTimeOffset.UtcNow, ["title"])).Match.ToString());

        private static async Task RunAsync<TService>(Host host) where TService : Service.Core.SystemService<AcquisitionCycleParametersV1, NoData>
        {
            await using var scope = host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<TService>().ExecuteAsync<UpdateResult>(new AcquisitionCycleParametersV1(), default);
        }

        // Serves the DAT only for the platform its header names; every other platform gets a DAT with one unrelated dump, as the real files never share a dump.
        private sealed class FakeLibretro(string dat) : HttpMessageHandler
        {
            private readonly string _platform = System.Text.RegularExpressions.Regex.Match(dat, "name \"([^\"]+)\"").Groups[1].Value;
            private int _requests;

            public int Requests => Volatile.Read(ref _requests);

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref _requests);
                StringAssert.StartsWith(request.RequestUri!.AbsolutePath, "/libretro/libretro-database/master/metadat/no-intro/Nintendo%20-%20");
                var requested = Path.GetFileNameWithoutExtension(Uri.UnescapeDataString(request.RequestUri.AbsolutePath));
                var body = requested.Contains(_platform, StringComparison.Ordinal) ? dat : $"clrmamepro (\n\tname \"{requested}\"\n)\n\ngame (\n\tname \"Placeholder (World)\"\n\trom ( name \"Placeholder (World).bin\" size 1 crc 00000000 md5 00 sha1 {new string('f', 40)} )\n)\n";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
            }
        }

        // The Twitch application it accepts; IGDB's tokens are cached per application, so a test with its own application asks for its own token.
        private sealed class FakeIgdb(string clientId = ClientId, string clientSecret = ClientSecret) : HttpMessageHandler
        {
            private const string Game = """
                {"id":1022,"name":"Example Quest","first_release_date":1488499200,"summary":"A test adventure.","cover":{"image_id":"co1abc"},
                 "platforms":[{"id":130,"name":"Nintendo Switch","abbreviation":"Switch"},{"id":130,"name":"Nintendo Switch","abbreviation":"NSW"},{"id":6,"name":"PC (Microsoft Windows)","abbreviation":"PC"}],
                 "involved_companies":[{"company":{"name":"Example Studio"},"developer":true},{"company":{"name":"Example Publisher"},"developer":false}],
                 "alternative_names":[{"name":"Beispiel Quest"}]}
                """;

            public int TokenRequests { get; private set; }
            public List<string> ApiClientIds { get; } = [];
            public List<string> Bodies { get; } = [];
            public List<string> Grabbed { get; } = [];
            public string History { get; set; } = """{"history":{"slots":[]}}""";

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var uri = request.RequestUri!;
                if (uri.Host == "id.twitch.tv")
                {
                    var form = await request.Content!.ReadAsStringAsync(cancellationToken);
                    TokenRequests++;
                    return form.Contains("client_secret=" + clientSecret, StringComparison.Ordinal) && form.Contains("client_id=" + clientId, StringComparison.Ordinal)
                        ? Json("""{"access_token":"igdb-access-token","expires_in":5000000,"token_type":"bearer"}""")
                        : new HttpResponseMessage(HttpStatusCode.BadRequest);
                }

                if (uri.Host == "indexer.example.test")
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(uri.Query.Contains("t=caps", StringComparison.Ordinal)
                            ? """<caps><limits max="100" default="100" /><searching><search available="yes" supportedParams="q" /></searching></caps>"""
                            : """
                              <rss><channel>
                                <item><title>Example.Quest.NSW-GRP</title><guid>nsw</guid><link>https://indexer.example.test/getnzb/nsw</link><size>5000000000</size></item>
                                <item><title>Example.Quest.Switch.NSP-GRP2</title><guid>nsp</guid><link>https://indexer.example.test/getnzb/nsp</link><size>5000000000</size></item>
                                <item><title>Example.Quest-CODEX</title><guid>pc</guid><link>https://indexer.example.test/getnzb/pc</link><size>5000000000</size></item>
                                <item><title>Example.Quest.PS4-DUPLEX</title><guid>ps4</guid><link>https://indexer.example.test/getnzb/ps4</link><size>5000000000</size></item>
                              </channel></rss>
                              """, Encoding.UTF8, "application/rss+xml")
                    };
                }

                if (uri.Host == "sab.example.test")
                {
                    var form = System.Web.HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(cancellationToken));
                    switch (form["mode"])
                    {
                        case "addurl":
                            Grabbed.Add(form["name"]!);
                            return Json("{\"status\":true,\"nzo_ids\":[\"SABnzbd_nzo_" + Grabbed.Count + "\"]}");
                        case "queue":
                            return Json("""{"queue":{"paused":false,"slots":[]}}""");
                        case "history":
                            return Json(History);
                        default:
                            return Json("""{"version":"4.5.0"}""");
                    }
                }

                if (request.Headers.Authorization?.Parameter != "igdb-access-token")
                {
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized);
                }

                ApiClientIds.Add(request.Headers.GetValues("Client-ID").Single());
                Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
                return Json("[" + Game + "]");
            }

            private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}
