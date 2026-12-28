using System.Net;
using System.Net.Http.Json;
using System.Text;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Provider.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.System.Media.V1;
using Jularr.Integrations.Logic.Common;
using Jularr.Integrations.Logic.Fanart;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.MusicBrainz;
using Jularr.Integrations.Logic.Wikimedia;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class MusicArtistTests
    {
        private const string Band = "aaaaaaaa-1111-2222-3333-444444444444";
        private const string Owned = "bbbbbbbb-0000-0000-0000-000000000001";
        private const string Single = "bbbbbbbb-0000-0000-0000-000000000002";
        private const string Later = "bbbbbbbb-0000-0000-0000-000000000003";

        [TestMethod]
        public async Task Artist_IsReadFromMusicBrainzAndWikimedia_AndAskedAgainOnlyAfterThirtyDays()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var sources = new FakeArtistSources();
            await using var host = await CreateHostAsync(storage.Path, sources);

            await RunAsync(host);

            Assert.AreEqual("2", await host.ScalarAsync("SELECT \"ArtistKindId\"::text FROM \"MusicArtists\" WHERE \"PersonId\" = 1"));
            Assert.AreEqual("A. Photographer|CC BY-SA 4.0", await host.ScalarAsync("SELECT \"PictureAuthor\" || '|' || \"PictureLicense\" FROM \"MusicArtists\""));
            // Both pages of the discography are read; "Various Artists" is never asked about.
            Assert.AreEqual("3", await host.ScalarAsync("SELECT count(*)::text FROM \"MusicArtistReleases\""));
            Assert.AreEqual(1, sources.ArtistReads);

            await RunAsync(host);
            Assert.AreEqual(1, sources.ArtistReads);
            await host.Fixture.RunSqlAsync("UPDATE \"MusicArtists\" SET \"ReadAt\" = now() - interval '31 days'");
            await RunAsync(host);
            Assert.AreEqual(2, sources.ArtistReads);
        }

        [TestMethod]
        public async Task ArtistPicture_WithAKey_IsFanartTvs_AndAnOutageOrARefusedKeyKeepsIt()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var sources = new FakeArtistSources();
            await using var host = await CreateHostAsync(storage.Path, sources);
            await RunAsync(host);
            Assert.AreEqual(0, sources.FanartKeys.Count);

            // Saving the key makes the artist due again, once.
            await SaveFanartKeyAsync(host);
            await RunAsync(host);
            await RunAsync(host);
            CollectionAssert.AreEqual(new[] { "project-key" }, sources.FanartKeys);
            Assert.AreEqual(2, sources.ArtistReads);
            const string Stored = "SELECT concat_ws('|', \"PictureSourceUrl\", \"PicturePageUrl\", \"PictureAuthor\", \"PictureLicense\") FROM \"MusicArtists\" WHERE \"PersonId\" = 1";
            var fanart = $"https://assets.fanart.tv/fanart/band.jpg|https://fanart.tv/artist/{Band}/";
            Assert.AreEqual(fanart, await host.ScalarAsync(Stored));
            using var picture = await host.SendAsync(HttpMethod.Get, "/api/v1/music/artists/1/picture?w=250");
            Assert.AreEqual(HttpStatusCode.OK, picture.StatusCode, await picture.Content.ReadAsStringAsync());
            Assert.IsTrue(sources.Images.Any(address => address.Host == "assets.fanart.tv"));

            foreach (var status in new[] { HttpStatusCode.InternalServerError, HttpStatusCode.Unauthorized })
            {
                sources.FanartStatus = status;
                await host.Fixture.RunSqlAsync("UPDATE \"MusicArtists\" SET \"ReadAt\" = now() - interval '31 days'");
                await host.Fixture.RunSqlAsync("DELETE FROM \"MusicArtistReleases\"");
                await RunAsync(host);
                Assert.AreEqual(fanart, await host.ScalarAsync(Stored));
                Assert.AreEqual("3", await host.ScalarAsync("SELECT count(*)::text FROM \"MusicArtistReleases\""));
                Assert.IsFalse(host.Services.GetRequiredService<ProviderObservations>().Last("fanarttv")!.Succeeded);
            }
        }

        [TestMethod]
        [DataRow(HttpStatusCode.NotFound)]
        [DataRow(HttpStatusCode.InternalServerError)]
        public async Task ArtistPicture_FanartTvHasNoneOrIsAway_TakesWikimedias(HttpStatusCode status)
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var sources = new FakeArtistSources { FanartStatus = status };
            await using var host = await CreateHostAsync(storage.Path, sources);
            await SaveFanartKeyAsync(host);

            await RunAsync(host);

            Assert.AreEqual(1, sources.FanartKeys.Count);
            Assert.AreEqual("A. Photographer", await host.ScalarAsync("SELECT \"PictureAuthor\" FROM \"MusicArtists\" WHERE \"PersonId\" = 1"));
        }

        private static async Task SaveFanartKeyAsync(Host host)
        {
            var id = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = 'fanarttv'"))!;
            using var saved = await host.SendAsync(HttpMethod.Put, $"/api/v1/admin/providers/{id}/secret", new SaveProviderSecretDataV1("project-key"));
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
        }

        [TestMethod]
        public async Task ArtistPage_ListsOurAlbumsAndTheMissingReleases_WhichAnArrivedAlbumLeaves()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var sources = new FakeArtistSources();
            await using var host = await CreateHostAsync(storage.Path, sources);
            await RunAsync(host);

            using var listed = await host.SendAsync(HttpMethod.Get, "/api/v1/music/artists?letter=e&query=band");
            Assert.AreEqual(HttpStatusCode.OK, listed.StatusCode, await listed.Content.ReadAsStringAsync());
            var item = (await listed.Content.ReadFromJsonAsync<PageResult<MusicArtistItemV1>>())!.Items.Single();
            Assert.AreEqual(1, item.AlbumCount);
            Assert.AreEqual("/api/v1/music/artists/1/picture", item.PictureUrl);
            using var other = await host.SendAsync(HttpMethod.Get, "/api/v1/music/artists?letter=x");
            Assert.AreEqual(0, (await other.Content.ReadFromJsonAsync<PageResult<MusicArtistItemV1>>())!.Items.Count);

            var artist = await ReadArtistAsync(host);
            Assert.AreEqual(ArtistKind.Group, artist.Artist.ArtistKindId);
            Assert.AreEqual(10L, artist.Albums.Single().WorkId);
            CollectionAssert.AreEqual(new[] { Later, Single }, artist.Missing.Select(release => release.ReleaseGroupId).ToArray());
            Assert.AreEqual(AlbumSecondaryKind.Live, artist.Missing[0].SecondaryKindIds.Single());
            // Only albums proper count: not the single, not the live record.
            Assert.AreEqual((1, 1), (artist.OwnAlbumCount, artist.AllAlbumCount));
            await host.Fixture.RunSqlAsync($"UPDATE \"MusicArtistReleases\" SET \"SecondaryKindIds\" = '{{}}' WHERE \"ReleaseGroupId\" = '{Later}'");
            artist = await ReadArtistAsync(host);
            Assert.AreEqual((1, 2), (artist.OwnAlbumCount, artist.AllAlbumCount));
            await host.Fixture.RunSqlAsync($"UPDATE \"MusicArtistReleases\" SET \"SecondaryKindIds\" = '{{1}}' WHERE \"ReleaseGroupId\" = '{Later}'");
            artist = await ReadArtistAsync(host);

            // The single arrives in the library and is no longer missing.
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (30, 6, 'The Single');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (30, 'musicbrainz', '{Single}');
                INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (30, 1, 9, 1);
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (3, 30);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (3, 30, 3);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (3, 30, 3, 2);
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId")
                SELECT "Id", 'Single/01.flac', 1, now(), now(), 3 FROM "LibraryRoots";
                """);
            artist = await ReadArtistAsync(host);
            CollectionAssert.AreEquivalent(new[] { 10L, 30L }, artist.Albums.Select(album => album.WorkId).ToArray());
            CollectionAssert.AreEqual(new[] { Later }, artist.Missing.Select(release => release.ReleaseGroupId).ToArray());

            using var unknown = await host.SendAsync(HttpMethod.Get, "/api/v1/music/artists/99");
            Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);
        }

        [TestMethod]
        public async Task ArtistPicture_IsWikimedias_ElseTheNewestAlbumsCover()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var sources = new FakeArtistSources();
            await using var host = await CreateHostAsync(storage.Path, sources);
            await RunAsync(host);

            using var wiki = await host.SendAsync(HttpMethod.Get, "/api/v1/music/artists/1/picture?w=250");
            Assert.AreEqual(HttpStatusCode.OK, wiki.StatusCode, await wiki.Content.ReadAsStringAsync());
            Assert.IsTrue(sources.Images.Any(address => address.Host == "thumb.wikimedia.org" && address.Query.Length == 0));

            await host.Fixture.RunSqlAsync("UPDATE \"MusicArtists\" SET \"PictureSourceUrl\" = NULL");
            using var cover = await host.SendAsync(HttpMethod.Get, "/api/v1/music/artists/1/picture?w=250");
            Assert.AreEqual(HttpStatusCode.OK, cover.StatusCode, await cover.Content.ReadAsStringAsync());
            Assert.IsTrue(sources.Images.Any(address => address.Host == "coverartarchive.org"));
        }

        [TestMethod]
        public async Task MissingAlbum_HasACoverThroughJularr_OnlyForAStoredReleaseGroup()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var sources = new FakeArtistSources { CoversMissing = [Single] };
            await using var host = await CreateHostAsync(storage.Path, sources);
            await RunAsync(host);

            var missing = (await ReadArtistAsync(host)).Missing;
            Assert.AreEqual($"/api/v1/music/artists/1/missing/{Later}/cover", missing[0].CoverUrl);
            using var cover = await host.SendAsync(HttpMethod.Get, missing[0].CoverUrl + "?w=250");
            Assert.AreEqual(HttpStatusCode.OK, cover.StatusCode, await cover.Content.ReadAsStringAsync());
            Assert.IsTrue(sources.Images.Any(address => address.AbsolutePath == $"/release-group/{Later}/front-500"));

            // Without a cover: 404, and the provider is asked once.
            var asked = sources.Images.Count;
            for (var i = 0; i < 2; i++)
            {
                using var none = await host.SendAsync(HttpMethod.Get, missing[1].CoverUrl);
                Assert.AreEqual(HttpStatusCode.NotFound, none.StatusCode);
            }

            Assert.AreEqual(asked + 1, sources.Images.Count);

            foreach (var path in new[] { "/api/v1/music/artists/1/missing/cccccccc-0000-0000-0000-000000000009/cover", $"/api/v1/music/artists/1/missing/{Owned}/cover", $"/api/v1/music/artists/2/missing/{Later}/cover" })
            {
                using var refused = await host.SendAsync(HttpMethod.Get, path);
                Assert.AreEqual(HttpStatusCode.NotFound, refused.StatusCode, path);
            }

            Assert.AreEqual(asked + 1, sources.Images.Count);
        }

        [TestMethod]
        public async Task MissingAlbum_BecomesOneTitle_WhichCanBeRequested()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            var sources = new FakeArtistSources();
            await using var host = await CreateHostAsync(storage.Path, sources);
            await RunAsync(host);
            Assert.IsNull((await ReadArtistAsync(host)).Missing[0].WorkId);

            var first = await OpenMissingAsync(host, Later);
            Assert.AreEqual(first, await OpenMissingAsync(host, Later));
            Assert.AreEqual("1", await host.ScalarAsync($"SELECT count(*)::text FROM \"WorkExternalIdentities\" WHERE \"Value\" = '{Later}'"));
            Assert.AreEqual("On Stage|2021", await host.ScalarAsync($"SELECT \"CanonicalTitle\" || '|' || \"ReleaseYear\" FROM \"Works\" WHERE \"Id\" = {first}"));
            Assert.AreEqual(first, (await ReadArtistAsync(host)).Missing[0].WorkId);
            using var requested = await host.SendAsync(HttpMethod.Post, $"/api/v1/works/{first}/requests", new CreateRequestDataV1(1));
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());

            using var owned = await host.SendAsync(HttpMethod.Post, $"/api/v1/music/artists/1/missing/{Owned}/work");
            Assert.AreEqual(HttpStatusCode.NotFound, owned.StatusCode);
        }

        private static async Task<long> OpenMissingAsync(Host host, string releaseGroup)
        {
            using var opened = await host.SendAsync(HttpMethod.Post, $"/api/v1/music/artists/1/missing/{releaseGroup}/work");
            Assert.AreEqual(HttpStatusCode.OK, opened.StatusCode, await opened.Content.ReadAsStringAsync());
            return (await opened.Content.ReadFromJsonAsync<MusicAlbumWorkV1>())!.WorkId;
        }

        private static async Task<MusicArtistV1> ReadArtistAsync(Host host)
        {
            using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/music/artists/1");
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            return (await read.Content.ReadFromJsonAsync<MusicArtistV1>())!;
        }

        internal static async Task RunAsync(Host host)
        {
            await using var scope = host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<RefreshMusicArtistsV1>().ExecuteAsync<UpdateResult>(new CoverParametersV1(), default);
        }

        // One band with one album of ours, and "Various Artists" with another.
        internal static async Task<Host> CreateHostAsync(string storage, FakeArtistSources sources)
        {
            var host = await LibraryTests.CreateHostAsync(storage, services: services =>
            {
                services.AddSingleton(new RequestPace<MusicBrainzClient>(TimeSpan.Zero));
                services.AddHttpClient<MusicBrainzClient>().ConfigurePrimaryHttpMessageHandler(() => sources);
                services.AddHttpClient<WikimediaClient>().ConfigurePrimaryHttpMessageHandler(() => sources);
                services.AddHttpClient<FanartClient>().ConfigurePrimaryHttpMessageHandler(() => sources);
                services.AddHttpClient<CoverClient>().ConfigurePrimaryHttpMessageHandler(() => sources);
            });
            var mountId = await LibraryTests.CreateMountAsync(host);
            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Music", MediaType.Music);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (10, 6, 'The Album', 2019), (20, 6, 'A Sampler', 2020);
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (10, 'musicbrainz', '{Owned}');
                INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "Value", "ProviderId")
                SELECT 10, 'Poster', 'https://coverartarchive.org/release-group/{Owned}/front-500', "Id" FROM "Providers" WHERE "Key" = 'musicbrainz';
                INSERT INTO "People" ("Id", "Name") VALUES (1, 'Example Band'), (2, 'Various Artists');
                INSERT INTO "PersonExternalIdentities" ("PersonId", "Namespace", "Value") VALUES (1, 'musicbrainz', '{Band}'), (2, 'musicbrainz', '89ad4ac3-39f7-470e-963a-56509c546377');
                INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (10, 1, 9, 1), (20, 2, 9, 1);
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (1, 10), (2, 20);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 10, 1), (2, 20, 2);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (1, 10, 1, 2), (2, 20, 2, 2);
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId")
                VALUES ({rootId}, 'Album/01.flac', 1, now(), now(), 1), ({rootId}, 'Sampler/01.flac', 1, now(), now(), 2);
                """);
            return host;
        }

        internal sealed class FakeArtistSources : HttpMessageHandler
        {
            public int ArtistReads { get; private set; }
            // Release groups the Cover Art Archive has no cover of.
            public string[] CoversMissing { get; init; } = [];
            public List<Uri> Images { get; } = [];
            // The keys fanart.tv was asked with, and how it answers.
            public List<string> FanartKeys { get; } = [];
            public HttpStatusCode FanartStatus { get; set; } = HttpStatusCode.OK;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var uri = request.RequestUri!;
                switch (uri.Host)
                {
                    case "musicbrainz.org" when uri.AbsolutePath == "/ws/2/artist/" + Band:
                        ArtistReads++;
                        return Json("""{"type":"Group","relations":[{"type":"wikidata","url":{"resource":"https://www.wikidata.org/wiki/Q42"}}]}""");
                    case "musicbrainz.org" when uri.AbsolutePath == "/ws/2/release-group" && uri.Query.Contains("offset=0", StringComparison.Ordinal):
                        return Json($$"""{"release-group-count":3,"release-groups":[{"id":"{{Owned}}","title":"The Album","primary-type":"Album","first-release-date":"2019-05-03"},{"id":"{{Single}}","title":"The Single","primary-type":"Single","first-release-date":"2018"}]}""");
                    case "musicbrainz.org" when uri.AbsolutePath == "/ws/2/release-group" && uri.Query.Contains("offset=2", StringComparison.Ordinal):
                        return Json($$"""{"release-group-count":3,"release-groups":[{"id":"{{Later}}","title":"On Stage","primary-type":"Album","secondary-types":["Live"],"first-release-date":"2021-02"}]}""");
                    case "www.wikidata.org":
                        return Json("""{"claims":{"P18":[{"rank":"normal","mainsnak":{"datavalue":{"value":"Band.jpg"}}}]}}""");
                    case "commons.wikimedia.org":
                        return Json("""{"query":{"pages":[{"imageinfo":[{"thumburl":"https://thumb.wikimedia.org/wikipedia/commons/thumb/9/92/Example.jpg/1280px-Example.jpg?utm_source=commons.wikimedia.org&utm_campaign=imageinfo&utm_content=thumbnail","descriptionurl":"https://commons.wikimedia.org/wiki/File:Example.jpg","extmetadata":{"Artist":{"value":"<a href=\"x\">A.&#160;Photographer</a>"},"LicenseShortName":{"value":"CC BY-SA 4.0"}}}]}]}}""");
                    case "webservice.fanart.tv" when uri.AbsolutePath == "/v3.2/music/" + Band:
                        FanartKeys.Add(request.Headers.GetValues("api-key").Single());
                        return FanartStatus == HttpStatusCode.OK
                            ? Json("""{"artistthumb":[{"url":"https://assets.fanart.tv/fanart/band.jpg","lang":"","likes":"3"}]}""")
                            : Task.FromResult(new HttpResponseMessage(FanartStatus));
                    case "thumb.wikimedia.org" or "coverartarchive.org" or "assets.fanart.tv":
                        Images.Add(uri);
                        if (CoversMissing.Any(group => uri.AbsolutePath.Contains(group, StringComparison.Ordinal)))
                        {
                            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                        }

                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[64]]) });
                    default:
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                }
            }

            private static Task<HttpResponseMessage> Json(string json) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }
}
