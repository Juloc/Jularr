using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.System.Acquisition.V1;
using Jularr.Backend.Data.User.Listening.V1;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Service.System.Acquisition.V1;
using Jularr.Integrations.Data.Media;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class AudiobookImportTests
    {
        private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

        // The audio files of the library with their recording and part.
        private const string Parts = """
            SELECT coalesce(string_agg(file."RelativePath" || '=' || file."MediaAssetId" || '/' || file."PartNumber", ';' ORDER BY file."MediaAssetId", file."PartNumber"), '')
            FROM "StoredFiles" AS file
            WHERE file."RelativePath" ~ '\.(mp3|m4b)$' AND file."MissingSince" IS NULL
            """;

        [TestMethod]
        public async Task Download_WithDiscFolders_BecomesTheWishedAudiobook_PlaysAndStaysOneAfterTheScan()
        {
            using var storage = new TemporaryDirectory();
            var sources = new AudiobookWishTests.FakeSources();
            await using var host = await CreateAsync(storage, sources);
            var job = Path.Combine(storage.Path, "job");
            Mp3(Path.Combine(job, "CD 1", "01.mp3"), "Example Book", 1, 1);
            Mp3(Path.Combine(job, "CD 1", "02.mp3"), "Example Book", 1, 2);
            Mp3(Path.Combine(job, "CD 2", "01.mp3"), "Example Book", 2, 1);
            File.WriteAllBytes(Path.Combine(job, "cover.png"), Png);
            File.WriteAllBytes(Path.Combine(job, "Example Book.epub"), new byte[100]);
            await GrabAsync(host);
            sources.History = Completed("job");
            await RunAsync<MonitorDownloadsV1>(host);

            var library = Library(storage);
            var placed = Directory.GetFiles(library, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(library, path).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();
            CollectionAssert.AreEqual(new[] { "Example Author/Example Book/CD 1/01.mp3", "Example Author/Example Book/CD 1/02.mp3", "Example Author/Example Book/CD 2/01.mp3",
                "Example Author/Example Book/cover.png" }, placed);
            Assert.IsTrue(File.Exists(Path.Combine(job, "Example Book.epub")), "The e-book stays in the download.");

            var list = await ReadAsync<BaseDataList<AudiobookV1>>(host, "/api/v1/works/10/audiobooks");
            Assert.AreEqual(1, list.Count);
            Assert.AreEqual(3, list[0].PartCount);
            var asset = list[0].MediaAssetId;
            Assert.AreEqual(3L, await host.ScalarAsync("""SELECT count(*) FROM "ActivityEvents" WHERE "ActivityEventTypeId" = 3 AND "WorkId" = 10"""));
            var before = (string)(await host.ScalarAsync(Parts))!;
            Assert.AreEqual($"Example Author/Example Book/CD 1/01.mp3={asset}/1;Example Author/Example Book/CD 1/02.mp3={asset}/2;Example Author/Example Book/CD 2/01.mp3={asset}/3", before);
            Assert.AreEqual((short)6, await host.ScalarAsync("""SELECT "AcquisitionRequestStatusTypeId" FROM "AcquisitionRequests" """));

            using (var played = await host.SendAsync(HttpMethod.Post, $"/api/v1/playback/assets/{asset}/sessions", AudiobookPlaybackTests.Browser))
            {
                Assert.AreEqual(HttpStatusCode.OK, played.StatusCode, await played.Content.ReadAsStringAsync());
            }

            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "ListeningProgress" ("ProfileId", "WorkId", "WorkEditionId", "PositionMs", "UpdatedAt")
                SELECT (SELECT min("Id") FROM "Profiles"), "WorkId", "Id", 4000, now() FROM "WorkEditions" WHERE "EditionFormatId" = 3
                ON CONFLICT DO NOTHING
                """);
            await LibraryTests.ScanAsync(host, (long)(await host.ScalarAsync("""SELECT "Id" FROM "LibraryRoots" WHERE "MediaSubtypeId" IS NULL"""))!);

            Assert.AreEqual(before, await host.ScalarAsync(Parts));
            list = await ReadAsync<BaseDataList<AudiobookV1>>(host, "/api/v1/works/10/audiobooks");
            Assert.AreEqual((1, asset, 3), (list.Count, list[0].MediaAssetId, list[0].PartCount));
            Assert.IsNotNull(list[0].PositionMs);
        }

        [TestMethod]
        public async Task ASecondRelease_GoesIntoItsOwnFolder_AndAHandImportTakesOnlyWhatTheWishIs()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage, new AudiobookWishTests.FakeSources());
            using (var monitored = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/10/monitoring?bookWantTypeId=3"))
            {
                Assert.AreEqual(HttpStatusCode.OK, monitored.StatusCode, await monitored.Content.ReadAsStringAsync());
            }

            var mount = (long)(await host.ScalarAsync("""SELECT min("Id") FROM "StorageMounts" """))!;
            var audio = (long)(await host.ScalarAsync("""SELECT "Id"::bigint FROM "WantedItems" WHERE "IsAudiobook" """))!;
            var ebook = (long)(await host.ScalarAsync("""SELECT "Id"::bigint FROM "WantedItems" WHERE NOT "IsAudiobook" """))!;
            var incoming = Path.Combine(storage.Path, mount.ToString(), "incoming");

            using var work = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity/manual-import/" + audio);
            Assert.IsTrue((await work.Content.ReadFromJsonAsync<ManualImportWorkV1>())!.IsAudiobook);
            var wanted = await ReadAsync<BaseDataList<Data.Admin.Wanted.V1.WantedDetailsV1>>(host, $"/api/v1/admin/wanted/items?wantedItemIds={audio}&wantedItemIds={ebook}");
            CollectionAssert.AreEquivalent(new[] { true, false }, wanted.Select(item => item.IsAudiobook).ToArray());

            M4b(Path.Combine(incoming, "one", "Example Book.m4b"), "Example Book");
            File.WriteAllText(Path.Combine(incoming, "one", "Example Book.epub"), "book");
            Assert.AreEqual(HttpStatusCode.BadRequest, await ImportAsync(host, mount, "incoming/one", "Example Book.epub", audio));
            Assert.AreEqual(HttpStatusCode.BadRequest, await ImportAsync(host, mount, "incoming/one", "Example Book.m4b", ebook));
            Assert.AreEqual(HttpStatusCode.OK, await ImportAsync(host, mount, "incoming/one", "Example Book.m4b", audio));
            var first = (string)(await host.ScalarAsync(Parts))!;
            StringAssert.StartsWith(first, "Example Author/Example Book/Example Book.m4b=");

            M4b(Path.Combine(incoming, "two", "Example Book.m4b"), "Example Book");
            Assert.AreEqual(HttpStatusCode.OK, await ImportAsync(host, mount, "incoming/two", "Example Book.m4b", audio));
            var both = (string)(await host.ScalarAsync(Parts))!;
            StringAssert.StartsWith(both, first + ";Example Author/Example Book (2)/Example Book.m4b=");
            Assert.AreEqual(2L, await host.ScalarAsync("""SELECT count(*) FROM "MediaAssets" WHERE "MediaAssetTypeId" = 2"""));
        }

        [TestMethod]
        public async Task AnImportThatStopsHalfway_LeavesNoHalfAudiobook_AndCompletesLater()
        {
            using var storage = new TemporaryDirectory();
            var sources = new AudiobookWishTests.FakeSources();
            await using var host = await CreateAsync(storage, sources);
            var job = Path.Combine(storage.Path, "job");
            Mp3(Path.Combine(job, "CD 1", "01.mp3"), "Example Book", 1, 1);
            Mp3(Path.Combine(job, "CD 2", "01.mp3"), "Example Book", 2, 1);
            await GrabAsync(host);

            // A file where the second disc's folder should go: the second part cannot be written.
            var folder = Directory.CreateDirectory(Path.Combine(Library(storage), "Example Author", "Example Book")).FullName;
            File.WriteAllText(Path.Combine(folder, "CD 2"), "in the way");
            sources.History = Completed("job");
            await RunAsync<MonitorDownloadsV1>(host);

            Assert.AreEqual("", await host.ScalarAsync(Parts));
            Assert.AreEqual(0, Directory.GetFiles(folder, "*.mp3", SearchOption.AllDirectories).Length);
            Assert.AreEqual(0L, await host.ScalarAsync("""SELECT count(*) FROM "MediaAssets" """));
            Assert.IsTrue(File.Exists(Path.Combine(job, "CD 1", "01.mp3")));

            File.Delete(Path.Combine(folder, "CD 2"));
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "MediaAssets" """));
            Assert.AreEqual(2, Directory.GetFiles(folder, "*.mp3", SearchOption.AllDirectories).Length);
        }

        [TestMethod]
        public async Task ADownloadWithoutAudio_IsOfNoUse()
        {
            using var storage = new TemporaryDirectory();
            var sources = new AudiobookWishTests.FakeSources();
            await using var host = await CreateAsync(storage, sources);
            Directory.CreateDirectory(Path.Combine(storage.Path, "job"));
            File.WriteAllText(Path.Combine(storage.Path, "job", "Example Book.epub"), "book");
            await GrabAsync(host);
            sources.History = Completed("job");
            await RunAsync<MonitorDownloadsV1>(host);

            Assert.AreEqual("import_no_file", await host.ScalarAsync("""SELECT "ReasonKey" FROM "AcquisitionReleases" """));
            Assert.AreEqual(0L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" """));
        }

        [TestMethod]
        [DataRow(null, "Example Book", "Example Author", "Example Author/Example Book (2020)")]
        [DataRow("{Author}/{Title}", "It", "Smith", "Smith/It")]
        [DataRow("{Author}/{Title}", "Smith", "Smith", "Smith/Smith")]
        [DataRow("{Title}", "It", "Smith", "It")]
        [DataRow("{Author}/{Title}/Volume {Volume}/{Title}", "It", "Smith", "Smith/It/Volume")]
        [DataRow("{Author}/{Title}/Audio/{Title}", "It", "Smith", "Smith/It/Audio")]
        public void TheBooksFolder_IsNeverOneThatOtherBooksShare(string? pattern, string title, string author, string expected)
        {
            var patterns = pattern is null ? NamingPatternTests.DefaultSet : new NamingSet(new Dictionary<(MediaType, MediaSubtype?), string> { [(MediaType.Book, null)] = pattern });
            var known = new NamingValues(title, 2020, null, null, null, null, null, null, 1) { Author = author };

            var folder = ImportPlacementLogic.BookFolder(null, title, 2020, patterns, known);

            Assert.AreEqual(expected, folder);
        }

        [TestMethod]
        public void PartsWithoutTags_OrWithWrongTrackTags_KeepTheOrderOfTheirNames()
        {
            static string Order(params (string Path, int? Track)[] files)
            {
                var books = AudiobookFiles.Group([.. files.Select((file, index) => new AudiobookSourceFile(index + 1, "audiobook/" + file.Path,
                    file.Track is { } track ? new AudiobookTags("Example Book", null, null, track, null, false, [], null, null, null, null, null, null) : null, null, null))]);
                return books.Count + ":" + string.Join(',', books[0].Parts.Select(part => files[part.StoredFileId - 1].Path));
            }

            Assert.AreEqual("1:1.mp3,2.mp3,10.mp3", Order(("10.mp3", null), ("2.mp3", null), ("1.mp3", null)));
            Assert.AreEqual("1:01 - Opening.mp3,02 - Middle.mp3,03 - End.mp3", Order(("03 - End.mp3", null), ("01 - Opening.mp3", null), ("02 - Middle.mp3", null)));
            Assert.AreEqual("1:CD1/01.mp3,CD1/02.mp3,CD2/01.mp3", Order(("CD2/01.mp3", null), ("CD1/02.mp3", null), ("CD1/01.mp3", null)));
            Assert.AreEqual("1:01.mp3,02.mp3,03.mp3", Order(("03.mp3", 1), ("01.mp3", 1), ("02.mp3", 1)));
        }

        // The wish tests' host, with the book library's folder there.
        private static async Task<Host> CreateAsync(TemporaryDirectory storage, AudiobookWishTests.FakeSources sources)
        {
            var host = await AudiobookWishTests.CreateAsync(storage, sources);
            var mount = (long)(await host.ScalarAsync("""SELECT min("Id") FROM "StorageMounts" """))!;
            Directory.CreateDirectory(Path.Combine(storage.Path, mount.ToString(), "Books"));
            return host;
        }

        private static async Task GrabAsync(Host host)
        {
            var locale = (long)(await host.ScalarAsync("""SELECT "Id"::bigint FROM "UiLocales" WHERE "Locale" = 'de-DE'"""))!;
            using var requested = await host.SendAsync(HttpMethod.Post, "/api/v1/works/10/requests", new Data.User.Request.V1.CreateRequestDataV1(locale, bookWantTypeId: Data.Enums.Acquisition.BookWantType.Audiobook));
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "AcquisitionReleases" """));
        }

        private static string Completed(string folder) =>
            $$$"""{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"job","status":"Completed","storage":"/downloads/{{{folder}}}"}]}}""";

        private static string Library(TemporaryDirectory storage) => Directory.GetDirectories(storage.Path).Select(path => Path.Combine(path, "Books")).Single(Directory.Exists);

        private static async Task<HttpStatusCode> ImportAsync(Host host, long mount, string folder, string file, long wantedItemId)
        {
            using var response = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/manual-import/import",
                new RunManualImportDataV1(mount, folder, new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(file, true, null, null, wantedItemId)])));
            return response.StatusCode;
        }

        private static async Task RunAsync<TService>(Host host) where TService : Service.Core.SystemService<AcquisitionCycleParametersV1, NoData>
        {
            await using var scope = host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<TService>().ExecuteAsync<UpdateResult>(new AcquisitionCycleParametersV1(), default);
        }

        private static async Task<T> ReadAsync<T>(Host host, string path)
        {
            using var response = await host.SendAsync(HttpMethod.Get, path);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }

        private static void Mp3(string path, string album, uint disc, uint track)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[2048]);
            using var file = TagLib.File.Create(path, TagLib.ReadStyle.None);
            var tag = file.GetTag(TagLib.TagTypes.Id3v2, true);
            tag.Album = album;
            tag.Disc = disc;
            tag.Track = track;
            file.Save();
        }

        private static void M4b(string path, string album)
        {
            static byte[] Box(string type, params byte[][] content)
            {
                var body = content.SelectMany(part => part).ToArray();
                var size = new byte[4];
                BinaryPrimitives.WriteInt32BigEndian(size, body.Length + 8);
                return [.. size, .. Encoding.ASCII.GetBytes(type), .. body];
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, [.. Box("ftyp", Encoding.ASCII.GetBytes("M4B \0\0\0\0M4B isom")), .. Box("moov", Box("mvhd", new byte[100])), .. Box("mdat", new byte[64])]);
            using var file = TagLib.File.Create(path, TagLib.ReadStyle.None);
            file.GetTag(TagLib.TagTypes.Apple, true).Album = album;
            file.Save();
        }
    }
}
