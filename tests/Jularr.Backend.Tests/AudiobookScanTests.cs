using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.System.Operation.V1;
using Jularr.Integrations.Logic.Hardcover;
using Jularr.Integrations.Logic.OpenLibrary;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class AudiobookScanTests
    {
        // Every file with where it lies: work, format, edition name, volume and part.
        private const string Places = """
            SELECT string_agg(file."RelativePath" || '=' || coalesce(asset."WorkId" || '/' || coalesce(edition."EditionFormatId"::text, '-') || '/' || coalesce(edition."Name", '-') || '/'
                || coalesce(unit."Number"::integer::text, '-') || '/' || coalesce(file."PartNumber"::text, '-'), 'none'), ';' ORDER BY file."RelativePath")
            FROM "StoredFiles" AS file
            LEFT JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId"
            LEFT JOIN "WorkVersions" AS version ON version."Id" = asset."WorkVersionId"
            LEFT JOIN "WorkEditions" AS edition ON edition."Id" = version."WorkEditionId"
            LEFT JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId"
            """;

        [TestMethod]
        public async Task M4bBesideAnEbook_BecomesItsAudiobook_AndTheNextScanReadsNothing()
        {
            using var library = await Library.CreateAsync((10, "Night Train", "Example Author"));
            var audio = library.Tagged("Night Train/Night Train.m4b", "Night Train", "Example Author", narrators: "Anna");
            library.File("Night Train/Night Train.epub");
            await library.ScanAsync();

            Assert.AreEqual("Night Train/Night Train.epub=10/-/-/-/-;Night Train/Night Train.m4b=10/3/Anna/-/1", await library.PlacesAsync());
            Assert.AreEqual("Anna", await library.TextAsync("""SELECT person."Name" FROM "WorkPeople" AS credit JOIN "People" AS person ON person."Id" = credit."PersonId" WHERE credit."PersonRoleId" = 11"""));

            // An import of the e-book retires no audiobook, and the rename leaves it where it is.
            var ebook = (long)(await library.Host.ScalarAsync("""SELECT "MediaAssetId" FROM "StoredFiles" WHERE "RelativePath" LIKE '%.epub'"""))!;
            var replaced = await library.InTransactionAsync(ctx => ctx.ReadReplacedFilesAsync(new ReplacingAssetsData([ebook], true), default));
            Assert.AreEqual(0, replaced.Count);
            var patterns = await library.InTransactionAsync(ctx => ctx.ReadNamingPatternsAsync(default));
            var plan = LibraryRenameLogic.Plan(await library.InTransactionAsync(ctx => ctx.ReadLibraryRenameFilesAsync(null, default)), patterns);
            Assert.IsFalse(plan.Any(rename => rename.RelativePath.EndsWith(".m4b", StringComparison.Ordinal)));
            Assert.IsTrue(plan.Any(rename => rename.RelativePath.EndsWith(".epub", StringComparison.Ordinal)));

            // Other bytes of the same size and time: a scan that read the tags again would take the narrator away.
            var state = await library.StateAsync();
            var written = System.IO.File.GetLastWriteTimeUtc(audio);
            System.IO.File.WriteAllBytes(audio, new byte[new FileInfo(audio).Length]);
            System.IO.File.SetLastWriteTimeUtc(audio, written);
            await library.ScanAsync();
            Assert.AreEqual(state, await library.StateAsync());
        }

        [TestMethod]
        public async Task DiscFolders_AreOneAssetInOrder_AndALaterPartJoinsWithoutMovingThePlace()
        {
            using var library = await Library.CreateAsync((10, "Saga", null));
            library.Tagged("Saga/CD 2/01.mp3", "Saga", track: 1, disc: 2, narrators: "Anna");
            library.Tagged("Saga/CD 1/02.mp3", "Saga", track: 2, disc: 1, narrators: "Anna");
            library.Tagged("Saga/CD 1/01.mp3", "Saga", track: 1, disc: 1, narrators: "Anna");
            await library.ScanAsync();
            Assert.AreEqual("Saga/CD 1/01.mp3=10/3/Anna/-/1;Saga/CD 1/02.mp3=10/3/Anna/-/2;Saga/CD 2/01.mp3=10/3/Anna/-/3", await library.PlacesAsync());
            var asset = await library.Host.ScalarAsync("""SELECT "Id" FROM "MediaAssets" """);
            await library.ListenAsync(4000, 1);
            var place = await library.ProgressAsync();

            library.Tagged("Saga/CD 2/02.mp3", "Saga", track: 2, disc: 2, narrators: "Anna");
            await library.ScanAsync();
            Assert.AreEqual(asset, await library.Host.ScalarAsync("""SELECT "Id" FROM "MediaAssets" """));
            Assert.AreEqual(4L, await library.Host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "PartNumber" IS NOT NULL"""));
            Assert.AreEqual(place, await library.ProgressAsync());
        }

        [TestMethod]
        public async Task AudioPlay_Volumes_AndTwoRecordings_EachHaveTheirPlace()
        {
            using var library = await Library.CreateAsync((10, "Night Train", null), (11, "Saga", null));
            library.Tagged("Play/1.mp3", "Night Train", narrators: "Anna (Erzählerin); Ben (Kai)", genre: "Hörspiel", publisher: "Lichtspiel");
            library.Tagged("Read A/1.mp3", "Night Train", narrators: "Anna");
            library.Tagged("Read B/1.mp3", "Night Train", narrators: "Cleo");
            library.Tagged("Saga/Band 2/1.mp3", "Saga, Band 2", narrators: "Anna");
            await library.ScanAsync();

            Assert.AreEqual("Play/1.mp3=10/5/Lichtspiel/-/1;Read A/1.mp3=10/3/Anna/-/1;Read B/1.mp3=10/3/Cleo/-/1;Saga/Band 2/1.mp3=11/3/Anna/2/1", await library.PlacesAsync());
            Assert.AreEqual("Anna=Erzählerin,Ben=Kai", await library.TextAsync("""
                SELECT string_agg(person."Name" || '=' || credit."Credit", ',' ORDER BY credit."Position")
                FROM "WorkPeople" AS credit JOIN "People" AS person ON person."Id" = credit."PersonId" JOIN "WorkEditions" AS edition ON edition."Id" = credit."WorkEditionId"
                WHERE edition."EditionFormatId" = 5
                """));
        }

        [TestMethod]
        public async Task WrongAuthor_AndUnknownTitle_StayUnassigned_AndTheAuthorsLastNameIsEnough()
        {
            using var library = await Library.CreateAsync((10, "Night Train", "Jane Example"), (11, "Long Way", "Jane Example"));
            library.Tagged("One/1.mp3", "Night Train", "Someone Else");
            library.Tagged("Two/1.mp3", "Nowhere Known", "Jane Example");
            library.Tagged("Three/1.mp3", "Long Way", "Example, J.");
            await library.ScanAsync();

            Assert.AreEqual("One/1.mp3=none;Three/1.mp3=11/3/-/-/1;Two/1.mp3=none", await library.PlacesAsync());
        }

        [TestMethod]
        public async Task UnknownTitles_BeyondTheLookupBudget_AreTakenByFurtherScans_WhichEnd()
        {
            using var library = await Library.CreateAsync();
            library.Tagged("One/1.mp3", "Nowhere Known");
            library.Tagged("Two/1.mp3", "Never Heard");
            library.Tagged("Three/1.mp3", "Not Listed");
            const string queued = """SELECT count(*) FROM "Operations" WHERE "OperationTypeId" = 1 AND "OperationStatusTypeId" = 1 """;
            const string open = """SELECT count(*) FROM "StoredFiles" WHERE "TagsCheckedAt" IS NULL""";
            var budget = ExecuteLibraryScanV1.LookupBudget;
            ExecuteLibraryScanV1.LookupBudget = TimeSpan.Zero;
            try
            {
                // One title a scan; the scan that asks the last one starts no other.
                for (var left = 2L; left >= 0; left--)
                {
                    await library.ScanAsync();
                    Assert.AreEqual(left, await library.Host.ScalarAsync(open));
                    Assert.AreEqual(left > 0 ? 1L : 0L, await library.Host.ScalarAsync(queued));
                }

                await library.ScanAsync();
                Assert.AreEqual(0L, await library.Host.ScalarAsync(queued));
            }
            finally
            {
                ExecuteLibraryScanV1.LookupBudget = budget;
            }
        }

        // The same for books to read: folders never asked come first, and the scans end when every folder was asked once.
        [TestMethod]
        public async Task UnknownBookFolders_BeyondTheLookupBudget_AreTakenByFurtherScans_WhichEnd()
        {
            using var library = await Library.CreateAsync();
            library.File("Nowhere Known/Nowhere Known.epub");
            library.File("Never Heard/Never Heard.epub");
            library.File("Not Listed/Not Listed.epub");
            const string queued = """SELECT count(*) FROM "Operations" WHERE "OperationTypeId" = 1 AND "OperationStatusTypeId" = 1 """;
            const string open = """SELECT count(*) FROM "StoredFiles" WHERE "TagsCheckedAt" IS NULL""";
            var budget = ExecuteLibraryScanV1.LookupBudget;
            ExecuteLibraryScanV1.LookupBudget = TimeSpan.Zero;
            try
            {
                for (var left = 2L; left >= 0; left--)
                {
                    await library.ScanAsync();
                    Assert.AreEqual(left, await library.Host.ScalarAsync(open));
                    Assert.AreEqual(left > 0 ? 1L : 0L, await library.Host.ScalarAsync(queued));
                }

                await library.ScanAsync();
                Assert.AreEqual(0L, await library.Host.ScalarAsync(queued));
            }
            finally
            {
                ExecuteLibraryScanV1.LookupBudget = budget;
            }
        }

        // While the catalog is down nothing is answered: the folders stay open for the next regular scan, and no scan follows at once.
        [TestMethod]
        public async Task CatalogDown_BookFoldersStayOpen_AndNoScanFollows()
        {
            using var library = await Library.CreateAsync(catalogDown: true);
            library.File("Nowhere Known/Nowhere Known.epub");
            library.File("Never Heard/Never Heard.epub");
            await library.ScanAsync();
            Assert.AreEqual(2L, await library.Host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "TagsCheckedAt" IS NULL"""));
            Assert.AreEqual(0L, await library.Host.ScalarAsync("""SELECT count(*) FROM "Operations" WHERE "OperationTypeId" = 1 AND "OperationStatusTypeId" = 1 """));
        }

        [TestMethod]
        public async Task ChangedNarrator_MovesThePlace_KeepsTheNewerOne_AndRemovesTheEmptyEdition()
        {
            using var library = await Library.CreateAsync((10, "Night Train", null));
            var file = library.Tagged("Night Train/1.mp3", "Night Train", narrators: "Anna");
            await library.ScanAsync();
            await library.ListenAsync(4000, 2);

            library.Retag(file, "Night Train", "Bo");
            await library.ScanAsync();
            Assert.AreEqual("Night Train/1.mp3=10/3/Bo/-/1", await library.PlacesAsync());
            Assert.AreEqual("Bo 4000", await library.ProgressAsync());
            Assert.AreEqual(1L, await library.Host.ScalarAsync("""SELECT count(*) FROM "WorkEditions" """));
            Assert.AreEqual("Bo", await library.TextAsync("""SELECT string_agg("Name", ',') FROM "People" """));

            // Into an edition where the profile has a place already: the newer one stays.
            var other = library.Tagged("Other/1.mp3", "Night Train", narrators: "Cleo");
            await library.ScanAsync();
            await library.ListenAsync(9000, 1, "Cleo");
            library.Retag(other, "Night Train", "Bo");
            await library.ScanAsync();
            Assert.AreEqual("Bo 9000", await library.ProgressAsync());
        }

        [TestMethod]
        public async Task PlainEditionFiles_MoveIntoTheAudiobook_AndAHandPlacedOneKeepsItsWork()
        {
            using var library = await Library.CreateAsync((10, "Night Train", null), (11, "Picked By Hand", null));
            library.Tagged("Loose/1.mp3", "Night Train", narrators: "Anna");
            library.Tagged("Placed/1.mp3", "Night Train", narrators: "Bo");
            await library.AssignAsync("Loose/1.mp3", 10, false);
            await library.AssignAsync("Placed/1.mp3", 11, true);
            await library.ScanAsync();

            Assert.AreEqual("Loose/1.mp3=10/3/Anna/-/1;Placed/1.mp3=11/3/Bo/-/1", await library.PlacesAsync());
        }

        [TestMethod]
        public async Task MusicAndMovieScans_ReadNoAudiobookTags()
        {
            using var library = await Library.CreateAsync((10, "Night Train", null));
            foreach (var (folder, type, name) in new[] { ("Music", MediaType.Music, "Night Train/1.mp3"), ("Movies", MediaType.Movie, "Night Train/Night Train.mkv") })
            {
                library.File(name, folder);
                await LibraryTests.ScanAsync(library.Host, await LibraryTests.CreateRootAsync(library.Host, library.MountId, folder, type));
            }

            Assert.AreEqual(0L, await library.Host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "TagsCheckedAt" IS NOT NULL OR "PartNumber" IS NOT NULL"""));
        }

        [TestMethod]
        public void Authors_ContradictOnlyWhenBothAreKnownAndNoLastNameAgrees()
        {
            Assert.IsTrue(AudiobookIdentification.Contradicts("Someone Else", "Jane Example"));
            Assert.IsFalse(AudiobookIdentification.Contradicts("Example, Jane", "Jane Example"));
            Assert.IsFalse(AudiobookIdentification.Contradicts("Rene Exämple", "René Example"));
            Assert.IsFalse(AudiobookIdentification.Contradicts("Example Jane", "Jane Example"));
            Assert.IsFalse(AudiobookIdentification.Contradicts("Someone Else", null));
        }

        private sealed class DownCatalog : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));
        }

        internal sealed class Library : IDisposable
        {
            private readonly TemporaryDirectory _storage = new();
            private long _rootId;

            public Host Host { get; private set; } = null!;
            public long MountId { get; private set; }

            public static Task<Library> CreateAsync(params (long Id, string Title, string? Author)[] works) => CreateAsync(false, works);

            public static async Task<Library> CreateAsync(bool catalogDown, params (long Id, string Title, string? Author)[] works)
            {
                var library = new Library();
                library.Host = await LibraryTests.CreateHostAsync(library._storage.Path, services: services =>
                {
                    services.AddHttpClient<OpenLibraryClient>().ConfigurePrimaryHttpMessageHandler(() => catalogDown ? new DownCatalog() : new BookTests.FakeBookSources());
                    services.AddHttpClient<HardcoverClient>().ConfigurePrimaryHttpMessageHandler(() => catalogDown ? new DownCatalog() : new BookTests.FakeBookSources());
                });
                library.MountId = await LibraryTests.CreateMountAsync(library.Host);
                Directory.CreateDirectory(library.Folder("Books"));
                library._rootId = await LibraryTests.CreateRootAsync(library.Host, library.MountId, "Books", MediaType.Book);
                foreach (var (id, title, author) in works)
                {
                    await library.Host.Fixture.RunSqlAsync($"""INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES ({id}, 3, '{title}')""");
                    if (author is not null)
                    {
                        await library.Host.Fixture.RunSqlAsync($"""
                            WITH person AS (INSERT INTO "People" ("Name") VALUES ('{author}') RETURNING "Id")
                            INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") SELECT {id}, "Id", 7, 1 FROM person
                            """);
                    }
                }

                return library;
            }

            private string Folder(string folder) => Path.Combine(_storage.Path, MountId.ToString(CultureInfo.InvariantCulture), folder);

            public string File(string relativePath, string folder = "Books")
            {
                var path = Path.Combine(Folder(folder), relativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                System.IO.File.WriteAllBytes(path, new byte[2048]);
                return path;
            }

            public string Tagged(string relativePath, string album, string? author = null, uint track = 0, uint disc = 0, string? narrators = null, string? genre = null,
                string? publisher = null)
            {
                var path = File(relativePath);
                var isMp4 = path.EndsWith(".m4b", StringComparison.Ordinal);
                if (isMp4)
                {
                    System.IO.File.WriteAllBytes(path, [.. Box("ftyp", Encoding.ASCII.GetBytes("M4B \0\0\0\0M4B isom")), .. Box("moov", Box("mvhd", new byte[100])), .. Box("mdat", new byte[64])]);
                }

                using var file = TagLib.File.Create(path, TagLib.ReadStyle.None);
                var tag = file.GetTag(isMp4 ? TagLib.TagTypes.Apple : TagLib.TagTypes.Id3v2, true);
                tag.Album = album;
                tag.AlbumArtists = author is null ? [] : [author];
                tag.Track = track;
                tag.Disc = disc;
                tag.Genres = genre is null ? [] : [genre];
                if (tag is TagLib.Mpeg4.AppleTag apple && narrators is not null)
                {
                    apple.SetText("nrt", narrators);
                }
                else if (tag is TagLib.Id3v2.Tag id3)
                {
                    if (narrators is not null) TagLib.Id3v2.UserTextInformationFrame.Get(id3, "NARRATOR", true).Text = [narrators];
                    if (publisher is not null) id3.SetTextFrame("TPUB", publisher);
                }

                file.Save();
                return path;
            }

            // The same file with other tags, as a tagging tool rewrites it: the time changes.
            public void Retag(string path, string album, string narrators)
            {
                Tagged(Path.GetRelativePath(Folder("Books"), path).Replace('\\', '/'), album, narrators: narrators);
                System.IO.File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1 + narrators.Length));
            }

            public Task ScanAsync() => LibraryTests.ScanAsync(Host, _rootId);

            // A file the library holds already, on the plain edition of a work.
            public async Task AssignAsync(string relativePath, long workId, bool isProtected)
            {
                var written = new FileInfo(Path.Combine(Folder("Books"), relativePath));
                var id = (long)(await Host.ScalarAsync($"""
                    INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt") VALUES ({_rootId}, '{relativePath}', {written.Length}, now(), now()) RETURNING "Id"
                    """))!;
                await InTransactionAsync(ctx => ctx.AssignStoredFileAsync(new StoredFileAssignmentData(id, workId, null, null, null, null, null, isProtected), default));
            }

            // The first profile's place in the recording of this name (else in the only one), as old as the hours say.
            public Task ListenAsync(long positionMs, int hoursAgo, string? name = null) => Host.Fixture.RunSqlAsync($"""
                INSERT INTO "ListeningProgress" ("ProfileId", "WorkId", "WorkEditionId", "PositionMs", "UpdatedAt")
                SELECT (SELECT min("Id") FROM "Profiles"), "WorkId", "Id", {positionMs}, now() - interval '{hoursAgo} hours'
                FROM "WorkEditions" WHERE "Name" = coalesce({(name is null ? "NULL" : "'" + name + "'")}, "Name")
                """);

            public Task<string> PlacesAsync() => TextAsync(Places);

            public Task<string> ProgressAsync() => TextAsync("""
                SELECT string_agg(edition."Name" || ' ' || place."PositionMs", ',' ORDER BY edition."Name")
                FROM "ListeningProgress" AS place JOIN "WorkEditions" AS edition ON edition."Id" = place."WorkEditionId"
                """);

            public Task<string> StateAsync() => TextAsync("""
                SELECT string_agg(entry, ';' ORDER BY entry) FROM (
                    SELECT 'file ' || (to_jsonb(file) - 'LastSeenAt')::text AS entry FROM "StoredFiles" AS file
                    UNION ALL SELECT 'edition ' || row_to_json(edition)::text FROM "WorkEditions" AS edition
                    UNION ALL SELECT 'asset ' || row_to_json(asset)::text FROM "MediaAssets" AS asset
                    UNION ALL SELECT 'credit ' || row_to_json(credit)::text FROM "WorkPeople" AS credit
                ) AS rows
                """);

            public async Task<string> TextAsync(string statement) => (string)(await Host.ScalarAsync(statement))!;

            public async Task<T> InTransactionAsync<T>(Func<LogicContext, Task<T>> action)
            {
                await using var sql = new SqlContext(Host.Fixture.Database);
                await sql.BeginAsync(SqlAccessMode.ReadWrite);
                var result = await action(new LogicContext(sql));
                await sql.CommitAsync();
                return result;
            }

            public void Dispose()
            {
                Host.DisposeAsync().AsTask().GetAwaiter().GetResult();
                _storage.Dispose();
            }

            private static byte[] Box(string type, params byte[][] content)
            {
                var body = content.SelectMany(part => part).ToArray();
                var size = new byte[4];
                BinaryPrimitives.WriteInt32BigEndian(size, body.Length + 8);
                return [.. size, .. Encoding.ASCII.GetBytes(type), .. body];
            }
        }
    }
}
