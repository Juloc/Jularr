using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Admin.Instance.V1;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Service.System.Media.V1;
using Jularr.Backend.Logic.Media;
using Jularr.Integrations.Data.Subtitles;
using Jularr.Integrations.Logic.Subtitles;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class SubtitleTests
    {
        [TestMethod]
        public async Task Subtitles_MissingLanguage_IsFetchedBesideTheVideoOnce()
        {
            var provider = new FakeOpenSubtitles();
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, services: services => services.AddHttpClient<OpenSubtitlesClient>().ConfigurePrimaryHttpMessageHandler(() => provider));
            var mountId = await LibraryTests.CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(), "Movies", "Film (2001)");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Film.2001.1080p.WEB-DL-GRP.mkv"), "video");
            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            await LibraryTests.ScanAsync(host, rootId);
            var fileId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\""))!;
            using var assigned = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + fileId + "/assignment", new AssignLibraryFileDataV1(null, "Film", null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, assigned.StatusCode, await assigned.Content.ReadAsStringAsync());

            // English is embedded; German is wanted too.
            await host.Fixture.RunSqlAsync($"""
                UPDATE "StoredFiles" SET "ProbedAt" = now() WHERE "Id" = {fileId};
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Codec", "Language", "IsDefault", "IsForced") VALUES ({fileId}, 2, 3, 'subrip', 'eng', FALSE, FALSE);
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "Id", 'imdb', 'tt0133093' FROM "Works";
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Subtitles';
                """);
            using var unknown = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/instance/settings", new UpdateInstanceSettingsDataV1("Jularr", 1, 1, subtitleLanguages: ["xx"]));
            StringAssert.Contains(await unknown.Content.ReadAsStringAsync(), "unknown_language");
            using var missing = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/instance/settings", new UpdateInstanceSettingsDataV1("Jularr", 1, 1, subtitleLanguages: ["de", null!]));
            Assert.AreEqual(HttpStatusCode.BadRequest, missing.StatusCode, await missing.Content.ReadAsStringAsync());
            using var tooLong = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/instance/settings", new UpdateInstanceSettingsDataV1("Jularr", 1, 1, subtitleLanguages: ["de", "deutsch-lang"]));
            Assert.AreEqual(HttpStatusCode.BadRequest, tooLong.StatusCode, await tooLong.Content.ReadAsStringAsync());
            using var languages = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/instance/settings", new UpdateInstanceSettingsDataV1("Jularr", 1, 1, subtitleLanguages: ["ger, en"]));
            Assert.AreEqual(HttpStatusCode.OK, languages.StatusCode, await languages.Content.ReadAsStringAsync());

            // A provider is a connection like an indexer; its test logs in.
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections", new SaveAcquisitionConnectionDataV1("OpenSubtitles",
                AcquisitionConnectionType.OpenSubtitles, "https://api.opensubtitles.com/api/v1", "consumer-key", true, 25, [], null, null, null, "viewer", null, "account-secret"));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var connectionId = (await created.Content.ReadFromJsonAsync<CreateAcquisitionConnectionResultV1>())!.Id;
            using var tested = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections/" + connectionId + "/test");
            var check = (await tested.Content.ReadFromJsonAsync<AcquisitionConnectionTestV1>())!;
            Assert.IsTrue(check.IsAvailable, check.ErrorKey);

            // Only German is fetched, the matching release preferred, and saved beside the video for its asset.
            await using var scope = host.Services.CreateAsyncScope();
            var fetch = scope.ServiceProvider.GetRequiredService<FetchSubtitlesV1>();

            // A provider out of quota ends the run without setting the file aside for a day.
            provider.RateLimited = true;
            Assert.IsFalse((await fetch.ExecuteAsync<UpdateResult>(new SubtitleParametersV1(), default, CancellationToken.None)).Success);
            Assert.IsInstanceOfType<DBNull>(await host.ScalarAsync("SELECT \"SubtitlesCheckedAt\" FROM \"StoredFiles\" WHERE \"Id\" = " + fileId));
            provider.RateLimited = false;
            Assert.IsTrue((await fetch.ExecuteAsync<UpdateResult>(new SubtitleParametersV1(), default, CancellationToken.None)).Success);
            StringAssert.Contains(provider.Search!, "languages=de");
            StringAssert.Contains(provider.Search!, "imdb_id=133093");
            Assert.AreEqual("{\"file_id\":2,\"sub_format\":\"srt\"}", provider.Downloaded);
            Assert.AreEqual(FakeOpenSubtitles.Subtitle, File.ReadAllText(Path.Combine(folder, "Film.2001.1080p.WEB-DL-GRP.de.srt")));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%.de.srt' AND \"MediaAssetId\" IS NOT NULL"));
            Assert.IsFalse((await fetch.ExecuteAsync<UpdateResult>(new SubtitleParametersV1(), default, CancellationToken.None)).Success);
        }

        [TestMethod]
        public async Task Subtitles_SearchedByHand_AreChosenAndSavedBesideTheVideo()
        {
            var provider = new FakeOpenSubtitles();
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true, services: services => services.AddHttpClient<OpenSubtitlesClient>().ConfigurePrimaryHttpMessageHandler(() => provider));
            var mountId = await LibraryTests.CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(), "Movies", "Film (2001)");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Film.2001.1080p.WEB-DL-GRP.mkv"), "video");
            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            await LibraryTests.ScanAsync(host, rootId);
            var fileId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\""))!;
            using var assigned = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + fileId + "/assignment", new AssignLibraryFileDataV1(null, "Film", null, null, null));
            await host.Fixture.RunSqlAsync($"""
                UPDATE "StoredFiles" SET "ProbedAt" = now() WHERE "Id" = {fileId};
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "Id", 'imdb', 'tt0133093' FROM "Works";
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Subtitles';
                UPDATE "InstanceSettings" SET "SubtitleLanguages" = ARRAY['de'];
                """);
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections", new SaveAcquisitionConnectionDataV1("OpenSubtitles",
                AcquisitionConnectionType.OpenSubtitles, "https://api.opensubtitles.com/api/v1", "consumer-key", true, 25, [], null, null, null, "viewer", null, "account-secret"));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var files = "/api/v1/admin/library/files/" + fileId + "/subtitles";

            // The search lists the provider's German offers, the matching release first.
            using var searched = await host.SendAsync(HttpMethod.Post, files + "/search", new SearchSubtitlesDataV1("de"));
            Assert.AreEqual(HttpStatusCode.OK, searched.StatusCode, await searched.Content.ReadAsStringAsync());
            var offers = (await searched.Content.ReadFromJsonAsync<BaseDataList<SubtitleOfferV1>>())!;
            Assert.IsTrue(offers.Count > 0 && offers.All(offer => offer.Language == "de" && offer.ProviderName == "OpenSubtitles"));
            StringAssert.Contains(provider.Search!, "languages=de");

            // Only an offer of that search is taken; the chosen one lands beside the video once.
            using var unknown = await host.SendAsync(HttpMethod.Post, files, new DownloadSubtitleDataV1("99"));
            Assert.AreEqual(HttpStatusCode.BadRequest, unknown.StatusCode);
            using var chosen = await host.SendAsync(HttpMethod.Post, files, new DownloadSubtitleDataV1(offers[0].OfferId));
            Assert.AreEqual(HttpStatusCode.OK, chosen.StatusCode, await chosen.Content.ReadAsStringAsync());
            Assert.IsTrue((await chosen.Content.ReadFromJsonAsync<UpdateResult>())!.Success);
            Assert.AreEqual(FakeOpenSubtitles.Subtitle, File.ReadAllText(Path.Combine(folder, "Film.2001.1080p.WEB-DL-GRP.de.srt")));
            using var again = await host.SendAsync(HttpMethod.Post, files, new DownloadSubtitleDataV1(offers[0].OfferId));
            Assert.IsFalse((await again.Content.ReadFromJsonAsync<UpdateResult>())!.Success);
            using var state = await host.SendAsync(HttpMethod.Get, files);
            CollectionAssert.AreEqual(new[] { "de" }, (await state.Content.ReadFromJsonAsync<SubtitleFileV1>())!.PresentLanguages);

            // The page searches and offers the choice.
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Library/Subtitles/" + fileId);
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            using var results = await host.SendAsync(HttpMethod.Post, "/Admin/Library/Subtitles/" + fileId + "?handler=Search",
                new Dictionary<string, string> { ["__RequestVerificationToken"] = LibraryTests.Token(html), ["Language"] = "de" });
            var list = await results.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, results.StatusCode, list);
            StringAssert.Contains(list, "Use this subtitle");
        }

        [TestMethod]
        public async Task Subtitles_AFailingProvider_HoldsBackNeitherTheOthersNorTheOtherFiles()
        {
            var provider = new FakeOpenSubtitles();
            using var storage = new LibraryTests.TemporaryDirectory();
            var (host, fileId, folder) = await CreateFilmAsync(storage.Path, provider, services => services.AddHttpClient<SubDlClient>().ConfigurePrimaryHttpMessageHandler(() => new DownSubDl()));
            await using var _ = host;
            using var broken = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections", new SaveAcquisitionConnectionDataV1("SubDL",
                AcquisitionConnectionType.SubDl, "https://api.subdl.com/api/v1", "key", true, 1, [], null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, broken.StatusCode, await broken.Content.ReadAsStringAsync());

            // The search by hand lists what the working provider has.
            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/library/files/" + fileId + "/subtitles/search", new SearchSubtitlesDataV1("de"));
            Assert.AreEqual(HttpStatusCode.OK, searched.StatusCode, await searched.Content.ReadAsStringAsync());
            Assert.IsTrue((await searched.Content.ReadFromJsonAsync<BaseDataList<SubtitleOfferV1>>())!.Count > 0);

            // A language nobody offers: one provider answered, so the file is done for today.
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceSettings\" SET \"SubtitleLanguages\" = ARRAY['de', 'fr']");
            Assert.IsTrue(await FetchAsync(host));
            Assert.IsTrue(File.Exists(Path.Combine(folder, "Film.2001.1080p.WEB-DL-GRP.de.srt")));
            Assert.IsNotInstanceOfType<DBNull>(await host.ScalarAsync("SELECT \"SubtitlesCheckedAt\" FROM \"StoredFiles\" WHERE \"Id\" = " + fileId));
        }

        [TestMethod]
        public async Task Subtitles_AReadOnlyLibrary_IsNotWritten_AndARefusedWriteDoesNotStall()
        {
            var provider = new FakeOpenSubtitles();
            using var storage = new LibraryTests.TemporaryDirectory();
            var (host, fileId, folder) = await CreateFilmAsync(storage.Path, provider);
            await using var _ = host;
            var files = "/api/v1/admin/library/files/" + fileId + "/subtitles";

            await host.Fixture.RunSqlAsync("UPDATE \"StorageMounts\" SET \"IsReadOnly\" = TRUE");
            Assert.IsFalse(await FetchAsync(host));
            Assert.IsNull(provider.Search);
            using var searched = await host.SendAsync(HttpMethod.Post, files + "/search", new SearchSubtitlesDataV1("de"));
            var offers = (await searched.Content.ReadFromJsonAsync<BaseDataList<SubtitleOfferV1>>())!;
            using var chosen = await host.SendAsync(HttpMethod.Post, files, new DownloadSubtitleDataV1(offers[0].OfferId));
            Assert.AreEqual(HttpStatusCode.BadRequest, chosen.StatusCode, await chosen.Content.ReadAsStringAsync());
            StringAssert.Contains(await chosen.Content.ReadAsStringAsync(), "subtitle_library_read_only");
            Assert.IsNull(provider.Downloaded);

            // A folder that refuses the write: the file is set aside like any other, the run goes on.
            await host.Fixture.RunSqlAsync("UPDATE \"StorageMounts\" SET \"IsReadOnly\" = FALSE");
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                try
                {
                    try
                    {
                        File.WriteAllText(Path.Combine(folder, "probe"), "");
                        Assert.Inconclusive("This account writes into a folder without write permission.");
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }

                    Assert.IsTrue(await FetchAsync(host));
                    Assert.IsNotInstanceOfType<DBNull>(await host.ScalarAsync("SELECT \"SubtitlesCheckedAt\" FROM \"StoredFiles\" WHERE \"Id\" = " + fileId));
                }
                finally
                {
                    File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
            }
        }

        private static async Task<bool> FetchAsync(AuthenticationTests.Host host)
        {
            await using var scope = host.Services.CreateAsyncScope();
            return (await scope.ServiceProvider.GetRequiredService<FetchSubtitlesV1>().ExecuteAsync<UpdateResult>(new SubtitleParametersV1(), default, CancellationToken.None)).Success;
        }

        // A film that misses German subtitles, with OpenSubtitles connected.
        private static async Task<(AuthenticationTests.Host Host, long FileId, string Folder)> CreateFilmAsync(string storage, FakeOpenSubtitles provider, Action<IServiceCollection>? more = null)
        {
            var host = await LibraryTests.CreateHostAsync(storage, services: services =>
            {
                services.AddHttpClient<OpenSubtitlesClient>().ConfigurePrimaryHttpMessageHandler(() => provider);
                more?.Invoke(services);
            });
            var mountId = await LibraryTests.CreateMountAsync(host);
            var folder = Path.Combine(storage, mountId.ToString(), "Movies", "Film (2001)");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Film.2001.1080p.WEB-DL-GRP.mkv"), "video");
            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            await LibraryTests.ScanAsync(host, rootId);
            var fileId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\""))!;
            using var assigned = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + fileId + "/assignment", new AssignLibraryFileDataV1(null, "Film", null, null, null));
            await host.Fixture.RunSqlAsync($"""
                UPDATE "StoredFiles" SET "ProbedAt" = now() WHERE "Id" = {fileId};
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "Id", 'imdb', 'tt0133093' FROM "Works";
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Subtitles';
                UPDATE "InstanceSettings" SET "SubtitleLanguages" = ARRAY['de'];
                """);
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections", new SaveAcquisitionConnectionDataV1("OpenSubtitles",
                AcquisitionConnectionType.OpenSubtitles, "https://api.opensubtitles.com/api/v1", "consumer-key", true, 25, [], null, null, null, "viewer", null, "account-secret"));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            return (host, fileId, folder);
        }

        private sealed class DownSubDl : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }

        [TestMethod]
        public async Task SubDl_SeasonPack_GivesTheAskedEpisodeInItsLanguage()
        {
            var client = new SubDlClient(new HttpClient(new FakeSubDl()));
            var query = new SubtitleQuery(true, "tt0903747", null, 1, 2, ["pt"]);
            var offer = (await client.SearchAsync(new SubtitleAccess("https://api.subdl.com/api/v1", "key", null, null), query, CancellationToken.None)).Single();
            Assert.AreEqual("pt", offer.Language);
            Assert.AreEqual("two", Encoding.UTF8.GetString(await client.DownloadAsync(offer, query, CancellationToken.None)));

            // Codes as streams and files spell them.
            Assert.AreEqual("de", LanguageCodes.ToTwoLetter("ger"));
            Assert.AreEqual("pt", LanguageCodes.ToTwoLetter("pt-BR"));
            Assert.IsNull(LanguageCodes.ToTwoLetter("xx"));
        }

        private sealed class FakeSubDl : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (request.RequestUri!.Host == "dl.subdl.com")
                {
                    var archive = new MemoryStream();
                    using (var zip = new ZipArchive(archive, ZipArchiveMode.Create, true))
                    {
                        foreach (var (name, text) in new[] { ("Show.S01E01.srt", "one"), ("Show.S01E02.srt", "two") })
                        {
                            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                            writer.Write(text);
                        }
                    }

                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archive.ToArray()) });
                }

                StringAssert.Contains(request.RequestUri.Query, "season_number=1");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"status\":true,\"subtitles\":[{\"release_name\":\"Show.S01\",\"language\":\"BR_PT\",\"url\":\"/subtitle/1-2.zip\",\"hi\":false}]}",
                        Encoding.UTF8, "application/json")
                });
            }
        }

        [TestMethod]
        public async Task Subtitles_SearchedByAnAccount_BelongToItAndItsFile()
        {
            var provider = new FakeOpenSubtitles();
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true, services: services => services.AddHttpClient<OpenSubtitlesClient>().ConfigurePrimaryHttpMessageHandler(() => provider));
            var mountId = await LibraryTests.CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(), "Movies", "Film (2001)");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Film.2001.1080p.WEB-DL-GRP.mkv"), "video");
            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            await LibraryTests.ScanAsync(host, rootId);
            var fileId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\""))!;
            using var assigned = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + fileId + "/assignment", new AssignLibraryFileDataV1(null, "Film", null, null, null));
            var assetId = (await assigned.Content.ReadFromJsonAsync<AssignLibraryFileResultV1>())!.MediaAssetId;
            await host.Fixture.RunSqlAsync($"""
                UPDATE "StoredFiles" SET "ProbedAt" = now() WHERE "Id" = {fileId};
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") SELECT 9801, "WorkId", 2, 1 FROM "MediaAssets" WHERE "Id" = {assetId};
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") SELECT 9801, "WorkId", "WorkVersionId", 9801, 1 FROM "MediaAssets" WHERE "Id" = {assetId};
                INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") SELECT 9801, "Id", 'other.mkv', 1, now(), now(), 9801 FROM "LibraryRoots";
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "Id", 'imdb', 'tt0133093' FROM "Works";
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Subtitles';
                INSERT INTO "AccountPasswords" ("AccountId", "PasswordHash") SELECT 42, "PasswordHash" FROM "AccountPasswords" WHERE "AccountId" = 41;
                """);
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/connections", new SaveAcquisitionConnectionDataV1("OpenSubtitles",
                AcquisitionConnectionType.OpenSubtitles, "https://api.opensubtitles.com/api/v1", "consumer-key", true, 25, [], null, null, null, "viewer", null, "account-secret"));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var asset = "/api/v1/playback/assets/" + assetId;

            using var searched = await host.SendAsync(HttpMethod.Post, asset + "/subtitle-search", new SubtitleSearchDataV1("de"));
            Assert.AreEqual(HttpStatusCode.OK, searched.StatusCode, await searched.Content.ReadAsStringAsync());
            var offers = (await searched.Content.ReadFromJsonAsync<BaseDataList<PlaybackSubtitleOfferV1>>())!;
            Assert.IsTrue(offers.Count > 0 && offers.All(offer => offer.Language == "de" && offer.Provider == "OpenSubtitles"));

            // The offers of one file are none of another one's.
            using var otherFile = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/assets/9801/subtitle-downloads", new SubtitleDownloadDataV1(offers[0].Id));
            Assert.AreEqual(HttpStatusCode.BadRequest, otherFile.StatusCode);

            async Task SignInAsync(string email)
            {
                host.Cookies.Clear();
                using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
                using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1(email, "test-password-123"));
                Assert.AreEqual(HttpStatusCode.OK, login.StatusCode, await login.Content.ReadAsStringAsync());
            }

            // Another account cannot take them, and one that may not open the film gets nothing at all.
            await SignInAsync("b@example.test");
            using var otherAccount = await host.SendAsync(HttpMethod.Post, asset + "/subtitle-downloads", new SubtitleDownloadDataV1(offers[0].Id));
            Assert.AreEqual(HttpStatusCode.BadRequest, otherAccount.StatusCode);
            for (var search = 0; search < SubtitleSearchBudget.PerHour; search++)
            {
                using var allowed = await host.SendAsync(HttpMethod.Post, asset + "/subtitle-search", new SubtitleSearchDataV1("de"));
                Assert.AreEqual(HttpStatusCode.OK, allowed.StatusCode, await allowed.Content.ReadAsStringAsync());
            }

            using var tooMany = await host.SendAsync(HttpMethod.Post, asset + "/subtitle-search", new SubtitleSearchDataV1("de"));
            StringAssert.Contains(await tooMany.Content.ReadAsStringAsync(), "rate_limit_exceeded");
            await host.Fixture.RunSqlAsync("INSERT INTO \"ProfileMediaRules\" (\"ProfileId\", \"MediaTypeId\", \"IsBlocked\") SELECT \"Id\", 1, TRUE FROM \"Profiles\" WHERE \"OwnerAccountId\" = 42");
            using var hiddenSearch = await host.SendAsync(HttpMethod.Post, asset + "/subtitle-search", new SubtitleSearchDataV1("de"));
            Assert.AreEqual(HttpStatusCode.NotFound, hiddenSearch.StatusCode);
            using var hiddenDownload = await host.SendAsync(HttpMethod.Post, asset + "/subtitle-downloads", new SubtitleDownloadDataV1(offers[0].Id));
            Assert.AreEqual(HttpStatusCode.NotFound, hiddenDownload.StatusCode);

            // The account that searched gets the file beside the video and its track; the same text is not saved twice.
            await SignInAsync("a@example.test");
            var keys = new List<SubtitleDownloadV1>();
            for (var take = 0; take < 2; take++)
            {
                using var chosen = await host.SendAsync(HttpMethod.Post, asset + "/subtitle-downloads", new SubtitleDownloadDataV1(offers[0].Id));
                Assert.AreEqual(HttpStatusCode.OK, chosen.StatusCode, await chosen.Content.ReadAsStringAsync());
                keys.Add((await chosen.Content.ReadFromJsonAsync<SubtitleDownloadV1>())!);
            }

            Assert.IsTrue(keys[0].IsNew);
            Assert.IsFalse(keys[1].IsNew);
            Assert.AreEqual(keys[0].Key, keys[1].Key);
            Assert.AreEqual(FakeOpenSubtitles.Subtitle, File.ReadAllText(Path.Combine(folder, "Film.2001.1080p.WEB-DL-GRP.de.srt")));

            // Another text already beside the video stays, and the chosen one goes next to it.
            File.WriteAllText(Path.Combine(folder, "Film.2001.1080p.WEB-DL-GRP.de.srt"), "1\n00:00:01,000 --> 00:00:02,000\nAnders\n");
            using var next = await host.SendAsync(HttpMethod.Post, asset + "/subtitle-downloads", new SubtitleDownloadDataV1(offers[0].Id));
            var second = (await next.Content.ReadFromJsonAsync<SubtitleDownloadV1>())!;
            Assert.IsTrue(second.IsNew);
            Assert.AreNotEqual(keys[0].Key, second.Key);
            StringAssert.Contains(File.ReadAllText(Path.Combine(folder, "Film.2001.1080p.WEB-DL-GRP.de.srt")), "Anders");
            Assert.AreEqual(FakeOpenSubtitles.Subtitle, File.ReadAllText(Path.Combine(folder, "Film.2001.1080p.WEB-DL-GRP.de.2.srt")));
            using var listed = await host.SendAsync(HttpMethod.Get, asset + "/tracks");
            var german = (await listed.Content.ReadFromJsonAsync<BaseDataList<PlaybackTrackV1>>())!.Where(track => track.LanguageCode == "de").Select(track => track.Key).ToList();
            CollectionAssert.IsSubsetOf(new[] { keys[0].Key, second.Key }, german);
        }

        private sealed class FakeOpenSubtitles : HttpMessageHandler
        {
            public const string Subtitle = "1\n00:00:01,000 --> 00:00:02,000\nHallo\n";

            public string? Search { get; private set; }
            public bool RateLimited { get; set; }
            public string? Downloaded { get; private set; }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var path = request.RequestUri!.AbsolutePath;
                if (request.RequestUri.Host == "files.opensubtitles.test")
                {
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Subtitle) };
                }

                if (!request.Headers.TryGetValues("Api-Key", out var keys) || keys.Single() != "consumer-key")
                {
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized);
                }

                if (path.EndsWith("/login", StringComparison.Ordinal))
                {
                    var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                    return body.Contains("account-secret", StringComparison.Ordinal) ? Json("{\"token\":\"session\"}") : new HttpResponseMessage(HttpStatusCode.Unauthorized);
                }

                if (path.EndsWith("/subtitles", StringComparison.Ordinal))
                {
                    if (RateLimited)
                    {
                        return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                    }

                    Search = request.RequestUri.Query;
                    return Json("""
                        {"data":[
                          {"attributes":{"language":"de","download_count":900,"hearing_impaired":false,"release":"Film.2001.720p.BluRay-OTHER","files":[{"file_id":1}]}},
                          {"attributes":{"language":"de","download_count":10,"hearing_impaired":false,"release":"Film.2001.1080p.WEB-DL-GRP","files":[{"file_id":2}]}}
                        ]}
                        """);
                }

                if (path.EndsWith("/download", StringComparison.Ordinal) && request.Headers.Authorization?.Parameter == "session")
                {
                    Downloaded = await request.Content!.ReadAsStringAsync(cancellationToken);
                    return Json("{\"link\":\"https://files.opensubtitles.test/file.srt\"}");
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}
