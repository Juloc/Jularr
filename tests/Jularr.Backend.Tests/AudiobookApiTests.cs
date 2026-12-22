using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.User.Listening.V1;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Media;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class AudiobookApiTests
    {
        private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

        [TestMethod]
        public async Task List_ShowsEveryRecording_StartedFirst_ThenByVolumeAndLanguage()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage);
            var german = await SaveAsync(host, storage, "de", null, [new("Anna", "Erzählerin")], [("a.mp3", 100_000)]);
            var english = await SaveAsync(host, storage, "en", null, [new("Ben", null)], [("b.mp3", 100_000), ("c.mp3", null)]);
            var volume = await SaveAsync(host, storage, "de", 2, [new("Anna", "Erzählerin")], [("d.mp3", 200_000)]);

            var list = await ReadAsync<BaseDataList<AudiobookV1>>(host, "/api/v1/works/10/audiobooks");
            CollectionAssert.AreEqual(new[] { german, english, volume }, list.Select(item => item.MediaAssetId).ToArray());
            Assert.AreEqual(("Anna", "Erzählerin"), (list[0].Narrators[0].Name, list[0].Narrators[0].Figure));
            Assert.AreEqual((100_000L, 1, (long?)null), (list[0].TotalDurationMs!.Value, list[0].PartCount, list[0].PositionMs));
            Assert.AreEqual(((long?)null, 2), (list[1].TotalDurationMs, list[1].PartCount));
            Assert.AreEqual(2m, list[2].VolumeNumber);

            await ListenAsync(host, volume, 1, 5_000);
            await ListenAsync(host, english, 1, 6_000);
            list = await ReadAsync<BaseDataList<AudiobookV1>>(host, "/api/v1/works/10/audiobooks");
            CollectionAssert.AreEqual(new[] { english, volume, german }, list.Select(item => item.MediaAssetId).ToArray());
            Assert.AreEqual((6_000L, false), (list[0].PositionMs!.Value, list[0].IsCompleted));
            Assert.IsNotNull(list[0].UpdatedAt);
        }

        [TestMethod]
        public async Task Detail_HasPartsAndChaptersOverTheWholeLength_AndThePlaceToGoOn()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage);
            var asset = await SaveAsync(host, storage, "de", 1, [], [("1.mp3", 100_000), ("2.mp3", 200_000), ("3.mp3", null)]);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "MediaChapters" ("StoredFileId", "ChapterIndex", "StartMs", "EndMs", "Title")
                SELECT "Id", chapter, chapter * 40000, chapter * 40000 + 40000, CASE chapter WHEN 0 THEN 'Start' END FROM "StoredFiles", generate_series(0, 1) AS chapter WHERE "RelativePath" = '1.mp3';
                INSERT INTO "People" ("Id", "Name") VALUES (500, 'Example Author');
                INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (10, 500, 7, 1);
                INSERT INTO "Franchises" ("Id", "Name") OVERRIDING SYSTEM VALUE VALUES (600, 'Example Series');
                UPDATE "Works" SET "FranchiseId" = 600, "FranchisePosition" = 2 WHERE "Id" = 10;
                """);

            var detail = await ReadAsync<AudiobookDetailV1>(host, "/api/v1/audiobooks/" + asset);
            Assert.AreEqual((10L, "Example Book", "Example Author", "Example Series", 2m),
                (detail.Book.WorkId, detail.Book.Title, detail.Book.Authors.Single(), detail.Book.SeriesName, detail.Book.SeriesPosition!.Value));
            CollectionAssert.AreEqual(new[] { "1 0 100000", "2 100000 200000", "3 300000 " }, detail.Parts.Select(part => $"{part.Number} {part.OffsetMs} {part.DurationMs}").ToArray());
            CollectionAssert.AreEqual(new[] { "1 Start 0 40000 1", "2  40000 40000 1", "3 Title 2 100000 200000 2", "4 Title 3 300000  3" },
                detail.Chapters.Select(chapter => $"{chapter.Number} {chapter.Title} {chapter.StartMs} {chapter.DurationMs} {chapter.PartNumber}").ToArray());
            Assert.AreEqual((1, 0L, (long?)null), (detail.Resume.PartNumber, detail.Resume.PositionMs, detail.Audiobook.TotalDurationMs));

            await ListenAsync(host, asset, 2, 50_000);
            detail = await ReadAsync<AudiobookDetailV1>(host, "/api/v1/audiobooks/" + asset);
            Assert.AreEqual((2, 50_000L, 150_000L), (detail.Resume.PartNumber, detail.Resume.PositionMs, detail.Audiobook.PositionMs!.Value));
            var item = (await ReadAsync<PageResult<ListeningContinueItemV1>>(host, "/api/v1/listening/continue")).Items.Single();
            Assert.AreEqual((3, "Title 2", 150_000L, 1m), (item.ChapterNumber, item.ChapterTitle, item.PositionMs, item.VolumeNumber!.Value));
        }

        [TestMethod]
        public async Task Cover_ComesFromTheFile_ElseThePoster_AndTheFileIsOpenedOnce()
        {
            using var storage = new TemporaryDirectory();
            var images = new Images();
            await using var host = await CreateAsync(storage, images);
            var pictured = await SaveAsync(host, storage, "de", null, [], [("a.mp3", 100_000)]);
            var plain = await SaveAsync(host, storage, "en", null, [], [("b.mp3", 100_000)]);
            var path = Directory.EnumerateFiles(storage.Path, "a.mp3", SearchOption.AllDirectories).Single();
            WritePicture(path, Png);

            var url = (await ReadAsync<AudiobookDetailV1>(host, "/api/v1/audiobooks/" + pictured)).Audiobook.CoverUrl;
            using var cover = await host.SendAsync(HttpMethod.Get, url);
            Assert.AreEqual(HttpStatusCode.OK, cover.StatusCode, await cover.Content.ReadAsStringAsync());
            CollectionAssert.AreEqual(Png, await cover.Content.ReadAsByteArrayAsync());
            StringAssert.Contains(cover.Headers.CacheControl!.ToString(), "max-age=31536000");

            // The second request answers from the cache: the file is gone.
            File.Delete(path);
            using var again = await host.SendAsync(HttpMethod.Get, url);
            Assert.AreEqual(HttpStatusCode.OK, again.StatusCode);

            using var none = await host.SendAsync(HttpMethod.Get, $"/api/v1/audiobooks/{plain}/cover");
            Assert.AreEqual(HttpStatusCode.NotFound, none.StatusCode);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "Value", "ProviderId")
                SELECT 10, 'Poster', 'https://image.tmdb.org/t/p/w500/poster.png', "Id" FROM "Providers" WHERE "Key" = 'tmdb'
                """);
            // "No picture" was remembered: one written into the file without the library noticing is not read.
            WritePicture(Directory.EnumerateFiles(storage.Path, "b.mp3", SearchOption.AllDirectories).Single(), [.. Png, 1]);
            using var poster = await host.SendAsync(HttpMethod.Get, $"/api/v1/audiobooks/{plain}/cover?w=250");
            Assert.AreEqual(HttpStatusCode.OK, poster.StatusCode, await poster.Content.ReadAsStringAsync());
            CollectionAssert.AreEqual(Png, await poster.Content.ReadAsByteArrayAsync());
            Assert.AreEqual(1, images.Requests);
            using var width = await host.SendAsync(HttpMethod.Get, $"/api/v1/audiobooks/{plain}/cover?w=123");
            Assert.AreEqual(HttpStatusCode.NotFound, width.StatusCode);
        }

        [TestMethod]
        public async Task Continue_CanBeTakenOff_ComesBack_AndShowsAGrownOne_AndProgressCanBeSet()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage);
            var asset = await SaveAsync(host, storage, "de", null, [], [("1.mp3", 100_000), ("2.mp3", 100_000)]);
            await ListenAsync(host, asset, 1, 10_000);
            Assert.AreEqual(1, await ContinueCountAsync(host));

            await SendAsync(host, HttpMethod.Delete, "/api/v1/listening/continue/" + asset);
            Assert.AreEqual(0, await ContinueCountAsync(host));
            await ListenAsync(host, asset, 1, 20_000);
            Assert.AreEqual(1, await ContinueCountAsync(host));

            await SendAsync(host, HttpMethod.Put, $"/api/v1/audiobooks/{asset}/progress", new UpdateAudiobookProgressDataV1(true));
            var audiobook = (await ReadAsync<AudiobookDetailV1>(host, "/api/v1/audiobooks/" + asset)).Audiobook;
            Assert.AreEqual((200_000L, true), (audiobook.PositionMs!.Value, audiobook.IsCompleted));
            Assert.AreEqual(0, await ContinueCountAsync(host));

            await SaveAsync(host, storage, "de", null, [], [("1.mp3", 100_000), ("2.mp3", 100_000), ("3.mp3", 100_000)]);
            var grown = (await ReadAsync<PageResult<ListeningContinueItemV1>>(host, "/api/v1/listening/continue")).Items.Single();
            Assert.AreEqual((3, 200_000L, 300_000L), (grown.ChapterNumber, grown.PositionMs, grown.TotalDurationMs!.Value));
            Assert.IsFalse((await ReadAsync<AudiobookDetailV1>(host, "/api/v1/audiobooks/" + asset)).Audiobook.IsCompleted);

            await SendAsync(host, HttpMethod.Put, $"/api/v1/audiobooks/{asset}/progress", new UpdateAudiobookProgressDataV1(false));
            Assert.AreEqual(0L, await host.ScalarAsync("""SELECT count(*) FROM "ListeningProgress" """));
        }

        [TestMethod]
        public async Task OtherProfiles_HiddenWorks_AndFilms_ShowNothing()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage);
            var asset = await SaveAsync(host, storage, "de", null, [], [("1.mp3", 100_000)]);
            await ListenAsync(host, asset, 1, 10_000);

            // The place belongs to another profile now.
            await host.Fixture.RunSqlAsync("""
                BEGIN;
                INSERT INTO "Profiles" ("Id", "OwnerAccountId", "DisplayName", "UiLocaleId") SELECT 900, 41, 'Other', "UiLocaleId" FROM "Profiles" LIMIT 1;
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (41, 900);
                COMMIT;
                UPDATE "ListeningProgress" SET "ProfileId" = 900;
                """);
            Assert.IsNull((await ReadAsync<BaseDataList<AudiobookV1>>(host, "/api/v1/works/10/audiobooks")).Single().PositionMs);
            Assert.AreEqual(0, await ContinueCountAsync(host));

            var film = await FilmAsync(host, storage);
            foreach (var path in new[] { "/api/v1/audiobooks/" + film, $"/api/v1/audiobooks/{film}/cover" })
            {
                using var refused = await host.SendAsync(HttpMethod.Get, path);
                Assert.AreEqual(HttpStatusCode.NotFound, refused.StatusCode, path);
            }

            using var hide = await host.SendAsync(HttpMethod.Delete, "/api/v1/listening/continue/" + film);
            Assert.AreEqual(HttpStatusCode.NotFound, hide.StatusCode);
            using var heard = await host.SendAsync(HttpMethod.Put, $"/api/v1/audiobooks/{film}/progress", new UpdateAudiobookProgressDataV1(true));
            Assert.AreEqual(HttpStatusCode.NotFound, heard.StatusCode);

            await host.Fixture.RunSqlAsync("""INSERT INTO "ProfileMediaRules" ("ProfileId", "MediaTypeId", "IsBlocked") SELECT "Id", 3, TRUE FROM "Profiles" """);
            Assert.AreEqual(0, (await ReadAsync<BaseDataList<AudiobookV1>>(host, "/api/v1/works/10/audiobooks")).Count);
            using var blocked = await host.SendAsync(HttpMethod.Get, "/api/v1/audiobooks/" + asset);
            Assert.AreEqual(HttpStatusCode.NotFound, blocked.StatusCode);
        }

        [TestMethod]
        public async Task Cover_ComesFromThePictureBesideTheParts_ListedOnceADay_AndReadsLeaveTheStorageAlone()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage);
            var asset = await SaveAsync(host, storage, "de", null, [], [("Saga/CD 1/a.mp3", 100_000)]);
            var loose = await SaveAsync(host, storage, "en", null, [], [("b.mp3", 100_000)]);
            var book = Path.GetDirectoryName(Path.GetDirectoryName(Directory.EnumerateFiles(storage.Path, "a.mp3", SearchOption.AllDirectories).Single()))!;
            var library = Path.GetDirectoryName(book)!;

            // None of these is taken: no picture, a too large one, a link out of the library, and one in the library folder itself.
            File.WriteAllText(Path.Combine(book, "CD 1", "cover.png"), "not a picture");
            using (var large = File.Create(Path.Combine(book, "cover.jpg")))
            {
                large.Write(Png);
                large.SetLength(CoverClient.MaximumBytes + 1);
            }

            var outside = Path.Combine(storage.Path, "outside.png");
            File.WriteAllBytes(outside, [.. Png, 9]);
            File.CreateSymbolicLink(Path.Combine(book, "cover.webp"), outside);
            File.WriteAllBytes(Path.Combine(library, "cover.jpg"), Png);
            var picture = Path.Combine(book, "front.png");
            File.WriteAllBytes(picture, Png);

            var url = (await ReadAsync<AudiobookDetailV1>(host, "/api/v1/audiobooks/" + asset)).Audiobook.CoverUrl;
            using var cover = await host.SendAsync(HttpMethod.Get, url);
            Assert.AreEqual(HttpStatusCode.OK, cover.StatusCode, await cover.Content.ReadAsStringAsync());
            CollectionAssert.AreEqual(Png, await cover.Content.ReadAsByteArrayAsync());
            // It can change, so the browser keeps it only until it asks again.
            StringAssert.Contains(cover.Headers.CacheControl!.ToString(), "no-cache");
            using var revalidated = new HttpRequestMessage(HttpMethod.Get, url);
            revalidated.Headers.IfNoneMatch.Add(cover.Headers.ETag!);
            revalidated.Headers.Add("Cookie", string.Join("; ", host.Cookies.Select(cookie => cookie.Key + "=" + cookie.Value)));
            using var same = await host.Client.SendAsync(revalidated);
            Assert.AreEqual(HttpStatusCode.NotModified, same.StatusCode);
            using var none = await host.SendAsync(HttpMethod.Get, $"/api/v1/audiobooks/{loose}/cover");
            Assert.AreEqual(HttpStatusCode.NotFound, none.StatusCode);

            // Without the storage the reads answer, and within the day the cover does too.
            await ListenAsync(host, asset, 1, 5_000);
            var away = library + ".away";
            Directory.Move(library, away);
            Assert.AreEqual(url, (await ReadAsync<AudiobookDetailV1>(host, "/api/v1/audiobooks/" + asset)).Audiobook.CoverUrl);
            Assert.AreEqual(url, (await ReadAsync<BaseDataList<AudiobookV1>>(host, "/api/v1/works/10/audiobooks")).Single(item => item.MediaAssetId == asset).CoverUrl);
            Assert.AreEqual(url, (await ReadAsync<PageResult<ListeningContinueItemV1>>(host, "/api/v1/listening/continue")).Items.Single().CoverUrl);
            using var kept = await host.SendAsync(HttpMethod.Get, url);
            CollectionAssert.AreEqual(Png, await kept.Content.ReadAsByteArrayAsync());
            Directory.Move(away, library);

            // A changed picture: the folder is not listed again within the day.
            File.WriteAllBytes(picture, [.. Png, 1]);
            using var within = await host.SendAsync(HttpMethod.Get, url);
            CollectionAssert.AreEqual(Png, await within.Content.ReadAsByteArrayAsync());

            // After the day the last one is answered once more while the folder is looked at.
            host.Services.GetRequiredService<BesideCoverLooks>().LookTime = TimeSpan.Zero;
            var changed = Png;
            var tag = cover.Headers.ETag;
            for (var attempt = 0; attempt < 100 && changed.Length == Png.Length; attempt++)
            {
                await Task.Delay(50);
                using var next = await host.SendAsync(HttpMethod.Get, url);
                changed = await next.Content.ReadAsByteArrayAsync();
                tag = next.Headers.ETag;
            }

            CollectionAssert.AreEqual((byte[])[.. Png, 1], changed);
            Assert.AreNotEqual(cover.Headers.ETag, tag);
        }

        private static void WritePicture(string path, byte[] picture)
        {
            File.WriteAllBytes(path, new byte[2048]);
            using var file = TagLib.File.Create(path, TagLib.ReadStyle.None);
            file.GetTag(TagLib.TagTypes.Id3v2, true);
            file.Tag.Pictures = [new TagLib.Picture(new TagLib.ByteVector(picture))];
            file.Save();
        }

        internal static async Task<Host> CreateAsync(TemporaryDirectory storage, Images? images = null)
        {
            var host = await LibraryTests.CreateHostAsync(storage.Path,
                services: services => services.AddHttpClient<CoverClient>().ConfigurePrimaryHttpMessageHandler(() => images ?? new Images()));
            var mount = await LibraryTests.CreateMountAsync(host);
            await host.Fixture.RunSqlAsync($"""INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (10, {(int)MediaType.Book}, 'Example Book')""");
            await LibraryTests.CreateRootAsync(host, mount, "Books", MediaType.Book);
            return host;
        }

        // The recording of these files; a file named before keeps its row.
        internal static async Task<long> SaveAsync(Host host, TemporaryDirectory storage, string language, int? volume, AudiobookNarratorData[] narrators, (string Name, long? Duration)[] files)
        {
            var mount = (long)(await host.ScalarAsync("""SELECT min("Id") FROM "StorageMounts" """))!;
            var root = (long)(await host.ScalarAsync("""SELECT min("Id") FROM "LibraryRoots" """))!;
            var directory = Directory.CreateDirectory(Path.Combine(storage.Path, mount.ToString(), "Books")).FullName;
            var parts = new List<AudiobookPartData>();
            foreach (var (name, duration) in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(directory, name))!);
                File.WriteAllText(Path.Combine(directory, name), "audio");
                var id = (long?)await host.ScalarAsync($"""SELECT "Id" FROM "StoredFiles" WHERE "RelativePath" = '{name}'""")
                    ?? (long)(await host.ScalarAsync($"""
                        INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "DurationMs")
                        VALUES ({root}, '{name}', 5, now(), now(), {duration?.ToString() ?? "NULL"}) RETURNING "Id"
                        """))!;
                parts.Add(new AudiobookPartData(id, parts.Count + 1, "Title " + (parts.Count + 1)));
            }

            await using var sql = new SqlContext(host.Fixture.Database);
            await sql.BeginAsync(SqlAccessMode.ReadWrite);
            var asset = await new LogicContext(sql).SaveAudiobookAsync(new AudiobookData(10, volume, EditionFormat.Audiobook, language, null, null, null, null, narrators, parts), default);
            await sql.CommitAsync();
            return asset;
        }

        private static async Task<long> FilmAsync(Host host, TemporaryDirectory storage)
        {
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (20, {(int)MediaType.Movie}, 'Example Film');
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (920, 20);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (930, 20, 920);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (940, 20, 930, 1);
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId")
                SELECT min("Id"), 'film.mp4', 5, now(), now(), 940 FROM "LibraryRoots";
                """);
            return 940;
        }

        internal static async Task ListenAsync(Host host, long asset, int part, long position)
        {
            var plan = await ReadAsync<PlaybackPlanV1>(host, $"/api/v1/playback/assets/{asset}/sessions", HttpMethod.Post, new StartPlaybackDataV1(["mp3"], [], ["mp3"], partNumber: part));
            await SendAsync(host, HttpMethod.Put, "/api/v1/playback/sessions/" + plan.PlaybackSessionId, new UpdatePlaybackDataV1(position, null, false, false));
        }

        private static async Task<int> ContinueCountAsync(Host host) => (await ReadAsync<PageResult<ListeningContinueItemV1>>(host, "/api/v1/listening/continue")).Items.Count;

        private static async Task SendAsync(Host host, HttpMethod method, string path, object? body = null)
        {
            using var response = await host.SendAsync(method, path, body);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        private static async Task<T> ReadAsync<T>(Host host, string path, HttpMethod? method = null, object? body = null)
        {
            using var response = await host.SendAsync(method ?? HttpMethod.Get, path, body);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }

        internal sealed class Images : HttpMessageHandler
        {
            public int Requests { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Png) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } } });
            }
        }
    }
}
