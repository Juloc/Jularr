using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Library;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    // An audiobook is not the e-book: it counts as something of the title, never as the wanted book (docs/plans/audiobooks.md).
    // Titles 10 to 15 with the targets 810 to 815: a book with only an audiobook, a book with both, a manga volume with only audio, a film, an album, a series.
    [TestClass]
    public sealed class AudiobookPresenceTests
    {
        [TestMethod]
        public async Task WantedState_Search_AndAdminList_CountNoAudioOfABook_AndFilmsAlbumsAndSeriesAsBefore()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage);

            await UseAsync(host, ctx => ctx.RefreshWantedStatesAsync(default));
            Assert.AreEqual("810:f,811:t,812:f,813:t,814:t,815:t",
                await host.ScalarAsync("""SELECT string_agg("WantedItemId" || ':' || left("HasMedia"::text, 1), ',' ORDER BY "WantedItemId") FROM "WantedItemStates" """));

            var due = await UseAsync(host, ctx => ctx.ReadDueWantedItemsAsync(new WantedDueData(DateTime.UtcNow, 100, true), default));
            CollectionAssert.AreEqual(new long[] { 810, 812 }, due.Select(item => item.WantedItemId).Order().ToArray());

            Assert.IsFalse((await UseAsync(host, ctx => ctx.ReadWantedTargetAsync(810, default))).HasMedia);
            Assert.IsTrue((await UseAsync(host, ctx => ctx.ReadWantedTargetAsync(811, default))).HasMedia);
            Assert.IsFalse((await UseAsync(host, ctx => ctx.ReadBookUnitStatesAsync(812, WorkUnitType.Volume, default))).Single().HasMedia);
            Assert.IsFalse((await UseAsync(host, ctx => ctx.ReadUnitStatesAsync(812, default))).Single().HasMedia);
            Assert.IsTrue((await UseAsync(host, ctx => ctx.ReadUnitStatesAsync(815, default))).Single().HasMedia);

            // The list reads the view; a status filter works the same facts out itself.
            const string Expected = "10:2,11:1,12:2,13:1,14:1,15:1";
            Assert.AreEqual(Expected, await host.ScalarAsync("""SELECT string_agg("Id" || ':' || "WorkListStatusId", ',' ORDER BY "Id") FROM "WorkListEntries" WHERE "Id" BETWEEN 10 AND 15"""));
            using var missing = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/works/summary");
            Assert.AreEqual(HttpStatusCode.OK, missing.StatusCode, await missing.Content.ReadAsStringAsync());
            var summary = await missing.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            Assert.AreEqual((4, 2), (summary.GetProperty("availableCount").GetInt32(), summary.GetProperty("missingCount").GetInt32()));
        }

        [TestMethod]
        public async Task BookLanguages_AndCutoff_IgnoreTheAudiobook()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage);

            // Both audiobooks and the e-book are German: only the e-book covers the language.
            Assert.AreEqual("810:de:f,811:de:t", await host.ScalarAsync("""
                SELECT string_agg("WantedItemId" || ':' || "Language" || ':' || left("IsCovered"::text, 1), ',' ORDER BY "WantedItemId") FROM "WantedBookLanguages" WHERE "WantedItemId" IN (810, 811)
                """));

            // Every file lies below its profile's cutoff; the audiobook of a book asks for no upgrade, an album's audio does.
            await host.Fixture.RunSqlAsync("""
                UPDATE "AcquisitionProfiles" SET "Definition" = "Definition" || '{"UpgradeAllowed":true,"QualityOrder":["EPUB","MOBI","MP3"],"UpgradeCutoffQuality":"EPUB","QualityGroups":[]}';
                UPDATE "StoredFiles" SET "QualityKey" = CASE WHEN "MediaAssetId" BETWEEN 1 AND 4 THEN 'MOBI' WHEN "MediaAssetId" = 6 THEN 'MP3' END;
                """);
            Assert.AreEqual("811,814", await host.ScalarAsync("""SELECT string_agg("WantedItemId"::text, ',' ORDER BY "WantedItemId") FROM (SELECT DISTINCT "WantedItemId" FROM "WantedUnitsBelowCutoff") AS below"""));
        }

        [TestMethod]
        public async Task Request_TheEbookOfABookWithOnlyAnAudiobook_IsPossible_WhileTheTitleStaysHere()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage);

            var work = await ReadAsync<WorkDetailsV1>(host, "/api/v1/works/10");
            Assert.AreEqual((true, 1), (work.IsRequestable, work.AvailableUnits));
            Assert.IsFalse((await ReadAsync<WorkDetailsV1>(host, "/api/v1/works/11")).IsRequestable);
            Assert.IsFalse((await ReadAsync<WorkDetailsV1>(host, "/api/v1/works/13")).IsRequestable);
            Assert.AreEqual((short)3, await host.ScalarAsync("""SELECT "MediaStateTypeId" FROM "ProfileWorkStates" WHERE "WorkId" = 10 LIMIT 1"""));

            // The e-book is opened first, though the audiobook is the older record.
            var availability = await ReadAsync<PageResult<WorkAvailabilityV1>>(host, "/api/v1/works/11/availability");
            CollectionAssert.AreEqual(new[] { MediaAssetType.Ebook, MediaAssetType.Audio }, availability.Items.Select(item => item.MediaAssetTypeId).ToArray());

            // The new request stays open for the audiobook's title and is fulfilled for the one with the e-book.
            var locale = (long)(await host.ScalarAsync("""SELECT "Id"::bigint FROM "UiLocales" WHERE "Locale" = 'de-DE'"""))!;
            foreach (var workId in new[] { 10, 11 })
            {
                using var created = await host.SendAsync(HttpMethod.Post, $"/api/v1/works/{workId}/requests", new CreateRequestDataV1(locale));
                Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            }

            foreach (var wantedItemId in new long[] { 810, 811 })
            {
                await UseAsync(host, async ctx =>
                {
                    await ctx.CompleteRequestsAsync(new WantedItemParameters(wantedItemId), default);
                    return true;
                });
            }

            Assert.AreEqual("10:f,11:t", await host.ScalarAsync("""SELECT string_agg("WorkId" || ':' || left(("AcquisitionRequestStatusTypeId" = 6)::text, 1), ',' ORDER BY "WorkId") FROM "AcquisitionRequests" """));
        }

        [TestMethod]
        public async Task DeletingAnAudiobook_LeavesTheVolumeMonitored()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateAsync(storage);
            var file = (long)(await host.ScalarAsync("""SELECT "Id" FROM "StoredFiles" WHERE "MediaAssetId" = 4"""))!;

            await UseAsync(host, async ctx =>
            {
                await ctx.ForgetDeletedFilesAsync(new DeletedFilesData($$"""[{"StoredFileId":{{file}}}]""", true), default);
                return true;
            });

            Assert.AreEqual(true, await host.ScalarAsync("""SELECT "IsMonitored" FROM "WorkUnits" WHERE "Id" = 1201"""));
            Assert.AreEqual(0L, await host.ScalarAsync("""SELECT count(*) FROM "MediaAssets" WHERE "Id" = 4"""));
        }

        private static async Task<Host> CreateAsync(TemporaryDirectory storage)
        {
            var host = await LibraryTests.CreateHostAsync(storage.Path);
            var mount = await LibraryTests.CreateMountAsync(host);
            var books = await LibraryTests.CreateRootAsync(host, mount, "Books", MediaType.Book);
            await LibraryTests.CreateRootAsync(host, mount, "Manga", MediaType.Book, MediaSubtype.Manga);
            await LibraryTests.CreateRootAsync(host, mount, "Movies", MediaType.Movie);
            await LibraryTests.CreateRootAsync(host, mount, "Series", MediaType.Series);
            await LibraryTests.CreateRootAsync(host, mount, "Music", MediaType.Music);

            // Assets: 1 audiobook of 10; 2 audiobook and 3 e-book of 11; 4 audio on the volume of 12; 5 film; 6 album; 7 episode.
            await host.Fixture.RunSqlAsync($"""
                UPDATE "StorageMounts" SET "IsReadOnly" = FALSE;
                INSERT INTO "UiLocales" ("Locale", "Name") VALUES ('de-DE', 'Deutsch') ON CONFLICT ("Locale") DO NOTHING;
                UPDATE "Profiles" SET "UiLocaleId" = (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'de-DE');
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle") VALUES
                    (10, {(int)MediaType.Book}, NULL, 'Example Heard'), (11, {(int)MediaType.Book}, NULL, 'Example Both'), (12, {(int)MediaType.Book}, {(int)MediaSubtype.Manga}, 'Example Manga'),
                    (13, {(int)MediaType.Movie}, NULL, 'Example Film'), (14, {(int)MediaType.Music}, NULL, 'Example Album'), (15, {(int)MediaType.Series}, NULL, 'Example Series');
                INSERT INTO "WorkUnits" ("Id", "WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "IsMonitored", "ReleasedOn") VALUES
                    (1201, 12, NULL, {(int)WorkUnitType.Volume}, 1, TRUE, '2020-01-01'), (1500, 15, NULL, {(int)WorkUnitType.Season}, 1, FALSE, NULL),
                    (1501, 15, 1500, {(int)WorkUnitType.Episode}, 1, TRUE, '2020-01-01');
                INSERT INTO "WantedItems" ("Id", "WorkId") SELECT 800 + n, n FROM generate_series(10, 15) AS n;
                INSERT INTO "WorkEditions" ("Id", "WorkId", "LanguageCode", "EditionFormatId") VALUES
                    (1, 10, 'de', 3), (2, 11, 'de', 3), (3, 11, 'de', 2), (4, 12, 'de', 3), (5, 13, NULL, NULL), (6, 14, NULL, NULL), (7, 15, NULL, NULL);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT "Id", "WorkId", "Id" FROM "WorkEditions" WHERE "Id" BETWEEN 1 AND 7;
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES
                    (1, 10, 1, NULL, 2), (2, 11, 2, NULL, 2), (3, 11, 3, NULL, 3), (4, 12, 4, 1201, 2), (5, 13, 5, NULL, 1), (6, 14, 6, NULL, 2), (7, 15, 7, 1501, 1);
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "ReleaseLanguages")
                SELECT {books}, name, 1, now(), asset, now(), ARRAY['de']::varchar[]
                FROM (VALUES ('heard.mp3', 1), ('both.mp3', 2), ('both.epub', 3), ('volume.mp3', 4), ('film.mkv', 5), ('track.mp3', 6), ('episode.mkv', 7)) AS files (name, asset);
                """);
            return host;
        }

        private static async Task<T> UseAsync<T>(Host host, Func<LogicContext, Task<T>> use)
        {
            await using var sql = new SqlContext(host.Services.GetRequiredService<SqlDatabase>().DataSource);
            await sql.BeginAsync(SqlAccessMode.ReadWrite);
            var result = await use(new LogicContext(sql));
            await sql.CommitAsync();
            return result;
        }

        private static async Task<T> ReadAsync<T>(Host host, string path)
        {
            using var response = await host.SendAsync(HttpMethod.Get, path);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }
    }
}
