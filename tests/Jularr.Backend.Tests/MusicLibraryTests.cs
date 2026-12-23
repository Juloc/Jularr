using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Music.V1;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class MusicLibraryTests
    {
        [TestMethod]
        public async Task Albums_AreSearchedOrderedAndNarrowedByGenre_AndAreNoneForAProfileWithoutMusic()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage.Path);

            // Newest in the library first; an album without a file is none.
            var albums = await ReadAsync<PageResult<MusicAlbumItemV1>>(host, "/albums");
            Assert.AreEqual("12 11 10", Ids(albums));
            var first = albums.Items[2];
            Assert.AreEqual(("Alpha", 1999, AlbumKind.Album, 2), (first.Title, first.Year, first.AlbumKindId, first.SongCount));
            Assert.AreEqual((1L, "Ärzte Band"), (first.Artists.Single().Id, first.Artists.Single().Name));
            Assert.AreEqual("/api/v1/covers/external?u=https%3A%2F%2Fcoverartarchive.org%2Frelease-group%2Fx%2Ffront-500&w=" + CoverPaths.ExternalWidths[0], first.CoverUrl);

            Assert.AreEqual("10 11 12", Ids(await ReadAsync<PageResult<MusicAlbumItemV1>>(host, "/albums?order=Title")));
            Assert.AreEqual("12 11 10", Ids(await ReadAsync<PageResult<MusicAlbumItemV1>>(host, "/albums?order=Year")));
            Assert.AreEqual("11 10 12", Ids(await ReadAsync<PageResult<MusicAlbumItemV1>>(host, "/albums?order=Artist")));
            // Equal titles keep one order across pages.
            var pages = new List<long>();
            for (var page = 1; page <= 3; page++)
            {
                pages.AddRange((await ReadAsync<PageResult<MusicAlbumItemV1>>(host, $"/albums?order=Title&pageSize=1&page={page}")).Items.Select(item => item.WorkId));
            }

            CollectionAssert.AreEqual(new[] { 10L, 11L, 12L }, pages);
            Assert.AreEqual("10", Ids(await ReadAsync<PageResult<MusicAlbumItemV1>>(host, "/albums?search=" + Uri.EscapeDataString("äRZTE"))));
            Assert.AreEqual("12", Ids(await ReadAsync<PageResult<MusicAlbumItemV1>>(host, "/albums?search=GAMMA")));
            Assert.AreEqual("", Ids(await ReadAsync<PageResult<MusicAlbumItemV1>>(host, "/albums?search=%25")));
            Assert.AreEqual("12 10", Ids(await ReadAsync<PageResult<MusicAlbumItemV1>>(host, "/albums?genre=Rock")));
            var genres = await ReadAsync<BaseDataList<MusicGenreV1>>(host, "/albums/genres");
            Assert.AreEqual("Rock:2 Pop:1", string.Join(' ', genres.Select(item => item.Genre + ":" + item.Count)));

            await host.Fixture.RunSqlAsync("""INSERT INTO "ProfileMediaRules" ("ProfileId", "MediaTypeId", "IsBlocked") SELECT "Id", 6, TRUE FROM "Profiles" """);
            Assert.AreEqual("", Ids(await ReadAsync<PageResult<MusicAlbumItemV1>>(host, "/albums")));
            Assert.AreEqual(0, (await ReadAsync<BaseDataList<MusicGenreV1>>(host, "/albums/genres")).Count);
        }

        [TestMethod]
        public async Task Songs_ArePagedSearchedAndOrdered_AndAreNoneForAProfileWithoutMusic()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage.Path);

            // Equal titles keep one order across pages; a song without a file is none.
            var pages = new List<long>();
            for (var page = 1; page <= 4; page++)
            {
                pages.AddRange((await ReadAsync<PageResult<SongV1>>(host, $"/songs?pageSize=1&page={page}")).Items.Select(song => song.WorkUnitId));
            }

            CollectionAssert.AreEqual(new[] { 102L, 111L, 101L, 121L }, pages);
            var songs = await ReadAsync<PageResult<SongV1>>(host, "/songs?order=Album");
            Assert.AreEqual("101 102 111 121", SongIds(songs));
            Assert.AreEqual((10L, "Alpha", true), (songs.Items[0].AlbumWorkId, songs.Items[0].AlbumTitle, songs.Items[0].IsPlayable));
            StringAssert.StartsWith(songs.Items[0].CoverUrl, "/api/v1/covers/external?");
            Assert.AreEqual("121 111 102 101", SongIds(await ReadAsync<PageResult<SongV1>>(host, "/songs?order=Newest")));
            Assert.AreEqual("111 101 102 121", SongIds(await ReadAsync<PageResult<SongV1>>(host, "/songs?order=Artist")));
            Assert.AreEqual("101", SongIds(await ReadAsync<PageResult<SongV1>>(host, "/songs?search=" + Uri.EscapeDataString("üBER"))));
            Assert.AreEqual("102 101", SongIds(await ReadAsync<PageResult<SongV1>>(host, "/songs?search=" + Uri.EscapeDataString("ÄRZTE"))));

            await host.Fixture.RunSqlAsync("""INSERT INTO "ProfileMediaRules" ("ProfileId", "MediaTypeId", "IsBlocked") SELECT "Id", 6, TRUE FROM "Profiles" """);
            Assert.AreEqual("", SongIds(await ReadAsync<PageResult<SongV1>>(host, "/songs")));
        }

        private static string SongIds(PageResult<SongV1> songs) => string.Join(' ', songs.Items.Select(song => song.WorkUnitId));

        private static string Ids(PageResult<MusicAlbumItemV1> albums) => string.Join(' ', albums.Items.Select(item => item.WorkId));

        private static async Task<T> ReadAsync<T>(Host host, string path)
        {
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/music" + path);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, path + " " + await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }

        // Alpha (10, then 11 with the same title) and Gamma (12), and one album without a file.
        private static async Task<Host> CreateAsync(string storage)
        {
            var host = await LibraryTests.CreateHostAsync(storage);
            var mount = await LibraryTests.CreateMountAsync(host);
            var root = await LibraryTests.CreateRootAsync(host, mount, "Music", MediaType.Music);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (10, 6, 'Alpha', 1999), (11, 6, 'Alpha', 2005), (12, 6, 'Gamma', 2020), (13, 6, 'Nothing', 2021);
                INSERT INTO "MusicAlbums" ("WorkId", "AlbumKindId") VALUES (10, 1);
                INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "Value", "ProviderId")
                SELECT entry.work, entry.key, entry.value, provider."Id" FROM "Providers" AS provider,
                    (VALUES (10, 'Poster', 'https://coverartarchive.org/release-group/x/front-500'), (10, 'Genres', 'Rock, Pop'), (12, 'Genres', 'Rock')) AS entry (work, key, value)
                WHERE provider."Key" = 'musicbrainz';
                INSERT INTO "People" ("Id", "Name") VALUES (1, 'Ärzte Band'), (2, 'Zulu'), (3, 'Another');
                INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (10, 1, 9, 1), (11, 3, 9, 1), (12, 2, 9, 1), (13, 1, 9, 1);
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number", "Title", "DiscNumber") VALUES
                    (101, 10, 5, 1, 'Über uns', 1), (102, 10, 5, 2, 'Echo', 1), (111, 11, 5, 1, 'Echo', 1), (121, 12, 5, 1, 'Zebra', 1), (131, 13, 5, 1, 'Unheard', 1);
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (10, 10), (11, 11), (12, 12);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (10, 10, 10), (11, 11, 11), (12, 12, 12);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (101, 10, 10, 101, 2), (102, 10, 10, 102, 2), (111, 11, 11, 111, 2), (121, 12, 12, 121, 2);
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId", "CreatedAt")
                SELECT {root}, asset."Id"::text || '.flac', 1, now(), now(), asset."Id", timestamptz '2020-01-01' + make_interval(days => asset."Id"::integer) FROM "MediaAssets" AS asset;
                """);
            return host;
        }
    }
}
