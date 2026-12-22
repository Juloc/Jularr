using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Integrations.Data.Common;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class AudiobookTests
    {
        [TestMethod]
        public async Task ThreeFiles_BecomeOneAsset_SavingAgainChangesNothing_AndALaterPartJoins()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var files = await SeedAsync(host, "a/1.mp3", "a/2.mp3", "a/3.mp3", "a/4.mp3");
            var data = Data(files[..3], narrators: [new("Ann Lee", null), new("Bo Ray", "Kai")]);

            var asset = await SaveAsync(host, data);
            var state = await StateAsync(host);
            Assert.AreEqual("1:1:a,2:2:a,3:3:a", await TextAsync(host, $"""SELECT string_agg("Id" - {files[0] - 1} || ':' || "PartNumber" || ':' || left("PartTitle", 1), ',' ORDER BY "Id") FROM "StoredFiles" WHERE "MediaAssetId" = {asset}"""));
            Assert.AreEqual("3 de", await TextAsync(host, """SELECT "EditionFormatId" || ' ' || "LanguageCode" FROM "WorkEditions" """));
            Assert.AreEqual(asset, await SaveAsync(host, data));
            Assert.AreEqual(state, await StateAsync(host));

            // The fourth part joins the same asset.
            Assert.AreEqual(asset, await SaveAsync(host, Data(files, narrators: [new("Bo Ray", null)])));
            Assert.AreEqual(4L, await host.ScalarAsync($"""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" = {asset}"""));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "MediaAssets" """));
            // A narrator nobody credits any more goes.
            Assert.AreEqual("Bo Ray", await TextAsync(host, """SELECT string_agg("Name", ',') FROM "People" """));
        }

        [TestMethod]
        public async Task PlainEditionAssets_MoveIntoTheAudiobook_KeepingProtectionAndSessions_AndUnassigningClearsThePart()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var files = await SeedAsync(host, "a/1.mp3", "a/2.mp3", "a/3.mp3");
            foreach (var file in files)
            {
                await InTransactionAsync(host, ctx => ctx.AssignStoredFileAsync(new StoredFileAssignmentData(file, 10, null, null, null, null, null, file == files[1]), default));
            }

            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "PlaybackSessions" ("PublicId", "ProfileId", "MediaAssetId", "StoredFileId", "PlaybackModeTypeId")
                SELECT gen_random_uuid(), (SELECT min("Id") FROM "Profiles"), "MediaAssetId", "Id", 1 FROM "StoredFiles" WHERE "Id" = {files[2]}
                """);

            var asset = await SaveAsync(host, Data(files));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "MediaAssets" """));
            Assert.AreEqual(true, await host.ScalarAsync($"""SELECT "IsProtected" FROM "MediaAssets" WHERE "Id" = {asset}"""));
            Assert.AreEqual(asset, await host.ScalarAsync("""SELECT "MediaAssetId" FROM "PlaybackSessions" """));

            await InTransactionAsync(host, async ctx => { await ctx.UnassignStoredFileAsync(new StoredFileParameters(files[0]), default); return 0; });
            Assert.AreEqual(1L, await host.ScalarAsync($"""SELECT count(*) FROM "StoredFiles" WHERE "Id" = {files[0]} AND "PartNumber" IS NULL AND "PartTitle" IS NULL AND "MediaAssetId" IS NULL"""));
        }

        [TestMethod]
        public async Task LanguagesAndFormats_AreSeparate_AndOtherFilesAreRefused()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var files = await SeedAsync(host, "de.mp3", "en.mp3", "play.mp3", "film.mkv");
            var german = await SaveAsync(host, Data(files[..1]));
            var english = await SaveAsync(host, Data(files[1..2]) with { LanguageCode = "en" });
            var play = await SaveAsync(host, Data(files[2..3]) with { Format = EditionFormat.AudioPlay });
            Assert.AreEqual(3, new[] { german, english, play }.Distinct().Count());
            Assert.AreEqual(3L, await host.ScalarAsync("""SELECT count(*) FROM "WorkEditions" """));

            var video = await Assert.ThrowsExactlyAsync<DataValidationException>(() => SaveAsync(host, Data(files[3..])));
            Assert.AreEqual("invalid_file_type", video.Code);
            var movies = await LibraryTests.CreateRootAsync(host, await MountAsync(host), "Movies", MediaType.Movie);
            var other = await FileAsync(host, movies, "sound.mp3");
            var root = await Assert.ThrowsExactlyAsync<DataValidationException>(() => SaveAsync(host, Data([other])));
            Assert.AreEqual("invalid_file_type", root.Code);
        }

        [TestMethod]
        public async Task MetadataRefresh_KeepsTheNarratorsOfTheFiles_AndAddsNoneBesideThem()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var files = await SeedAsync(host, "1.mp3");
            // The catalog's author is there first: her person becomes the narrator too, and stays when the refresh replaces the author's row.
            var author = WorkPeopleLogic.Data(10, "tmdb", WorkPeopleLogic.Rows([new ProviderPerson(null, "Ann Lee", ProviderPerson.Author)]));
            await InTransactionAsync(host, async ctx => { await ctx.SaveWorkPeopleAsync(author, default); return 0; });
            await SaveAsync(host, Data(files, narrators: [new("Ann Lee", null)]));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "People" """));
            // An edition without audio is the catalog's to replace.
            await host.Fixture.RunSqlAsync("""INSERT INTO "WorkEditions" ("WorkId", "LanguageCode", "EditionFormatId") VALUES (10, 'en', 3)""");

            // The provider credits Ann as author and its own narrators for both editions.
            var rows = WorkPeopleLogic.Rows([new ProviderPerson(null, "Ann Lee", ProviderPerson.Author)])
                .Concat(WorkPeopleLogic.Rows([new ProviderPerson("p1", "Other Voice", nameof(PersonRole.Narrator))], editionLanguage: "de", editionFormat: EditionFormat.Audiobook))
                .Concat(WorkPeopleLogic.Rows([new ProviderPerson("p2", "English Voice", nameof(PersonRole.Narrator))], editionLanguage: "en", editionFormat: EditionFormat.Audiobook))
                .ToArray();
            for (var refresh = 0; refresh < 2; refresh++)
            {
                await InTransactionAsync(host, async ctx => { await ctx.SaveWorkPeopleAsync(WorkPeopleLogic.Data(10, "tmdb", rows), default); return 0; });
                Assert.AreEqual("de Ann Lee,en English Voice", await TextAsync(host, """
                    SELECT string_agg(edition."LanguageCode" || ' ' || person."Name", ',' ORDER BY edition."LanguageCode")
                    FROM "WorkPeople" AS credit JOIN "People" AS person ON person."Id" = credit."PersonId" JOIN "WorkEditions" AS edition ON edition."Id" = credit."WorkEditionId"
                    """));
            }
        }

        private static AudiobookData Data(long[] files, AudiobookNarratorData[]? narrators = null) =>
            new(10, null, EditionFormat.Audiobook, "de", null, null, null, null, narrators ?? [], files.Select((file, index) => new AudiobookPartData(file, index + 1, "a" + index)).ToArray());

        private static async Task<long[]> SeedAsync(Host host, params string[] paths)
        {
            await host.Fixture.RunSqlAsync("""INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (10, 3, 'Example Book')""");
            var root = await LibraryTests.CreateRootAsync(host, await MountAsync(host), "Books", MediaType.Book);
            var files = new List<long>();
            foreach (var path in paths)
            {
                files.Add(await FileAsync(host, root, path));
            }

            return [.. files];
        }

        private static async Task<long> MountAsync(Host host) =>
            await host.ScalarAsync("""SELECT min("Id") FROM "StorageMounts" """) is long id ? id : await LibraryTests.CreateMountAsync(host);

        private static async Task<long> FileAsync(Host host, long rootId, string path) => (long)(await host.ScalarAsync($"""
            INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt") VALUES ({rootId}, '{path}', 1, now(), now()) RETURNING "Id"
            """))!;

        private static Task<long> SaveAsync(Host host, AudiobookData data) => InTransactionAsync(host, ctx => ctx.SaveAudiobookAsync(data, default));

        private static async Task<T> InTransactionAsync<T>(Host host, Func<LogicContext, Task<T>> action)
        {
            await using var sql = new SqlContext(host.Fixture.Database);
            await sql.BeginAsync(SqlAccessMode.ReadWrite);
            var result = await action(new LogicContext(sql));
            await sql.CommitAsync();
            return result;
        }

        private static async Task<string> TextAsync(Host host, string statement) => (string)(await host.ScalarAsync(statement))!;

        // Every row a save writes, to see that saving again changes none.
        private static Task<string> StateAsync(Host host) => TextAsync(host, """
            SELECT string_agg(entry, ';' ORDER BY entry) FROM (
                SELECT 'file ' || row_to_json(file)::text AS entry FROM "StoredFiles" AS file
                UNION ALL SELECT 'edition ' || row_to_json(edition)::text FROM "WorkEditions" AS edition
                UNION ALL SELECT 'version ' || row_to_json(version)::text FROM "WorkVersions" AS version
                UNION ALL SELECT 'asset ' || row_to_json(asset)::text FROM "MediaAssets" AS asset
                UNION ALL SELECT 'credit ' || row_to_json(credit)::text FROM "WorkPeople" AS credit
                UNION ALL SELECT 'person ' || row_to_json(person)::text FROM "People" AS person
            ) AS rows
            """);
    }
}
