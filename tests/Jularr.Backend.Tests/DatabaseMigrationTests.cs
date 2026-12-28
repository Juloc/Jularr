using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Network;
using Jularr.Backend.Logic.Worker;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Tests.Infrastructure;
using Jularr.Frontend.Framework;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Jularr.Backend.Tests.DatabaseBaselineTests;

namespace Jularr.Backend.Tests
{
    // The migration mechanism after the release freeze: explicit baseline-only test fixtures use probe migrations,
    // and a script stands in for pg_dump so the backup-first rule is tested without the PostgreSQL client.
    [TestClass]
    public sealed class DatabaseMigrationTests
    {
        private const string AddColumnAndTable =
            """
            ALTER TABLE "Works" ADD COLUMN "UpgradeNote" text NOT NULL DEFAULT 'migrated';
            CREATE TABLE "UpgradeNotes" ("Id" bigint PRIMARY KEY, "WorkId" bigint NOT NULL REFERENCES "Works" ("Id"));
            """;

        // Writes the custom-format signature to the --file target, or fails like a broken pg_dump.
        internal static string FakeDump(string folder, bool succeeds)
        {
            if (OperatingSystem.IsWindows())
            {
                var cmd = Path.Combine(folder, "fake-pg-dump.cmd");
                File.WriteAllText(cmd, succeeds
                    ? "@echo off\r\n:loop\r\nif \"%~1\"==\"\" exit /b 1\r\nif \"%~1\"==\"--file\" goto found\r\nshift\r\ngoto loop\r\n:found\r\n<nul set /p \"=PGDMP\" > \"%~2\"\r\nexit /b 0\r\n"
                    : "@echo off\r\necho pg_dump: error: simulated failure 1>&2\r\nexit /b 1\r\n");
                return cmd;
            }

            var script = Path.Combine(folder, "fake-pg-dump.sh");
            File.WriteAllText(script, succeeds
                ? "#!/bin/sh\nfor a in \"$@\"; do case \"$a\" in --file=*) printf 'PGDMP' > \"${a#--file=}\";; esac; done\n"
                : "#!/bin/sh\necho 'pg_dump: error: simulated failure' >&2\nexit 1\n");
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return script;
        }

        private static BackupOptions Backup(string folder, out string backups)
        {
            backups = Directory.CreateDirectory(Path.Combine(folder, "backups")).FullName;
            var keys = Directory.CreateDirectory(Path.Combine(folder, "keys")).FullName;
            File.WriteAllText(Path.Combine(keys, "key-1.xml"), "<key/>");
            return new BackupOptions { Path = backups, KeyDirectory = keys };
        }

        private static Task InsertWorkAsync(string cs) => ExecuteAsync(cs,
            """
            INSERT INTO "Accounts" ("Id", "Username", "Email", "DisplayName", "AccountRoleTypeId") VALUES (41, 'migrate_owner', 'migrate@example.test', 'Migrate Owner', 1);
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (501, 1, 'Kept Film');
            """);

        [TestMethod]
        public async Task DownloadStages_UpgradeKeepsUnresolvedImportsAndSourceWaitsSeparate()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(DownloadStages_UpgradeKeepsUnresolvedImportsAndSourceWaitsSeparate));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 53).ToArray()).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, """
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (901, 1, 'Kept download');
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (901, 901);
                INSERT INTO "AcquisitionReleases" ("Id", "WantedItemId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId")
                VALUES (901, 901, 'kept-901', 'Kept 901', 1), (902, 901, 'kept-902', 'Kept 902', 1), (903, 901, 'kept-903', 'Kept 903', 1);
                INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AttentionKey", "AttentionProposal", "DownloadStateTypeId", "RemainingBytes")
                VALUES (901, 2, 2, 901, 'import_ambiguous_title', '{"Source":{"LocalRoot":"/test","Directory":""}}', 2, 100),
                    (902, 2, 2, 902, 'source_manual_link', NULL, NULL, NULL), (903, 2, 1, 903, NULL, NULL, 1, NULL);
                """);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);
            Assert.AreEqual((short)5, await ScalarAsync(cs, """SELECT "DownloadStateTypeId" FROM "Operations" WHERE "Id" = 901"""));
            Assert.AreEqual((short)2, await ScalarAsync(cs, """SELECT "OperationStatusTypeId" FROM "Operations" WHERE "Id" = 901"""));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT "RemainingBytes" FROM "Operations" WHERE "Id" = 901"""));
            Assert.AreEqual(DBNull.Value, await ScalarAsync(cs, """SELECT "DownloadStateTypeId" FROM "Operations" WHERE "Id" = 902"""));
            Assert.AreEqual((short)1, await ScalarAsync(cs, """SELECT "DownloadStateTypeId" FROM "Operations" WHERE "Id" = 903"""));
            Assert.AreEqual(3L, await ScalarAsync(cs, """SELECT count(*) FROM "Operations";"""));
            await ExecuteAsync(cs, """UPDATE "Operations" SET "DownloadStateTypeId" = 8, "AttentionKey" = NULL, "AttentionProposal" = NULL WHERE "Id" = 901""");
            Assert.AreEqual((short)5, await ScalarAsync(cs, """SELECT "ActivityFilterTypeId" FROM "OperationQueueStates" WHERE "OperationId" = 901"""));
            Assert.AreEqual(DatabaseBaseline.CurrentVersion, await ScalarAsync(cs, """SELECT max("Version") FROM "DatabaseSchemaVersions";"""));
        }

        [TestMethod]
        public async Task QbittorrentLogin_UpgradeKeepsConnectionsAndAllowsItsUserNameAndPassword()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(QbittorrentLogin_UpgradeKeepsConnectionsAndAllowsItsUserNameAndPassword));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 95).ToArray()).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, """
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl", "ProtectedApiKey", "Username", "ProtectedPassword")
                VALUES (901, 'Subtitles', 7, 'https://subtitles.example.test', '\x01'::bytea, 'test-user', '\x02'::bytea);
                """);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "AcquisitionConnections" WHERE "Id" = 901 AND "Username" = 'test-user' AND "ProtectedPassword" = '\x02'::bytea"""));
            await ExecuteAsync(cs, """
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl", "Username", "ProtectedPassword")
                VALUES (902, 'qBit', 9, 'https://qbit.example.test', 'test-user', '\x03'::bytea);
                """);
            await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """UPDATE "AcquisitionConnections" SET "AcquisitionConnectionTypeId" = 1 WHERE "Id" = 902"""));
            Assert.AreEqual(DatabaseBaseline.CurrentVersion, await ScalarAsync(cs, """SELECT max("Version") FROM "DatabaseSchemaVersions";"""));
        }

        [TestMethod]
        public async Task WorkCatalogColumns_UpgradeKeepsWorksMarksThemDetailedAndAddsDefaults()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(WorkCatalogColumns_UpgradeKeepsWorksMarksThemDetailedAndAddsDefaults));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 19).ToArray()).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);
            // Existing Works count as detailed and just opened, so neither the cleanup nor the metadata fill takes them up at once.
            Assert.AreEqual(1L, await ScalarAsync(cs, """
                SELECT count(*) FROM "Works" WHERE "Id" = 501 AND "CanonicalTitle" = 'Kept Film' AND "DetailedAt" IS NOT NULL AND "ViewedAt" IS NOT NULL
                    AND NOT "DetailedAt" < "ViewedAt" - interval '1 day' AND "MetadataTriedAt" IS NULL
                """));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "Works" WHERE "Id" = 501 AND "IsAdult" = FALSE AND "CatalogNamespace" IS NULL AND "FetchedAt" IS NULL AND "OriginalTitle" IS NULL AND "Overview" IS NULL AND "Creator" IS NULL AND "ImageUrl" IS NULL AND "BackdropUrl" IS NULL AND "Popularity" IS NULL AND "Rating" IS NULL AND "Votes" IS NULL AND "TrendingRank" IS NULL"""));
            await ExecuteAsync(cs, """UPDATE "Works" SET "OriginalTitle" = 'Gehaltener Film' WHERE "Id" = 501""");
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "Works" WHERE "Id" = 501 AND "SearchText" @@ to_tsquery('simple', 'gehaltener') AND "SearchText" @@ to_tsquery('simple', 'kept')"""));
            Assert.AreEqual((short)14, await ScalarAsync(cs, """SELECT "CatalogDetailKeepDays" FROM "InstanceSettings" WHERE "Id" = 1"""));
            Assert.AreEqual(19, await ScalarAsync(cs, """SELECT "Version" FROM "DatabaseSchemaVersions" WHERE "Name" = '0019_work_catalog_columns'"""));
            Assert.AreEqual(DatabaseBaseline.CurrentVersion, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\""));
        }

        [TestMethod]
        [DataRow(true, true)]
        [DataRow(true, false)]
        [DataRow(false, false)]
        public async Task CachingModule_UpgradeKeepsTheModuleStates_AndDropsTheChoicesOfEachCatalog(bool caching, bool fullCatalog)
        {
            // The Caching module (DiscoverCache) and its sub-option LocalDiscovery decide for the whole instance; both keep their state.
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(CachingModule_UpgradeKeepsTheModuleStates_AndDropsTheChoicesOfEachCatalog) + caching + fullCatalog);
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 22).ToArray()).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, $"""
                UPDATE "ExternalWorkSyncs" SET "IsEnabled" = "Namespace" = 'tmdb_movie', "DetailsTrending" = TRUE, "CacheTier" = 3, "RequestsPerMinute" = 30;
                UPDATE "InstanceModules" SET "IsEnabled" = {(caching ? "TRUE" : "FALSE")} WHERE "Key" = 'DiscoverCache';
                UPDATE "InstanceModules" SET "IsEnabled" = {(fullCatalog ? "TRUE" : "FALSE")} WHERE "Key" = 'LocalDiscovery';
                INSERT INTO "ExternalWorkSyncWindows" ("Namespace", "StartsAt", "EndsAt") VALUES ('anilist', '02:00', '06:00');
                """);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            Assert.AreEqual((caching ? "true" : "false") + ":" + (fullCatalog ? "true" : "false"), await ScalarAsync(cs,
                """SELECT string_agg("IsEnabled"::text, ':' ORDER BY "Key") FROM "InstanceModules" WHERE "Key" IN ('DiscoverCache', 'LocalDiscovery')"""));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "InstanceModuleDependencies" WHERE "ModuleKey" = 'LocalDiscovery' AND "RequiredKey" = 'DiscoverCache'"""),
                "The full catalog stays a sub-option of the Caching module.");
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM information_schema.columns WHERE table_name = 'ExternalWorkSyncs' AND column_name IN ('IsEnabled', 'DetailsTrending', 'CacheTier')"""));
            Assert.AreEqual("anilist:30,tmdb_movie:30,tvdb:120", await ScalarAsync(cs, """SELECT string_agg("Namespace" || ':' || "RequestsPerMinute", ',' ORDER BY "Namespace") FROM "ExternalWorkSyncs" """),
                "Each catalog keeps its pace; the TMDB series catalog went with 0023, TheTVDB's card came with 0024.");
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "ExternalWorkSyncWindows" WHERE "Namespace" = 'anilist'"""), "The Owner's windows stay.");
            Assert.AreEqual("false:14", await ScalarAsync(cs, """SELECT "DetailsDiscoverAhead" || ':' || "CatalogDetailKeepDays" FROM "InstanceSettings" WHERE "Id" = 1"""));
            Assert.AreEqual(22, await ScalarAsync(cs, """SELECT "Version" FROM "DatabaseSchemaVersions" WHERE "Name" = '0022_catalog_cache_tiers'"""));
            Assert.AreEqual(DatabaseBaseline.CurrentVersion, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\""));
        }

        [TestMethod]
        public async Task SeriesFromTvdb_UpgradeDropsTheTmdbSeriesCatalog_DeletesItsCatalogTitles_AndMakesLibrarySeriesDue()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(SeriesFromTvdb_UpgradeDropsTheTmdbSeriesCatalog_DeletesItsCatalogTitles_AndMakesLibrarySeriesDue));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 23).ToArray()).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            await ExecuteAsync(cs,
                """
                INSERT INTO "ExternalWorkSyncWindows" ("Namespace", "StartsAt", "EndsAt") VALUES ('tmdb_tv', '02:00', '06:00'), ('tmdb_movie', '02:00', '06:00');
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "CatalogNamespace", "DetailedAt") VALUES
                    (601, 2, 'Catalog Series', 'tmdb_tv', NULL), (602, 2, 'Opened Series', 'tmdb_tv', now()), (603, 2, 'Library Series', 'tmdb_tv', now()),
                    (604, 2, 'Plex Series', NULL, now()), (605, 1, 'Catalog Film', 'tmdb_movie', NULL), (606, 2, 'Series Nobody Holds', NULL, now());
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES
                    (601, 'tmdb_tv', '1'), (602, 'tmdb_tv', '2'), (603, 'tmdb_tv', '3'), (604, 'plex', '4'), (605, 'tmdb_movie', '5'), (606, 'tmdb_tv', '6');
                INSERT INTO "WorkTitles" ("WorkId", "Title", "IsManual") VALUES (603, 'Meine Serie', TRUE);
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "CatalogNamespace", "DetailedAt") VALUES
                    (607, 2, 'Related Series', 'tmdb_tv', NULL), (608, 2, 'TheTVDB Series', 'tmdb_tv', NULL), (609, 2, 'Library TheTVDB Series', NULL, now()), (610, 2, 'Anime', 'anilist', NULL);
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (607, 'tmdb_tv', '7'), (608, 'tvdb', '8'), (609, 'tvdb', '9'), (610, 'tvdb', '10');
                INSERT INTO "WorkRelations" ("WorkId", "RelatedWorkId", "WorkRelationTypeId", "SourceKey") VALUES (604, 607, 1, 'tmdb');
                INSERT INTO "ExternalWorkFeeds" ("Id", "Key", "Namespace", "MediaTypeId", "DiscoverFeedTypeId", "Page", "RefreshedAt", "RetryAfter")
                VALUES (70, 'tmdb_tv:trending', 'tmdb_tv', 2, 1, 1, now(), now() + interval '6 hours');
                INSERT INTO "ExternalWorkFeedItems" ("FeedId", "Position", "WorkId") VALUES (70, 1, 601), (70, 2, 603);
                """);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            Assert.AreEqual("anilist,tmdb_movie,tvdb", await ScalarAsync(cs, """SELECT string_agg("Namespace", ',' ORDER BY "Namespace") FROM "ExternalWorkSyncs" """));
            Assert.AreEqual("tmdb_movie", await ScalarAsync(cs, """SELECT string_agg("Namespace", ',') FROM "ExternalWorkSyncWindows" """));
            CollectionAssert.AreEqual(new long[] { 501, 603, 604, 605, 606, 607, 608, 609, 610 }, (long[])(await ScalarAsync(cs, """SELECT array_agg("Id" ORDER BY "Id") FROM "Works" """))!,
                "Catalog series of TMDB go, opened or not; a series in the library, one not from that catalog, a relation target of a library series, TheTVDB's series and the films stay.");
            Assert.AreEqual("603:false,604:false,606:true,607:false,608:false,609:true,610:false", await ScalarAsync(cs,
                """SELECT string_agg("Id" || ':' || ("DetailedAt" IS NOT NULL)::text, ',' ORDER BY "Id") FROM "Works" WHERE "MediaTypeId" = 2"""),
                "Library series wait for their details from TheTVDB.");
            Assert.AreEqual("603:tmdb_tv,604:,606:,607:tmdb_tv,608:tvdb,609:tvdb,610:anilist", await ScalarAsync(cs,
                """SELECT string_agg("Id" || ':' || coalesce("CatalogNamespace", ''), ',' ORDER BY "Id") FROM "Works" WHERE "MediaTypeId" = 2"""),
                "A series with a TheTVDB id is TheTVDB's catalog title; AniList's anime keep theirs.");
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "ExternalWorkFeedItems" WHERE "FeedId" = 70 AND "WorkId" = 603"""));
            Assert.AreEqual(true, await ScalarAsync(cs, """SELECT "RetryAfter" <= now() FROM "ExternalWorkFeeds" WHERE "Id" = 70"""), "The series list is renewed soon.");
            await ExecuteAsync(cs, """
                INSERT INTO "People" ("Id", "Name") VALUES (900, 'Bryan Cranston');
                INSERT INTO "PersonExternalIdentities" ("PersonId", "Namespace", "Value") VALUES (900, 'tvdb', '300'), (900, 'imdb', 'nm0186505');
                """);
            Assert.AreEqual(23, await ScalarAsync(cs, """SELECT "Version" FROM "DatabaseSchemaVersions" WHERE "Name" = '0023_series_from_tvdb'"""));
            Assert.AreEqual(DatabaseBaseline.CurrentVersion, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\""));
        }

        [TestMethod]
        public async Task AnimeMappings_UpgradeAddsTheEmptyMappingsTheirSource_AndTheTvdbCatalogCard()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(AnimeMappings_UpgradeAddsTheEmptyMappingsTheirSource_AndTheTvdbCatalogCard));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 24).ToArray()).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            await ExecuteAsync(cs, """UPDATE "ExternalWorkSyncs" SET "RequestsPerMinute" = 30, "PausesWhileUsed" = TRUE WHERE "Namespace" = 'tmdb_movie'""");
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            // The other catalogs keep the Owner's choices; TheTVDB's card has TMDB's pace and no full sync state.
            Assert.AreEqual("anilist:20:true,tmdb_movie:30:true,tvdb:120:false", await ScalarAsync(cs,
                """SELECT string_agg("Namespace" || ':' || "RequestsPerMinute" || ':' || "PausesWhileUsed", ',' ORDER BY "Namespace") FROM "ExternalWorkSyncs" """));
            Assert.AreEqual(true, await ScalarAsync(cs, """SELECT "ListedOn" IS NULL AND "Cursor" IS NULL AND "CompletedAt" IS NULL FROM "ExternalWorkSyncs" WHERE "Namespace" = 'tvdb'"""));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "AnimeMappings" """));
            Assert.AreEqual(true, await ScalarAsync(cs, """SELECT "ETag" IS NULL AND "LoadedAt" IS NULL FROM "AnimeMappingSources" """));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "Works" WHERE "Id" = 501"""));

            // A row per entry and season, ranges within themselves; one source row only.
            await ExecuteAsync(cs, """INSERT INTO "AnimeMappings" ("AniListId", "TvdbId", "SeasonNumber", "AniListEpisode", "FirstEpisode", "LastEpisode") VALUES (104578, 267440, 3, 1, 13, 22), (21, 81797, 23, 1156, 1, NULL)""");
            await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """INSERT INTO "AnimeMappings" ("AniListId", "TvdbId", "SeasonNumber", "AniListEpisode", "FirstEpisode", "LastEpisode") VALUES (1, 1, 1, 1, 5, 4)"""));
            await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """INSERT INTO "AnimeMappingSources" ("Id") VALUES (FALSE)"""));
            Assert.AreEqual(24, await ScalarAsync(cs, """SELECT "Version" FROM "DatabaseSchemaVersions" WHERE "Name" = '0024_anime_mappings_tvdb_budget'"""));
            Assert.AreEqual(DatabaseBaseline.CurrentVersion, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\""));
        }

        [TestMethod]
        public async Task BookVolumeSizes_UpgradeAddsTheLimitsPerVolumeOfTheBookKinds()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(BookVolumeSizes_UpgradeAddsTheLimitsPerVolumeOfTheBookKinds));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 25).ToArray()).StartAsync(CancellationToken.None);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            Assert.AreEqual("Ebook:0-150,Illustrated:0-300,Manga:0-700", await ScalarAsync(cs,
                """SELECT string_agg("Quality" || ':' || "MinimumMbPerMinute"::integer || '-' || "MaximumMbPerMinute"::integer, ',' ORDER BY "Quality") FROM "QualityDefinitions" WHERE "MediaTypeId" = 3"""));
            Assert.AreEqual(25, await ScalarAsync(cs, """SELECT "Version" FROM "DatabaseSchemaVersions" WHERE "Name" = '0025_book_volume_sizes'"""));
        }

        [TestMethod]
        public async Task Migration_GivesAnAlbumAnEditionToFollow_AndKeepsItsFacts()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(Migration_GivesAnAlbumAnEditionToFollow_AndKeepsItsFacts));
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 102).ToArray()).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, """
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (501, 6, 'Example Album');
                INSERT INTO "MusicAlbums" ("WorkId", "AlbumKindId") VALUES (501, 1);
                """);

            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, options, tools, migrations: DatabaseBaseline.Migrations.ToArray()).StartAsync(CancellationToken.None);

            Assert.AreEqual("1:-", await ScalarAsync(cs, """SELECT "AlbumKindId" || ':' || coalesce("ReleaseId", '-') FROM "MusicAlbums" WHERE "WorkId" = 501"""));
            await ExecuteAsync(cs, """UPDATE "MusicAlbums" SET "ReleaseId" = 'aaaaaaaa-0000-0000-0000-000000000001'""");
            await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """UPDATE "MusicAlbums" SET "ReleaseId" = 'not-an-id'"""));
        }

        [TestMethod]
        public async Task Migration_KeepsEveryWish_AsTheEbook_AndTakesTheAudiobookBeside()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(Migration_KeepsEveryWish_AsTheEbook_AndTakesTheAudiobookBeside));
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 100).ToArray()).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, """
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (501, 3, 'Example Book'), (502, 1, 'Example Film');
                INSERT INTO "WantedItems" ("Id", "WorkId", "IsPaused") VALUES (1, 501, TRUE), (2, 502, FALSE);
                """);

            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, options, tools, migrations: DatabaseBaseline.Migrations.ToArray()).StartAsync(CancellationToken.None);

            Assert.AreEqual("1:501:t:f,2:502:f:f", await ScalarAsync(cs, """
                SELECT string_agg("Id" || ':' || "WorkId" || ':' || left("IsPaused"::text, 1) || ':' || left("IsAudiobook"::text, 1), ',' ORDER BY "Id") FROM "WantedItems"
                """));
            await ExecuteAsync(cs, """INSERT INTO "WantedItems" ("Id", "WorkId", "IsAudiobook") VALUES (3, 501, TRUE)""");
            await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """INSERT INTO "WantedItems" ("Id", "WorkId", "IsAudiobook") VALUES (4, 501, TRUE)"""));
        }

        [TestMethod]
        public async Task ReleaseGroups_UpgradeAddsTheEmptyListWithOneNamePerMediaTypeInAnyCase()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(ReleaseGroups_UpgradeAddsTheEmptyListWithOneNamePerMediaTypeInAnyCase));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 27).ToArray()).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            await new DatabaseBaseline(cs, options, tools, migrations: [.. DatabaseBaseline.Migrations.Where(migration => migration.Version <= 28)]).StartAsync(CancellationToken.None);

            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "ReleaseGroups" """));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "Works" WHERE "Id" = 501"""));

            // A name is kept once per media type in any case, trimmed; a rating is Good, Bad or Blocked.
            await ExecuteAsync(cs, """INSERT INTO "ReleaseGroups" ("MediaTypeId", "Name", "ReleaseGroupRatingId") VALUES (1, 'GRP', 1), (3, 'grp', NULL)""");
            await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """INSERT INTO "ReleaseGroups" ("MediaTypeId", "Name") VALUES (1, 'Grp')"""));
            await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """INSERT INTO "ReleaseGroups" ("MediaTypeId", "Name") VALUES (1, ' FLUX')"""));
            await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """INSERT INTO "ReleaseGroups" ("MediaTypeId", "Name", "ReleaseGroupRatingId") VALUES (1, 'FLUX', 4)"""));
            Assert.AreEqual(28, await ScalarAsync(cs, """SELECT max("Version") FROM "DatabaseSchemaVersions" """));
        }

        [TestMethod]
        public async Task FranchiseAndUnitFileIndexes_AreCreatedOnUpgrade()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(FranchiseAndUnitFileIndexes_AreCreatedOnUpgrade));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 29).ToArray()).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            Assert.AreEqual(2L, await ScalarAsync(cs, """SELECT count(*) FROM pg_indexes WHERE indexname IN ('IX_Works_Franchise', 'IX_MediaAssets_WorkUnit')"""));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "Works" WHERE "Id" = 501"""));
            Assert.AreEqual(29, await ScalarAsync(cs, """SELECT "Version" FROM "DatabaseSchemaVersions" WHERE "Name" = '0029_franchise_and_unit_file_indexes'"""));
            Assert.AreEqual(DatabaseBaseline.CurrentVersion, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\""));
        }

        [TestMethod]
        public async Task TranslationMachines_UpgradeStartsWithAnEmptyOrder_SoTheConfiguredEndpointKeepsTranslating()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(TranslationMachines_UpgradeStartsWithAnEmptyOrder_SoTheConfiguredEndpointKeepsTranslating));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 30).ToArray()).StartAsync(CancellationToken.None);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            Assert.AreEqual(0, await ScalarAsync(cs, """SELECT cardinality("TranslationMachines") FROM "InstanceSettings" WHERE "Id" = 1"""));
            Assert.AreEqual(30, await ScalarAsync(cs, """SELECT "Version" FROM "DatabaseSchemaVersions" WHERE "Name" = '0030_translation_machines'"""));
        }

        [TestMethod]
        public async Task TranslationVariants_UpgradeKeepsTheAutomaticModel_AndAddsAnEmptyChoiceTable()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(TranslationVariants_UpgradeKeepsTheAutomaticModel_AndAddsAnEmptyChoiceTable));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 39).ToArray()).StartAsync(CancellationToken.None);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            // No default model: the largest installed TranslateGemma translates as before; a model id names its provider.
            Assert.IsNull(await ScalarAsync(cs, """SELECT "TranslationModel" FROM "InstanceSettings" WHERE "Id" = 1""") as string);
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "ReadingTranslationChoices" """));
            await ExecuteAsync(cs, """UPDATE "InstanceSettings" SET "TranslationModel" = 'ollama:translategemma:12b' WHERE "Id" = 1""");
            await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """UPDATE "InstanceSettings" SET "TranslationModel" = 'translategemma' WHERE "Id" = 1"""));
            await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """UPDATE "InstanceSettings" SET "TranslationModel" = 'ollama:a/b' WHERE "Id" = 1"""));
            Assert.AreEqual(39, await ScalarAsync(cs, """SELECT "Version" FROM "DatabaseSchemaVersions" WHERE "Name" = '0039_translation_variants'"""));
        }

        [TestMethod]
        public async Task FeedReleases_UpgradeKeepsTheIndexersAndAddsAnEmptyTable_ThatLeavesWithItsIndexer()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(FeedReleases_UpgradeKeepsTheIndexersAndAddsAnEmptyTable_ThatLeavesWithItsIndexer));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 40).ToArray()).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, """INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl") VALUES (7, 'Indexer', 1, 'https://indexer.example.test')""");
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            // The indexer stays; its seen releases are kept once per release and leave with it.
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "AcquisitionConnections" WHERE "Id" = 7"""));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "FeedReleases" """));
            await ExecuteAsync(cs, """INSERT INTO "FeedReleases" ("AcquisitionConnectionId", "ReleaseKey") VALUES (7, 'guid-1')""");
            await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """INSERT INTO "FeedReleases" ("AcquisitionConnectionId", "ReleaseKey") VALUES (7, 'guid-1')"""));
            await ExecuteAsync(cs, """DELETE FROM "AcquisitionConnections" WHERE "Id" = 7""");
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "FeedReleases" """));
            Assert.AreEqual(40, await ScalarAsync(cs, """SELECT "Version" FROM "DatabaseSchemaVersions" WHERE "Name" = '0040_feed_releases'"""));
        }

        [TestMethod]
        public async Task BrowserTranslationRows_UpgradeDeletesOnlyThem_AndKeepsTheServersTranslationsAndEveryOtherResource()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(BrowserTranslationRows_UpgradeDeletesOnlyThem_AndKeepsTheServersTranslationsAndEveryOtherResource));
            var options = Backup(folder.Path, out var backups);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 41).ToArray()).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs,
                """
                INSERT INTO "ReadingDocuments" ("Id", "SourceSizeBytes", "SourceModifiedAt", "ContentHash", "AnalyzerVersion", "ReadingFormatTypeId", "Structure", "TotalCharacters")
                VALUES (900, 10, now(), decode(repeat('ab', 32), 'hex'), 1, 1, '{}', 0), (901, 10, now(), decode(repeat('cd', 32), 'hex'), 1, 1, '{}', 0);
                INSERT INTO "ReadingResources" ("ReadingDocumentId", "Path", "MediaType", "Bytes")
                SELECT document."Id", item."Path", 'application/json', convert_to('[]', 'UTF8')
                FROM (VALUES (900), (901)) AS document ("Id")
                    CROSS JOIN (VALUES (':translation/de/00000'), (':translation/de/00001'), (':translation/fr/00000'),
                        (':localtranslation/v4/translategemma:4b/de/00000'), (':localtranslation/v4/codex:gpt-5/de/100000'),
                        (':section/00000'), (':page/00000'), (':smartpage/00000'), ('images/translation/cover.jpg'), ('OEBPS/:translation/x.xhtml')) AS item ("Path");
                INSERT INTO "ReadingTranslationChoices" ("ReadingDocumentId", "SectionIndex", "Language", "BlockIndex", "Model") VALUES (900, 0, 'de', 0, 'ollama:translategemma:12b');
                """);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            // The Mozilla rows are gone in every book; the server's translations, the choices and every other path stay, and a backup was made first.
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "ReadingResources" WHERE "Path" LIKE ':translation/%'"""));
            Assert.AreEqual(14L, await ScalarAsync(cs, """SELECT count(*) FROM "ReadingResources" """));
            Assert.AreEqual(4L, await ScalarAsync(cs, """SELECT count(*) FROM "ReadingResources" WHERE "Path" LIKE ':localtranslation/%'"""));
            Assert.AreEqual(2L, await ScalarAsync(cs, """SELECT count(*) FROM "ReadingResources" WHERE "Path" = 'OEBPS/:translation/x.xhtml'"""));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "ReadingTranslationChoices" """));
            Assert.AreEqual(1, Directory.GetDirectories(backups).Length);
            Assert.AreEqual(41, await ScalarAsync(cs, """SELECT "Version" FROM "DatabaseSchemaVersions" WHERE "Name" = '0041_remove_browser_translation_rows'"""));
        }

        [TestMethod]
        public async Task ReadingFilesOnDisk_UpgradeDeletesOnlyPicturesAndPages_KeepsTextTranslationsAndChoices_AndRecountsTheCache()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(ReadingFilesOnDisk_UpgradeDeletesOnlyPicturesAndPages_KeepsTextTranslationsAndChoices_AndRecountsTheCache));
            var options = Backup(folder.Path, out var backups);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            var version = DatabaseBaseline.Migrations.Single(migration => migration.Name == "0051_reading_files_on_disk").Version;
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < version).ToArray()).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs,
                """
                INSERT INTO "ReadingDocuments" ("Id", "SourceSizeBytes", "SourceModifiedAt", "ContentHash", "AnalyzerVersion", "ReadingFormatTypeId", "Structure", "TotalCharacters",
                    "CacheBytes", "CacheCompletedAt")
                VALUES (900, 10, now(), decode(repeat('ab', 32), 'hex'), 1, 1, '{}', 0, 999999, now()), (901, 10, now(), decode(repeat('cd', 32), 'hex'), 1, 2, '{}', 0, 999999, now()),
                    (902, 10, now(), decode(repeat('ef', 32), 'hex'), 1, 4, '{}', 0, 999999, now());
                INSERT INTO "ReadingResources" ("ReadingDocumentId", "Path", "MediaType", "Bytes")
                SELECT document."Id", item."Path", item."MediaType", convert_to(item."Text", 'UTF8')
                FROM (VALUES (900), (901), (902)) AS document ("Id")
                    CROSS JOIN (VALUES
                        (':section/00000', 'text/html; charset=utf-8', '<p data-b="0">Text</p>'),
                        (':smartpage/00000', 'text/html; charset=utf-8', '<p>Page</p>'),
                        (':localtranslation/v4/translategemma:4b/de/00000', 'application/json', '{"Texts":["Text"]}'),
                        (':localtranslation/v4/codex:gpt-5/de/00000', 'application/json', '{"Texts":["Text"]}'),
                        ('OEBPS/images/cover.jpg', 'image/jpeg', 'jpeg bytes'),
                        ('OEBPS/images/logo.svg', 'image/svg+xml', '<svg/>'),
                        ('pdf/images/00000.png', 'image/png', 'png bytes'),
                        ('pdf/smart/00001.jpg', 'image/jpeg', 'jpeg bytes'),
                        (':page/00000', 'image/webp', 'webp bytes')) AS item ("Path", "MediaType", "Text");
                INSERT INTO "ReadingTranslationChoices" ("ReadingDocumentId", "SectionIndex", "Language", "BlockIndex", "Model") VALUES (900, 0, 'de', 0, 'ollama:translategemma:12b');
                """);
            var before = await ScalarAsync(cs, """SELECT string_agg("ReadingDocumentId" || "Path" || encode("Bytes", 'hex'), ',' ORDER BY "ReadingDocumentId", "Path") FROM "ReadingResources" WHERE "MediaType" NOT LIKE 'image/%'""");
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            // Every picture and page left; text, Smart Pages, every model's translation and the choices stay byte for byte, after a backup.
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "ReadingResources" WHERE "MediaType" LIKE 'image/%'"""));
            Assert.AreEqual(12L, await ScalarAsync(cs, """SELECT count(*) FROM "ReadingResources" """));
            Assert.AreEqual(before, await ScalarAsync(cs, """SELECT string_agg("ReadingDocumentId" || "Path" || encode("Bytes", 'hex'), ',' ORDER BY "ReadingDocumentId", "Path") FROM "ReadingResources" """));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "ReadingTranslationChoices" """));
            Assert.AreEqual(1, Directory.GetDirectories(backups).Length);

            // The documents stay prepared and count only what is left.
            Assert.AreEqual(3L, await ScalarAsync(cs, """SELECT count(*) FROM "ReadingDocuments" WHERE "CacheCompletedAt" IS NOT NULL"""));
            Assert.AreEqual(3L, await ScalarAsync(cs,
                """SELECT count(*) FROM "ReadingDocuments" AS document WHERE "CacheBytes" = (SELECT sum(length("Bytes")) FROM "ReadingResources" WHERE "ReadingDocumentId" = document."Id")"""));
            Assert.AreEqual(version, await ScalarAsync(cs, """SELECT "Version" FROM "DatabaseSchemaVersions" WHERE "Name" = '0051_reading_files_on_disk'"""));
        }

        [TestMethod]
        public async Task BookTranslationProgress_UpgradeKeepsTheBooksAndAddsAnEmptyTable_WhoseRowsLeaveWithTheirBook()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(BookTranslationProgress_UpgradeKeepsTheBooksAndAddsAnEmptyTable_WhoseRowsLeaveWithTheirBook));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            var version = DatabaseBaseline.Migrations.Single(migration => migration.Name == "0056_book_translation_progress").Version;
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < version).ToArray()).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs,
                """
                INSERT INTO "ReadingDocuments" ("Id", "SourceSizeBytes", "SourceModifiedAt", "ContentHash", "AnalyzerVersion", "ReadingFormatTypeId", "Structure", "TotalCharacters")
                VALUES (900, 10, now(), decode(repeat('ab', 32), 'hex'), 1, 1, '{}', 0);
                """);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            // Nothing is counted in the update: the job counts the books after the start.
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "ReadingDocuments" """));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "BookTranslationProgress" """));

            // One row per book, language, model and version; a model always with its version; the rows leave with their book.
            await ExecuteAsync(cs, """
                INSERT INTO "BookTranslationProgress" ("ReadingDocumentId", "Language", "ModelKey", "Digest", "Sections", "DoneSections", "Blocks", "DoneBlocks")
                VALUES (900, 'de', '', '', 4, 1, 40, 10), (900, 'de', 'translategemma:4b', 'abc', 4, 1, 40, 10)
                """);
            await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """
                INSERT INTO "BookTranslationProgress" ("ReadingDocumentId", "Language", "ModelKey", "Digest", "Sections", "DoneSections", "Blocks", "DoneBlocks")
                VALUES (900, 'de', 'translategemma:4b', '', 4, 1, 40, 10)
                """));
            await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """
                INSERT INTO "BookTranslationProgress" ("ReadingDocumentId", "Language", "ModelKey", "Digest", "Sections", "DoneSections", "Blocks", "DoneBlocks")
                VALUES (900, 'de', '', '', 4, 1, 40, 10)
                """));
            await ExecuteAsync(cs, """DELETE FROM "ReadingDocuments" WHERE "Id" = 900""");
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "BookTranslationProgress" """));
            Assert.AreEqual(version, await ScalarAsync(cs, """SELECT "Version" FROM "DatabaseSchemaVersions" WHERE "Name" = '0056_book_translation_progress'"""));
        }

        [TestMethod]
        public async Task WorkerErrorDetail_UpgradeKeepsFailedJobsAndTheirNotices_AndAddsTheCoverIndexes()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(WorkerErrorDetail_UpgradeKeepsFailedJobsAndTheirNotices_AndAddsTheCoverIndexes));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            var version = DatabaseBaseline.Migrations.Single(migration => migration.Name == "0058_worker_error_detail_and_cover_indexes").Version;
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < version).ToArray()).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs,
                """
                INSERT INTO "WorkerJobs" ("Key", "LastResultTypeId", "LastErrorKey", "LastFinishedAt") VALUES ('covers', 2, 'internal_error', now());
                INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "WorkerJobKey", "ErrorKey", "FinishedAt") VALUES (4, 4, 'covers', 'internal_error', now());
                """);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            // The failed job and its notice stay, without a cause that was never kept.
            Assert.AreEqual("internal_error", await ScalarAsync(cs, """SELECT "LastErrorKey" FROM "WorkerJobs" WHERE "Key" = 'covers'"""));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "Operations" WHERE "WorkerJobKey" = 'covers' AND "ErrorDetail" IS NULL"""));
            Assert.AreEqual(DBNull.Value, await ScalarAsync(cs, """SELECT "LastErrorDetail" FROM "WorkerJobs" WHERE "Key" = 'covers'"""));

            // A cause belongs to an error; a long one does not fit.
            await ExecuteAsync(cs, """UPDATE "WorkerJobs" SET "LastErrorDetail" = 'InvalidOperationException: broken' WHERE "Key" = 'covers'""");
            await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """UPDATE "WorkerJobs" SET "LastErrorKey" = NULL, "LastResultTypeId" = 1 WHERE "Key" = 'covers'"""));
            await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """UPDATE "Operations" SET "ErrorDetail" = repeat('x', 301) WHERE "WorkerJobKey" = 'covers'"""));

            // The cover job's indexes are there.
            Assert.AreEqual(3L, await ScalarAsync(cs, """
                SELECT count(*) FROM pg_indexes WHERE indexname IN ('IX_WorkMetadataFacts_RemoteImage', 'IX_WorkUnits_RemoteImage', 'IX_MediaAssets_Book')
                """));
            Assert.AreEqual(version, await ScalarAsync(cs, """SELECT "Version" FROM "DatabaseSchemaVersions" WHERE "Name" = '0058_worker_error_detail_and_cover_indexes'"""));
        }

        [TestMethod]
        public async Task ManualImportReleaseNames_UpgradeGivesAssignedFilmsAndEpisodesTheirReleaseName_AndLeavesEveryOtherFileAlone()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(ManualImportReleaseNames_UpgradeGivesAssignedFilmsAndEpisodesTheirReleaseName_AndLeavesEveryOtherFileAlone));
            var options = Backup(folder.Path, out var backups);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            var version = DatabaseBaseline.Migrations.Single(migration => migration.Name == "0052_manual_import_release_names").Version;
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < version).ToArray()).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs,
                """
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (501, 1, 'Film'), (502, 3, 'Book');
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (601, 501), (602, 502);
                INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (1, 'Movies', 3, '/movies', FALSE);
                INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES (1, 'Movies', 1, 1, 'movies');
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (501, 501), (502, 502);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (501, 501, 501), (503, 501, 501), (502, 502, 502);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (1, 501, 501, 1), (2, 501, 503, 1), (3, 502, 502, 3);
                INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "ReleaseName", "ReleaseGroup") VALUES
                    (1, 1, 'Film (2020) WEBDL-1080p ZeroTwo.mkv', 1, now(), 1, now(), 'Film (2020) WEBDL-1080p ZeroTwo', NULL),
                    (2, 1, 'Film (2020) WEBRip-1080p WOTT.mkv', 1, now(), 2, now(), 'Film.2020.German.DL.1080p.WEBRip.h265-WOTT', 'WOTT'),
                    (3, 1, 'book.epub', 1, now(), 3, now(), 'Book (epub)', NULL);
                INSERT INTO "AcquisitionReleases" ("Id", "WantedItemId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId") VALUES
                    (1, 601, 'zero', 'Film.2020.German.DL.EAC3.1080p.DV.HDR.DSNP.WEB.H265-ZeroTwo', 1),
                    (2, 602, 'book', 'Book.epub.release-GRP', 1);
                INSERT INTO "ActivityEvents" ("ActivityEventTypeId", "WorkId", "AcquisitionReleaseId", "StoredFileId", "WorkTitle", "ReleaseTitle") VALUES
                    (7, 501, 1, 1, 'Film', 'Film.2020.German.DL.EAC3.1080p.DV.HDR.DSNP.WEB.H265-ZeroTwo'),
                    (7, 502, 2, 3, 'Book', 'Book.epub.release-GRP'),
                    (3, 501, NULL, 2, 'Film', 'Film.2020.German.DL.1080p.WEBRip.h265-WOTT');
                """);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            // The assigned film takes its release's name and group; a file of an import by itself, and a book, keep what they had.
            Assert.AreEqual("Film.2020.German.DL.EAC3.1080p.DV.HDR.DSNP.WEB.H265-ZeroTwo", await ScalarAsync(cs, """SELECT "ReleaseName" FROM "StoredFiles" WHERE "Id" = 1"""));
            Assert.AreEqual("ZeroTwo", await ScalarAsync(cs, """SELECT "ReleaseGroup" FROM "StoredFiles" WHERE "Id" = 1"""));
            Assert.AreEqual("Film.2020.German.DL.1080p.WEBRip.h265-WOTT", await ScalarAsync(cs, """SELECT "ReleaseName" FROM "StoredFiles" WHERE "Id" = 2"""));
            Assert.AreEqual("Book (epub)", await ScalarAsync(cs, """SELECT "ReleaseName" FROM "StoredFiles" WHERE "Id" = 3"""));
        }

        [TestMethod]
        public async Task SharedQualityProfiles_UpgradeKeepsTheProfileOfEveryTarget_MergesAlikeProfilesFormatsAndGroups_AndNamesEveryRemuxAlike()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(SharedQualityProfiles_UpgradeKeepsTheProfileOfEveryTarget_MergesAlikeProfilesFormatsAndGroups_AndNamesEveryRemuxAlike));
            var options = Backup(folder.Path, out var backups);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 42).ToArray()).StartAsync(CancellationToken.None);

            // Anime series and anime films with defaults of their own and the same settings, a 4K film profile, a series profile with Sonarr's remux names, profiles named
            // alike for films and series (Deutsch the same, Englisch not), formats twice (once identical, once only by name), the same release groups for films and series,
            // and targets that follow a default, choose a profile or chose one of another type.
            await ExecuteAsync(cs,
                """
                INSERT INTO "AcquisitionProfiles" ("Id", "Name", "MediaTypeId", "MediaSubtypeId", "IsDefault", "Definition")
                SELECT 8, 'Anime', 2, 1, TRUE, "Definition" FROM "AcquisitionProfiles" WHERE "Id" = 2
                UNION ALL SELECT 9, 'Anime', 1, 1, TRUE, "Definition" FROM "AcquisitionProfiles" WHERE "Id" = 1
                UNION ALL SELECT 10, '4K films', 1, NULL, FALSE, jsonb_set("Definition", '{FormatScores}', '[{"FormatId":8,"Score":20}]') FROM "AcquisitionProfiles" WHERE "Id" = 1
                UNION ALL SELECT 11, 'Series remux', 2, NULL, FALSE, jsonb_set(jsonb_set(jsonb_set("Definition", '{AllowedQualities}', '["Bluray-1080p Remux","WEBDL-1080p"]'), '{UpgradeCutoffQuality}', '"Bluray-1080p Remux"'), '{FormatScores}', '[{"FormatId":9,"Score":50},{"FormatId":7,"Score":-10}]') FROM "AcquisitionProfiles" WHERE "Id" = 2
                UNION ALL SELECT 12, 'Deutsch', 1, NULL, FALSE, jsonb_set("Definition", '{LanguageOrder}', '["de"]') FROM "AcquisitionProfiles" WHERE "Id" = 1
                UNION ALL SELECT 13, 'Deutsch', 2, NULL, FALSE, jsonb_set("Definition", '{LanguageOrder}', '["de"]') FROM "AcquisitionProfiles" WHERE "Id" = 2
                UNION ALL SELECT 14, 'Englisch', 1, NULL, FALSE, jsonb_set("Definition", '{LanguageOrder}', '["en"]') FROM "AcquisitionProfiles" WHERE "Id" = 1
                UNION ALL SELECT 15, 'Englisch', 2, NULL, FALSE, jsonb_set(jsonb_set("Definition", '{LanguageOrder}', '["en"]'), '{UpgradeCutoffQuality}', '"WEBDL-720p"') FROM "AcquisitionProfiles" WHERE "Id" = 2;
                INSERT INTO "CustomFormats" ("Id", "MediaTypeId", "Name", "Conditions") VALUES
                    (7, 3, 'Prefer Proper', '[{"Name":"Proper","Kind":"ReleaseTitle","Negate":false,"Required":true,"Value":"\\bPROPER2\\b"}]'),
                    (8, 1, 'x265', '[{"Name":"x265","Kind":"ReleaseTitle","Negate":false,"Required":true,"Value":"x265"}]'),
                    (9, 2, 'X265', '[{"Name":"x265","Kind":"ReleaseTitle","Negate":false,"Required":true,"Value":"x265"}]');
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle") VALUES
                    (101, 1, NULL, 'Film'), (102, 1, NULL, 'Film 4K'), (103, 2, NULL, 'Series'), (104, 2, 1, 'Anime series A'), (105, 2, 1, 'Anime series B'),
                    (106, 1, 1, 'Anime film'), (107, 3, 2, 'Manga'), (108, 3, 3, 'Light novel'), (109, 3, NULL, 'Book'), (110, 2, NULL, 'Series on anime profile'),
                    (111, 1, NULL, 'Film on a series profile'), (112, 1, NULL, 'German film'), (113, 2, NULL, 'German series');
                INSERT INTO "WantedItems" ("Id", "WorkId", "AcquisitionProfileId") VALUES
                    (201, 101, NULL), (202, 102, 10), (203, 103, NULL), (204, 104, NULL), (205, 105, NULL), (206, 106, NULL), (207, 107, NULL), (208, 108, NULL), (209, 109, NULL),
                    (210, 110, 8), (211, 111, 2), (212, 112, 12), (213, 113, 13);
                INSERT INTO "AcquisitionReleases" ("WantedItemId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId", "QualityKey") VALUES
                    (203, 'a', 'Series.S01.1080p.BluRay.REMUX', 2, 'Bluray-1080p Remux'), (201, 'b', 'Film.2160p.REMUX', 2, 'Remux-2160p');
                INSERT INTO "ReleaseGroups" ("MediaTypeId", "Name", "ReleaseGroupRatingId", "SeenCount", "LastSeenAt") VALUES
                    (1, 'NTb', 1, 3, '2026-10-01'), (2, 'ntb', 3, 2, '2026-10-05'), (1, 'FLUX', NULL, 1, NULL), (2, 'FLUX', 1, 4, '2026-09-01'), (3, 'Retail', 2, 1, NULL);
                UPDATE "QualityDefinitions" SET "MinimumMbPerMinute" = 20, "MaximumMbPerMinute" = 400 WHERE "MediaTypeId" = 2 AND "Quality" = 'Bluray-1080p Remux';
                INSERT INTO "RequestRules" ("Name", "PeriodDays", "IsAutomaticApproval", "AcquisitionProfileIds") VALUES ('Languages', 30, TRUE, '{12,13,15}');
                INSERT INTO "AcquisitionProfileImports" ("SourceUrl", "SourceProfileId", "AcquisitionProfileId") VALUES ('http://sonarr.test', 7, 13);
                """);
            const string Before =
                """
                SELECT string_agg(wanted."Id" || ':' || coalesce((
                    SELECT candidate."Id" FROM "AcquisitionProfiles" AS candidate
                    WHERE candidate."MediaTypeId" = work."MediaTypeId"
                        AND (candidate."Id" = wanted."AcquisitionProfileId" OR wanted."AcquisitionProfileId" IS NULL AND candidate."IsDefault"
                            AND (candidate."MediaSubtypeId" IS NULL OR candidate."MediaSubtypeId" = work."MediaSubtypeId"))
                    ORDER BY candidate."MediaSubtypeId" IS NULL LIMIT 1)::text, '-'), ',' ORDER BY wanted."Id")
                FROM "WantedItems" AS wanted JOIN "Works" AS work ON work."Id" = wanted."WorkId"
                """;
            var before = (string)(await ScalarAsync(cs, Before))!;
            await new DatabaseBaseline(cs, options, tools, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version <= 42).ToArray()).StartAsync(CancellationToken.None);

            // Acquisition chooses the same profile, or the one it was merged into, for every target (the film on a series profile had none and now follows the film default).
            Assert.AreEqual("201:1,202:10,203:2,204:8,205:8,206:9,207:4,208:7,209:3,210:8,211:-,212:12,213:13", before);
            var after = (string)(await ScalarAsync(cs,
                """SELECT string_agg(resolved."WantedItemId" || ':' || resolved."AcquisitionProfileId", ',' ORDER BY resolved."WantedItemId") FROM "WantedItemProfiles" AS resolved"""))!;
            Assert.AreEqual("201:1,202:10,203:1,204:9,205:9,206:9,207:4,208:7,209:3,210:9,211:1,212:12,213:12", after);

            // Profiles of one name and the same settings are one, applying to all their types; the film profile stays. Alike names that differ name their type.
            Assert.AreEqual("1:HD - 720p/1080p:1,2|3:Books:4|4:Manga:5|5:Music:7|6:Games:8|7:Light Novels:6|9:Anime:2,3|10:4K films:1|11:Series remux:2|12:Deutsch:1,2|14:Englisch (Filme):1|15:Englisch (Serien):2",
                await ScalarAsync(cs, """
                    SELECT string_agg(profile."Id" || ':' || profile."Name" || ':' || (
                        SELECT string_agg(applies."AcquisitionMediaKindId"::text, ',' ORDER BY applies."AcquisitionMediaKindId")
                        FROM "AcquisitionProfileMediaKinds" AS applies WHERE applies."AcquisitionProfileId" = profile."Id"), '|' ORDER BY profile."Id")
                    FROM "AcquisitionProfiles" AS profile
                    """));

            // One default per type: Anime takes the profile most anime targets followed; the anime film written onto its own profile follows the default again,
            // since both became one. Targets, request rules and takeover links name the kept profile.
            Assert.AreEqual("1:1,2:1,3:9,4:3,5:4,6:7,7:5,8:6", await ScalarAsync(cs,
                """SELECT string_agg("AcquisitionMediaKindId" || ':' || "AcquisitionProfileId", ',' ORDER BY "AcquisitionMediaKindId") FROM "AcquisitionProfileDefaults" """));
            Assert.AreEqual("206:-,210:9,211:1,212:12,213:12", await ScalarAsync(cs,
                """SELECT string_agg("Id" || ':' || coalesce("AcquisitionProfileId"::text, '-'), ',' ORDER BY "Id") FROM "WantedItems" WHERE "Id" IN (206, 210, 211, 212, 213)"""));
            Assert.AreEqual("12,15", await ScalarAsync(cs, """SELECT array_to_string("AcquisitionProfileIds", ',') FROM "RequestRules" WHERE "Name" = 'Languages'"""));
            Assert.AreEqual(12L, await ScalarAsync(cs, """SELECT "AcquisitionProfileId" FROM "AcquisitionProfileImports" """));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM information_schema.columns WHERE table_name = 'AcquisitionProfiles' AND column_name IN ('MediaTypeId', 'MediaSubtypeId', 'IsDefault')"""));

            // Identical formats become one and keep each profile's score; a format that only shares the name names its type.
            Assert.AreEqual("1:Prefer Proper,2:Prefer Repack,5:Prefer Retail,6:Prefer Digital,7:Prefer Proper (Bücher),8:x265",
                await ScalarAsync(cs, """SELECT string_agg("Id" || ':' || "Name", ',' ORDER BY "Id") FROM "CustomFormats" """));
            Assert.AreEqual("""[{"Score": 5, "FormatId": 1}, {"Score": 5, "FormatId": 2}]""", await ScalarAsync(cs, """SELECT "Definition" ->> 'FormatScores' FROM "AcquisitionProfiles" WHERE "Id" = 1"""));
            Assert.AreEqual("""[{"Score": -10, "FormatId": 7}, {"Score": 50, "FormatId": 8}]""", await ScalarAsync(cs, """SELECT "Definition" ->> 'FormatScores' FROM "AcquisitionProfiles" WHERE "Id" = 11"""));

            // Release groups once: counts add up and the stricter rating wins.
            Assert.AreEqual("NTb:3:5,FLUX:1:5,Retail:2:1", await ScalarAsync(cs,
                """SELECT string_agg("Name" || ':' || "ReleaseGroupRatingId" || ':' || "SeenCount", ',' ORDER BY "Id") FROM "ReleaseGroups" """));

            // A series remux carries the film name in profiles, releases and sizes; a series profile lists the film-only qualities last, not allowed.
            Assert.AreEqual("Remux-1080p", await ScalarAsync(cs, """SELECT "Definition" ->> 'UpgradeCutoffQuality' FROM "AcquisitionProfiles" WHERE "Id" = 11"""));
            Assert.AreEqual("""["Remux-1080p", "WEBDL-1080p"]""", await ScalarAsync(cs, """SELECT "Definition" ->> 'AllowedQualities' FROM "AcquisitionProfiles" WHERE "Id" = 11"""));
            Assert.AreEqual(30, await ScalarAsync(cs, """SELECT jsonb_array_length("Definition" -> 'QualityOrder') FROM "AcquisitionProfiles" WHERE "Id" = 15"""));
            Assert.AreEqual("WORKPRINT", await ScalarAsync(cs, """SELECT "Definition" -> 'QualityOrder' ->> -1 FROM "AcquisitionProfiles" WHERE "Id" = 15"""));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "AcquisitionReleases" WHERE "QualityKey" LIKE '%Remux' """));
            Assert.AreEqual(400m, await ScalarAsync(cs, """SELECT "MaximumMbPerMinute" FROM "QualityDefinitions" WHERE "MediaTypeId" = 2 AND "Quality" = 'Remux-1080p'"""));
            Assert.AreEqual(1, Directory.GetDirectories(backups).Length);
            Assert.AreEqual(42, await ScalarAsync(cs, """SELECT "Version" FROM "DatabaseSchemaVersions" WHERE "Name" = '0042_shared_quality_profiles'"""));
        }

        [TestMethod]
        public async Task BookLanguages_UpgradeKeepsEveryTarget_AndEachWantedLanguageIsCoveredByItsOwnFile()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(BookLanguages_UpgradeKeepsEveryTarget_AndEachWantedLanguageIsCoveredByItsOwnFile));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 44).ToArray()).StartAsync(CancellationToken.None);

            // Two profiles whose first languages are German and Indonesian, and books: 601 German only, 602 both, 603 requested in Indonesian with an English file, 604 without a file,
            // 605 with a file that names no language, 606 with a file that names none, taken for Indonesian, 607 a manga.
            await ExecuteAsync(cs,
                """
                INSERT INTO "UiLocales" ("Id", "Locale", "Name") VALUES (91, 'de-DE', 'Deutsch'), (92, 'id', 'Indonesia') ON CONFLICT ("Locale") DO NOTHING;
                INSERT INTO "Accounts" ("Id", "Username", "Email", "DisplayName", "AccountRoleTypeId") VALUES (41, 'language_owner', 'language@example.test', 'Owner', 1), (42, 'second_owner', 'second@example.test', 'Second owner', 1);
                INSERT INTO "Profiles" ("Id", "OwnerAccountId", "DisplayName", "UiLocaleId") VALUES
                    (301, 41, 'Deutsch', (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'de-DE')), (302, 42, 'Indonesia', (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'id'));
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (41, 301), (42, 302);
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle") VALUES
                    (601, 3, NULL, 'German only'), (602, 3, NULL, 'Both'), (603, 3, NULL, 'Requested'), (604, 3, NULL, 'None'), (605, 3, NULL, 'Unnamed'), (606, 3, NULL, 'Taken for'), (607, 3, 2, 'Manga');
                INSERT INTO "WantedItems" ("Id", "WorkId") SELECT 700 + "Id" - 600, "Id" FROM "Works" WHERE "Id" BETWEEN 601 AND 607;
                INSERT INTO "AcquisitionRequests" ("Id", "WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId", "AcquisitionRequestStatusTypeId", "DecidedByAccountId", "DecidedAt")
                VALUES (801, 603, 302, 41, (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'id'), 2, 41, now());
                INSERT INTO "RequestTargets" ("AcquisitionRequestId", "WantedItemId") VALUES (801, 703);
                INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (1, 'Books', 3, '/books', FALSE);
                INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES (1, 'Books', 3, 1, 'books');
                INSERT INTO "WorkEditions" ("Id", "WorkId") SELECT "Id", "Id" FROM "Works" WHERE "Id" BETWEEN 601 AND 607;
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT "Id", "Id", "Id" FROM "Works" WHERE "Id" BETWEEN 601 AND 607;
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (1, 601, 601, 3), (2, 602, 602, 3), (3, 603, 603, 3), (4, 605, 605, 3), (5, 606, 606, 3), (6, 607, 607, 3);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (902, 602, 602);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (7, 602, 902, 3);
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "ReleaseLanguages", "ReleaseName") VALUES
                    (1, 'a.epub', 1, now(), 1, now(), '{de}', 'German only (DE) (epub)'),
                    (1, 'b1.epub', 1, now(), 2, now(), '{de}', 'Both (DE) (epub)'),
                    (1, 'b2.epub', 1, now(), 7, now(), '{id}', 'Both (ID) (epub)'),
                    (1, 'c.epub', 1, now(), 3, now(), '{en}', 'Requested (EN) (epub)'),
                    (1, 'e.epub', 1, now(), 4, now(), NULL, 'Unnamed (epub)'),
                    (1, 'f.epub', 1, now(), 5, now(), NULL, 'Taken for (epub)'),
                    (1, 'g.cbz', 1, now(), 6, now(), '{en}', 'Manga (EN)');
                INSERT INTO "AcquisitionReleases" ("WantedItemId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId") VALUES (706, 'taken', 'Taken for (epub)', 2);
                """);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            // The data is kept; the new column is empty until a grab names its language (the one of the book whose file names none).
            Assert.AreEqual(7L, await ScalarAsync(cs, """SELECT count(*) FROM "WantedItems" WHERE "WorkId" BETWEEN 601 AND 607"""));
            await ExecuteAsync(cs, """UPDATE "AcquisitionReleases" SET "TargetLanguage" = 'id' WHERE "ReleaseIdentity" = 'taken'""");
            const string Languages =
                """
                SELECT string_agg(language."WantedItemId" - 700 + 600 || ':' || language."Language" || CASE WHEN language."IsCovered" THEN '+' ELSE '-' END, ' ' ORDER BY language."WantedItemId", language."Position")
                FROM "WantedBookLanguages" AS language
                """;

            // 601 has German; 602 both; 603 is asked for in Indonesian only, an English file covers nothing; 604 has nothing; 605's file without a language covers the first language still open
            // (German, the first profile); 606's file was taken for Indonesian, so German is open; the manga has no languages.
            Assert.AreEqual("601:de+ 601:id- 602:de+ 602:id+ 603:id- 604:de- 604:id- 605:de+ 605:id- 606:de- 606:id+", (string)(await ScalarAsync(cs, Languages))!);

            // Every target that lacks a language is taken by the due search; the complete one and the manga never.
            var due = await DueOverADayAsync(cs, limit: 100, markSearched: false);
            Assert.AreEqual("701 703 704 705 706", string.Join(' ', due.Keys.Where(id => id < 707).Order()));
        }

        [TestMethod]
        public async Task VideoLanguages_FilesThatLackAFirstLanguage_AreOpen_FilesWithoutAudioNever()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(VideoLanguages_FilesThatLackAFirstLanguage_AreOpen_FilesWithoutAudioNever));
            await new DatabaseBaseline(cs).StartAsync(CancellationToken.None);

            // Two profiles whose first languages are German and Indonesian; films: 901 has a Japanese file, 902 a German one (Indonesian is missing), 903 both, 904 a file that states no audio,
            // 905 an empty list (the work has no original language).
            await ExecuteAsync(cs,
                """
                INSERT INTO "UiLocales" ("Id", "Locale", "Name") VALUES (91, 'de-DE', 'Deutsch'), (92, 'id', 'Indonesia') ON CONFLICT ("Locale") DO NOTHING;
                INSERT INTO "Accounts" ("Id", "Username", "Email", "DisplayName", "AccountRoleTypeId") VALUES (41, 'language_owner', 'language@example.test', 'Owner', 1), (42, 'second_owner', 'second@example.test', 'Second owner', 1);
                INSERT INTO "Profiles" ("Id", "OwnerAccountId", "DisplayName", "UiLocaleId") VALUES
                    (301, 41, 'Deutsch', (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'de-DE')), (302, 42, 'Indonesia', (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'id'));
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (41, 301), (42, 302);
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle") VALUES
                    (901, 1, NULL, 'Japanese'), (902, 1, NULL, 'German'), (903, 1, NULL, 'Both'), (904, 1, NULL, 'Unnamed'), (905, 1, NULL, 'Empty');
                INSERT INTO "WantedItems" ("Id", "WorkId") SELECT "Id" - 200, "Id" FROM "Works" WHERE "Id" BETWEEN 901 AND 905;
                INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (1, 'Films', 3, '/films', FALSE);
                INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES (1, 'Films', 1, 1, 'films');
                INSERT INTO "WorkEditions" ("Id", "WorkId") SELECT "Id", "Id" FROM "Works" WHERE "Id" BETWEEN 901 AND 905;
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT "Id", "Id", "Id" FROM "Works" WHERE "Id" BETWEEN 901 AND 905;
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") SELECT "Id" - 900, "Id", "Id", 1 FROM "Works" WHERE "Id" BETWEEN 901 AND 905;
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "ReleaseLanguages", "ReleaseName") VALUES
                    (1, 'a.mkv', 1, now(), 1, now(), '{ja}', 'Japanese.2020.1080p.WEB-DL-GRP'),
                    (1, 'b.mkv', 1, now(), 2, now(), '{de}', 'German.2020.German.1080p.WEB-DL-GRP'),
                    (1, 'c.mkv', 1, now(), 3, now(), '{de,id}', 'Both.2020.German.Indonesian.1080p.WEB-DL-GRP'),
                    (1, 'd.mkv', 1, now(), 4, now(), NULL, 'Unnamed.2020.1080p.WEB-DL-GRP'),
                    (1, 'e.mkv', 1, now(), 5, now(), '{}', 'Empty.2020.1080p.WEB-DL-GRP');
                """);

            // Open: 701 lacks both first languages, 702 lacks Indonesian (a release with it may come beside it); the Wanted list's cutoff holds only the title that lacks the first of the order.
            Assert.AreEqual("701:t 702:f", (string)(await ScalarAsync(cs, """SELECT string_agg("WantedItemId" || ':' || CASE WHEN "IsFirstMissing" THEN 't' ELSE 'f' END, ' ' ORDER BY "WantedItemId") FROM "WantedVideoLanguages" """))!);
            Assert.AreEqual("701", (string)(await ScalarAsync(cs, """SELECT string_agg("WantedItemId"::text, ' ' ORDER BY "WantedItemId") FROM "WantedBelowCutoff" """))!);

            // Indonesian alone lacks the first of the order (German), so the title shows below the cutoff although a wanted language is there.
            await ExecuteAsync(cs, """UPDATE "StoredFiles" SET "ReleaseLanguages" = '{id}' WHERE "RelativePath" = 'b.mkv';""");
            Assert.AreEqual("701 702", (string)(await ScalarAsync(cs, """SELECT string_agg("WantedItemId"::text, ' ' ORDER BY "WantedItemId") FROM "WantedBelowCutoff" """))!);
        }

        // The sound tracks of a video reach the languages of its file, not the evidence of the custom formats; the feed reads the Owner's pause of the search.
        [TestMethod]
        public async Task SoundTracks_ReachTheLanguagesOfAStoredFile()
        {
            var cs = TestPostgres.ResolveConnectionString(nameof(SoundTracks_ReachTheLanguagesOfAStoredFile));
            await new DatabaseBaseline(cs).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs,
                """
                INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (1, 'Films', 3, '/films', FALSE);
                INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES (1, 'Films', 1, 1, 'films');
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (901, 1, 'Film');
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (901, 901);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (901, 901, 901);
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (701, 901);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (1, 901, 901, 1);
                INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "ReleaseName") VALUES
                    (31, 1, 'a.mkv', 1, now(), 1, now(), 'Film.2020.German.1080p.WEB-DL.H264-AAA');
                """);

            async Task<string> LanguagesAsync()
            {
                await using var source = NpgsqlDataSource.Create(cs);
                await using var sql = new SqlContext(source);
                await sql.BeginAsync(SqlAccessMode.ReadWrite);
                await new LogicContext(sql).RefreshStoredFileFormatsAsync(default);
                await sql.CommitAsync();
                return (string)(await ScalarAsync(cs, """SELECT array_to_string("ReleaseLanguages", ',') FROM "StoredFiles" WHERE "Id" = 31"""))!;
            }

            Assert.AreEqual("de", await LanguagesAsync());
            await ExecuteAsync(cs, """INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Codec", "Language", "IsDefault", "IsForced") VALUES (31, 1, 2, 'aac', 'ger', TRUE, FALSE), (31, 2, 2, 'aac', 'ind', FALSE, FALSE);""");
            Assert.AreEqual("de,id", await LanguagesAsync());
            Assert.AreEqual("f", (string)(await ScalarAsync(cs, """SELECT CASE WHEN "Evidence" ? 'Audio' THEN 't' ELSE 'f' END FROM "StoredFileFormatEvidence" WHERE "StoredFileId" = 31"""))!);

            await using var paused = NpgsqlDataSource.Create(cs);
            await using var context = new SqlContext(paused);
            await context.BeginAsync(SqlAccessMode.ReadWrite);
            var logic = new LogicContext(context);
            Assert.IsFalse(await logic.IsWorkerJobPausedAsync("wantedSearch", default));
            await ExecuteAsync(cs, """INSERT INTO "WorkerJobs" ("Key", "IsPaused") VALUES ('wantedSearch', TRUE) ON CONFLICT ("Key") DO UPDATE SET "IsPaused" = TRUE;""");
            Assert.IsTrue(await logic.IsWorkerJobPausedAsync("wantedSearch", default));
            await context.CommitAsync();
        }

        // An untagged sound track could be any language: the views and the replacing see it, so a better file in one language does not remove the file.
        [TestMethod]
        public async Task UntaggedSoundTrack_IsSeen_AndKeepsTheFile()
        {
            var cs = TestPostgres.ResolveConnectionString(nameof(UntaggedSoundTrack_IsSeen_AndKeepsTheFile));
            await new DatabaseBaseline(cs).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs,
                """
                INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (1, 'Films', 3, '/films', FALSE);
                INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES (1, 'Films', 1, 1, 'films');
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (901, 1, 'Film');
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (901, 901);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (901, 901, 901), (902, 901, 901);
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (701, 901);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (1, 901, 901, 1), (2, 901, 902, 1);
                INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "ProbedAt", "QualityKey", "ReleaseName") VALUES
                    (31, 1, 'a.mkv', 1, now(), 1, now(), now(), 'WEBDL-1080p', 'Film.2020.German.1080p.WEB-DL.H264-AAA'),
                    (32, 1, 'b.mkv', 1, now(), 2, now(), now(), 'Bluray-1080p', 'Film.2020.German.1080p.BluRay.H264-BBB');
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Codec", "Language", "IsDefault", "IsForced") VALUES
                    (31, 1, 2, 'aac', 'ger', TRUE, FALSE), (31, 2, 2, 'aac', NULL, FALSE, FALSE), (32, 1, 2, 'aac', 'ger', TRUE, FALSE);
                """);

            await using var source = NpgsqlDataSource.Create(cs);
            await using var sql = new SqlContext(source);
            await sql.BeginAsync(SqlAccessMode.ReadWrite);
            var replaced = (await new LogicContext(sql).ReadReplacedFilesAsync(new ReplacingAssetsData([2], false), default)).Single();
            await sql.CommitAsync();

            var profile = new QualityProfile("1", "Movies", ["Bluray-1080p", "WEBDL-1080p"], ["Bluray-1080p", "WEBDL-1080p"], true, "Bluray-1080p", null, null) { IsVideo = true, LanguageOrder = ["de"] };
            Assert.IsFalse(ReplacementLogic.Replaces(profile, [("de", null, true)], [], replaced));
            StringAssert.Contains(replaced.EarlierTracks, "null");
            Assert.AreEqual("[\"ger\", null]", (string)(await ScalarAsync(cs, """SELECT "LanguageEvidence" ->> 'Audio' FROM "StoredFileFormatEvidence" WHERE "StoredFileId" = 31"""))!);
        }

        [TestMethod]
        public async Task HouseholdChains_ARequestedFilmAlsoWantsTheMonitoredLanguages_ABookAndAnOwnChainDoNot()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(HouseholdChains_ARequestedFilmAlsoWantsTheMonitoredLanguages_ABookAndAnOwnChainDoNot));
            await new DatabaseBaseline(cs).StartAsync(CancellationToken.None);

            // Two profiles (German, Indonesian); the Indonesian one asked for a film (701), a book (702) and a film with its own chain (703).
            await ExecuteAsync(cs,
                """
                INSERT INTO "UiLocales" ("Id", "Locale", "Name") VALUES (91, 'de-DE', 'Deutsch'), (92, 'id', 'Indonesia') ON CONFLICT ("Locale") DO NOTHING;
                INSERT INTO "Accounts" ("Id", "Username", "Email", "DisplayName", "AccountRoleTypeId") VALUES (41, 'house_owner', 'house@example.test', 'Owner', 1), (42, 'second_owner', 'second@example.test', 'Second owner', 1);
                INSERT INTO "Profiles" ("Id", "OwnerAccountId", "DisplayName", "UiLocaleId") VALUES
                    (301, 41, 'Deutsch', (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'de-DE')), (302, 42, 'Indonesia', (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'id'));
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (41, 301), (42, 302);
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (901, 1, 'Film'), (902, 3, 'Book'), (903, 1, 'Own');
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (701, 901), (702, 902), (703, 903);
                INSERT INTO "WantedItemLanguageChains" ("WantedItemId", "FirstLanguage") VALUES (703, 'en');
                INSERT INTO "AcquisitionRequests" ("Id", "WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId", "AcquisitionRequestStatusTypeId", "DecidedByAccountId", "DecidedAt")
                SELECT 800 + "Id" - 900, "Id", 302, 42, (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'id'), 2, 41, now() FROM "Works" WHERE "Id" BETWEEN 901 AND 903;
                INSERT INTO "RequestTargets" ("AcquisitionRequestId", "WantedItemId") VALUES (801, 701), (802, 702), (803, 703);
                """);

            const string chains = """SELECT string_agg("WantedItemId" || ':' || languages, ' ' ORDER BY "WantedItemId") FROM (SELECT "WantedItemId", string_agg("FirstLanguage", ',' ORDER BY "Position") AS languages FROM "WantedItemChains" GROUP BY "WantedItemId") AS chains""";
            Assert.AreEqual("701:id,de 702:id 703:en", (string)(await ScalarAsync(cs, chains))!);

            // A disabled account's language is wanted no more, and the stored states are worked out again.
            async Task Enable(int account, bool isEnabled)
            {
                await ExecuteAsync(cs, $"""DELETE FROM "WantedStateRequests"; UPDATE "Accounts" SET "DisplayName" = "DisplayName" || '.' WHERE "Id" = {account};""");
                Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "WantedStateRequests" """));
                await ExecuteAsync(cs, $"""UPDATE "Accounts" SET "IsEnabled" = {isEnabled} WHERE "Id" = {account};""");
                Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "WantedStateRequests" """));
            }

            // The disabled account asked for the titles itself: the film wants only what the others read, the book nobody else wants keeps its language.
            await Enable(42, false);
            Assert.AreEqual("701:de 702:id 703:en", (string)(await ScalarAsync(cs, chains))!);
            await Enable(42, true);
            Assert.AreEqual("701:id,de 702:id 703:en", (string)(await ScalarAsync(cs, chains))!);
            await Enable(41, false);
            Assert.AreEqual("701:id 702:id 703:en", (string)(await ScalarAsync(cs, chains))!);

            // A fixed chain for monitored titles also follows the request.
            await ExecuteAsync(cs, """UPDATE "InstanceSettings" SET "MonitoredLanguageModeId" = 2, "MonitoredFirstLanguage" = 'ja';""");
            Assert.AreEqual("701:id,ja 702:id 703:en", (string)(await ScalarAsync(cs, chains))!);
        }

        // What the due search takes in every cycle (every two minutes) of one day, with a batch of `limit`; a target taken is searched, so it waits for its rhythm (a week).
        private static async Task<Dictionary<long, DateTime>> DueOverADayAsync(string cs, int limit, bool markSearched, int[]? perHour = null, int[]? perCycle = null)
        {
            var day = new DateTime(2026, 11, 6, 0, 0, 0, DateTimeKind.Utc);
            var taken = new Dictionary<long, DateTime>();

            // 720 cycles of the same query: pooled connections that keep it prepared, instead of a new connection planning it again each time.
            await using var source = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(cs) { Pooling = true, MaxAutoPrepare = 20 }.ConnectionString);
            for (var minute = 0; minute < 1440; minute += 2)
            {
                var now = day.AddMinutes(minute);
                await using var sql = new SqlContext(source);
                await sql.BeginAsync(SqlAccessMode.ReadOnly);
                var due = await new LogicContext(sql).ReadDueWantedItemsAsync(new WantedDueData(now, limit), default);
                await sql.CommitAsync();
                if (perCycle is not null) perCycle[minute / 2] = due.Count;
                foreach (var item in due)
                {
                    taken.TryAdd(item.WantedItemId, now);
                    if (perHour is not null) perHour[minute / 60]++;
                    if (markSearched)
                    {
                        await using var searched = source.CreateCommand("UPDATE \"WantedItems\" SET \"LastSearchedAt\" = @now, \"PeriodicSearchAt\" = @next WHERE \"Id\" = @id");
                        searched.Parameters.AddWithValue("now", now);
                        searched.Parameters.AddWithValue("next", now.AddDays(7));
                        searched.Parameters.AddWithValue("id", item.WantedItemId);
                        await searched.ExecuteNonQueryAsync();
                    }
                }
            }

            return taken;
        }

        [TestMethod]
        public async Task BookLanguages_AfterTheFeedUpdate_BooksSearchedBeforeWaitForTheRhythmOfSourcesWithoutAFeed_ABatchPerCycle()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(BookLanguages_AfterTheFeedUpdate_BooksSearchedBeforeWaitForTheRhythmOfSourcesWithoutAFeed_ABatchPerCycle));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 44).ToArray()).StartAsync(CancellationToken.None);

            // 300 books with a German file whose profiles also want Indonesian, searched daily before the update (each at its hour of the day).
            await ExecuteAsync(cs,
                """
                INSERT INTO "UiLocales" ("Id", "Locale", "Name") VALUES (91, 'de-DE', 'Deutsch'), (92, 'id', 'Indonesia') ON CONFLICT ("Locale") DO NOTHING;
                INSERT INTO "Accounts" ("Id", "Username", "Email", "DisplayName", "AccountRoleTypeId") VALUES (41, 'due_owner', 'due@example.test', 'Owner', 1), (42, 'second_owner', 'second@example.test', 'Second owner', 1);
                INSERT INTO "Profiles" ("Id", "OwnerAccountId", "DisplayName", "UiLocaleId") VALUES
                    (301, 41, 'Deutsch', (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'de-DE')), (302, 42, 'Indonesia', (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'id'));
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (41, 301), (42, 302);
                INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (1, 'Books', 3, '/books', FALSE);
                INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES (1, 'Books', 3, 1, 'books');
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") SELECT 1000 + number, 3, 'Book ' || number FROM generate_series(1, 300) AS number;
                INSERT INTO "WantedItems" ("Id", "WorkId", "LastSearchedAt", "NextSearchAt", "LastOutcomeKey")
                SELECT 1000 + number * 13, 1000 + number, '2026-11-05T00:00:00Z'::timestamptz + interval '1 minute' * (number * 13 % 1440), '2026-11-06T00:00:00Z'::timestamptz + interval '1 minute' * (number * 13 % 1440), 'no_candidates'
                FROM generate_series(1, 300) AS number;
                INSERT INTO "WorkEditions" ("Id", "WorkId") SELECT "Id", "Id" FROM "Works" WHERE "Id" > 1000;
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT "Id", "Id", "Id" FROM "Works" WHERE "Id" > 1000;
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") SELECT "Id", "Id", "Id", 3 FROM "Works" WHERE "Id" > 1000;
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "ReleaseLanguages", "ReleaseName")
                SELECT 1, 'book' || "Id" || '.epub', 1, now(), "Id", now(), '{de}', 'Book (DE) (epub)' FROM "Works" WHERE "Id" > 1000;
                """);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            // The update keeps each book's time, but for the sources without a feed only: nothing waits for an event search.
            Assert.AreEqual(300L, await ScalarAsync(cs, """SELECT count(*) FROM "WantedItems" WHERE "NextSearchAt" = 'infinity' AND "PeriodicSearchAt" IS NOT NULL AND "Id" > 1000"""));

            var perHour = new int[24];
            var perCycle = new int[720];
            var taken = await DueOverADayAsync(cs, limit: 5, markSearched: true, perHour, perCycle);

            // Every book comes round once in the day at its old moment, a batch (5) at most in a cycle, about 13 an hour: never all of them in the first cycles.
            Assert.AreEqual(300, taken.Count);
            Assert.IsLessThanOrEqualTo(5, perCycle.Max());
            Assert.IsLessThanOrEqualTo(20, perHour.Max(), string.Join(",", perHour));
            Assert.IsLessThanOrEqualTo(30, perCycle.Take(30).Sum());
        }

        [TestMethod]
        public async Task LanguageChains_UpgradeKeepsWhatEveryBookTargetFollowed_StripsLanguagesFromProfiles_AndMergesProfilesThatOnlyHadLanguages()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(LanguageChains_UpgradeKeepsWhatEveryBookTargetFollowed_StripsLanguagesFromProfiles_AndMergesProfilesThatOnlyHadLanguages));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 45).ToArray()).StartAsync(CancellationToken.None);

            // The book default, a profile that only had a language ("Deutsch": German, original as fallback), one that also differs in quality ("Englisch": English, no fallback, upgrades),
            // and targets: 801 on Deutsch, 802 on Englisch, 803 requested in Indonesian on the default, 804 nobody asked for, 805 on Deutsch with a request in Indonesian.
            await ExecuteAsync(cs,
                """
                INSERT INTO "UiLocales" ("Id", "Locale", "Name") VALUES (91, 'de-DE', 'Deutsch'), (92, 'id', 'Indonesia') ON CONFLICT ("Locale") DO NOTHING;
                INSERT INTO "Accounts" ("Id", "Username", "Email", "DisplayName", "AccountRoleTypeId") VALUES (41, 'chain_owner', 'chain@example.test', 'Owner', 1), (42, 'second_owner', 'second@example.test', 'Second owner', 1);
                INSERT INTO "Profiles" ("Id", "OwnerAccountId", "DisplayName", "UiLocaleId") VALUES
                    (301, 41, 'Deutsch', (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'de-DE')), (302, 42, 'Indonesia', (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'id'));
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (41, 301), (42, 302);
                INSERT INTO "AcquisitionProfiles" ("Id", "Name", "Definition")
                SELECT 20, 'Deutsch', "Definition" || '{"LanguageOrder":["de"],"LanguageFallback":"Original"}'::jsonb FROM "AcquisitionProfiles" WHERE "Id" = (SELECT "AcquisitionProfileId" FROM "AcquisitionProfileDefaults" WHERE "AcquisitionMediaKindId" = 4)
                UNION ALL
                SELECT 21, 'Englisch', "Definition" || '{"LanguageOrder":["en"],"LanguageFallback":"None","UpgradeAllowed":true}'::jsonb FROM "AcquisitionProfiles" WHERE "Id" = (SELECT "AcquisitionProfileId" FROM "AcquisitionProfileDefaults" WHERE "AcquisitionMediaKindId" = 4);
                INSERT INTO "AcquisitionProfileMediaKinds" ("AcquisitionProfileId", "AcquisitionMediaKindId") VALUES (20, 4), (21, 4);
                INSERT INTO "RequestRules" ("Name", "PeriodDays", "IsAutomaticApproval", "AcquisitionProfileIds") VALUES ('Languages', 30, TRUE, '{20,21}');
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (701, 3, 'On Deutsch'), (702, 3, 'On Englisch'), (703, 3, 'Requested'), (704, 3, 'Monitored'), (705, 3, 'Deutsch and requested'), (706, 3, 'Requested in Indonesian by a German profile');
                INSERT INTO "WantedItems" ("Id", "WorkId", "AcquisitionProfileId") VALUES (801, 701, 20), (802, 702, 21), (803, 703, NULL), (804, 704, NULL), (805, 705, 20), (806, 706, NULL);
                INSERT INTO "AcquisitionRequests" ("Id", "WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId", "AcquisitionRequestStatusTypeId", "DecidedByAccountId", "DecidedAt", "AcquisitionProfileId") VALUES
                    (901, 703, 302, 41, (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'id'), 2, 41, now(), NULL),
                    (902, 705, 302, 41, (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'id'), 2, 41, now(), 20),
                    (903, 706, 301, 41, (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'id'), 2, 41, now(), NULL);
                INSERT INTO "RequestTargets" ("AcquisitionRequestId", "WantedItemId") VALUES (901, 803), (902, 805), (903, 806);
                UPDATE "Profiles" SET "FirstContentLanguage" = 'de', "SecondContentLanguage" = 'en' WHERE "Id" = 301;
                """);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            // The profile that only had languages is gone and its targets, requests and rule follow the default; the other keeps its quality (upgrades) without languages.
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "AcquisitionProfiles" WHERE "Id" = 20"""));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "AcquisitionProfiles" WHERE "Id" = 21 AND "Definition" ->> 'UpgradeAllowed' = 'true' AND NOT ("Definition" ? 'LanguageOrder') AND NOT ("Definition" ? 'LanguageFallback')"""));
            Assert.AreEqual("801:- 802:21 805:-", (string)(await ScalarAsync(cs, """SELECT string_agg("Id" || ':' || coalesce("AcquisitionProfileId"::text, '-'), ' ' ORDER BY "Id") FROM "WantedItems" WHERE "Id" IN (801, 802, 805)"""))!);
            Assert.AreEqual("{21}", (string)(await ScalarAsync(cs, """SELECT "AcquisitionProfileIds"::text FROM "RequestRules" WHERE "Name" = 'Languages'"""))!);
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "AcquisitionRequests" WHERE "AcquisitionProfileId" IS NOT NULL"""));

            // What each target followed is written onto it: German with the original (801), English without the original (802); 805 keeps German and original too although a request asks for Indonesian.
            Assert.AreEqual("801:de::t 802:en::f 805:de::t", (string)(await ScalarAsync(cs,
                """SELECT string_agg("WantedItemId" || ':' || "FirstLanguage" || ':' || coalesce("SecondLanguage", '') || ':' || CASE WHEN "UsesOriginal" THEN 't' ELSE 'f' END, ' ' ORDER BY "WantedItemId") FROM "WantedItemLanguageChains" """))!);

            // The chains of a target: its own, else its requests' (the requester's chain), else every profile's first language (the default setting).
            Assert.AreEqual("801:de 802:en 803:id 804:de,id 805:de 806:id", (string)(await ScalarAsync(cs,
                """SELECT string_agg("WantedItemId" || ':' || languages, ' ' ORDER BY "WantedItemId") FROM (SELECT "WantedItemId", string_agg("FirstLanguage", ',' ORDER BY "Position") AS languages FROM "WantedItemChains" GROUP BY "WantedItemId") AS chains"""))!);

            // The language a request was made in survives, also where the requester's first content language is another (German): that request has no second language.
            Assert.AreEqual("id::t", (string)(await ScalarAsync(cs, """SELECT "FirstLanguage" || ':' || coalesce("SecondLanguage", '') || ':' || CASE WHEN "UsesOriginal" THEN 't' ELSE 'f' END FROM "WantedItemChains" WHERE "WantedItemId" = 806"""))!);

            // A fixed chain for titles nobody requested, and a chain of the requester that changed.
            await ExecuteAsync(cs, """UPDATE "InstanceSettings" SET "MonitoredLanguageModeId" = 2, "MonitoredFirstLanguage" = 'de', "MonitoredSecondLanguage" = 'en'; UPDATE "Profiles" SET "FirstContentLanguage" = 'id', "SecondContentLanguage" = 'en', "LanguageUsesOriginal" = FALSE WHERE "Id" = 302;""");
            Assert.AreEqual("de:en:t", (string)(await ScalarAsync(cs, """SELECT "FirstLanguage" || ':' || "SecondLanguage" || ':' || CASE WHEN "UsesOriginal" THEN 't' ELSE 'f' END FROM "WantedItemChains" WHERE "WantedItemId" = 804"""))!);
            Assert.AreEqual("id:en:f", (string)(await ScalarAsync(cs, """SELECT "FirstLanguage" || ':' || "SecondLanguage" || ':' || CASE WHEN "UsesOriginal" THEN 't' ELSE 'f' END FROM "WantedItemChains" WHERE "WantedItemId" = 803"""))!);
        }

        [TestMethod]
        public async Task LibraryTieIndexes_UpgradeKeepsTiesAndIndexesTheirMarkedRows()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(LibraryTieIndexes_UpgradeKeepsTiesAndIndexesTheirMarkedRows));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 21).ToArray()).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            await ExecuteAsync(cs,
                """
                UPDATE "Works" SET "MediaSubtypeId" = 1, "IsMediaSubtypeManual" = TRUE WHERE "Id" = 501;
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "CatalogNamespace") VALUES (502, 1, 'Plex Film', NULL), (503, 1, 'Catalog Film', 'tmdb_movie'),
                    (504, 1, 'Film on an offline NAS', NULL), (505, 2, 'Hidden relation', NULL), (506, 2, 'Hidden target', 'tvdb'), (507, 2, 'Episode groups', NULL),
                    (508, 2, 'Mapped by hand', NULL), (509, 2, 'Mapped automatically', NULL), (510, 1, 'Requested', NULL);
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (502, 'plex', '42'), (503, 'tmdb_movie', '603');
                WITH edition AS (INSERT INTO "WorkEditions" ("WorkId") VALUES (504) RETURNING "Id", "WorkId"),
                version AS (INSERT INTO "WorkVersions" ("WorkId", "WorkEditionId") SELECT "WorkId", "Id" FROM edition RETURNING "Id", "WorkId")
                INSERT INTO "MediaAssets" ("WorkId", "WorkVersionId", "MediaAssetTypeId") SELECT "WorkId", "Id", 1 FROM version;
                INSERT INTO "WorkRelations" ("WorkId", "RelatedWorkId", "WorkRelationTypeId", "SourceKey", "IsSuppressed") VALUES (505, 506, 1, 'tvdb', TRUE);
                INSERT INTO "WorkUnitGroups" ("WorkId", "Name", "FirstNumber", "LastNumber") VALUES (507, 'Arc', 1, 5);
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") VALUES (5081, 508, 1, 1), (5091, 509, 1, 1);
                INSERT INTO "WorkUnitExternalIdentities" ("WorkUnitId", "Namespace", "Value", "IsManual") VALUES (5081, 'anilist', '1', TRUE), (5091, 'anilist', '2', FALSE);
                INSERT INTO "AcquisitionRequests" ("WorkId", "RequestedByAccountId", "UiLocaleId") SELECT 510, 41, (SELECT min("Id") FROM "UiLocales");
                """);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);
            Assert.AreEqual(8L, await ScalarAsync(cs, """
                SELECT count(*) FROM pg_indexes
                WHERE indexname IN ('IX_WorkExternalIdentities_LibraryTie', 'IX_Works_ManualClass', 'IX_AcquisitionRequests_Work', 'IX_MediaProgress_Work', 'IX_Works_Detailed',
                    'IX_WorkMetadataFacts_Manual', 'IX_WorkRelations_PersonsEdit', 'IX_WorkUnitExternalIdentities_Manual')
                """));

            // A file record ties its Work also while its storage is offline; a hidden relation, episode groups and a season mapped by hand are a person's edits.
            CollectionAssert.AreEqual(new long[] { 501, 502, 504, 505, 506, 507, 508, 510 }, (long[])(await ScalarAsync(cs, """SELECT array_agg(DISTINCT "WorkId" ORDER BY "WorkId") FROM "WorkLibraryRelations" """))!);
            Assert.AreEqual(21, await ScalarAsync(cs, """SELECT "Version" FROM "DatabaseSchemaVersions" WHERE "Name" = '0021_library_tie_indexes'"""));
            Assert.AreEqual(DatabaseBaseline.CurrentVersion, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\""));
        }

        [TestMethod]
        public async Task MergeExternalWorks_UpgradeKeepsWhatPeopleMadeAsWorksAndDropsTheCache()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(MergeExternalWorks_UpgradeKeepsWhatPeopleMadeAsWorksAndDropsTheCache));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 20).ToArray()).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            await ExecuteAsync(cs,
                """
                UPDATE "Works" SET "Overview" = 'Own overview' WHERE "Id" = 501;
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (501, 'tmdb_movie', '603'), (501, 'imdb', 'tt0133093');
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle") VALUES (502, 2, 1, 'Frieren'), (503, 1, NULL, 'Library Remake');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (503, 'tmdb_movie', '605');
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") VALUES (5021, 502, 1, 1), (5022, 502, 1, 2);
                INSERT INTO "WorkUnitExternalIdentities" ("WorkUnitId", "Namespace", "Value") VALUES (5021, 'anilist', '154587'), (5022, 'anilist', '154588');
                INSERT INTO "WantedItems" ("WorkId") VALUES (503);
                INSERT INTO "ExternalWorks" ("Id", "Namespace", "Value", "MediaTypeId", "MediaSubtypeId", "Title", "OriginalTitle", "ReleaseYear", "Overview", "ImageUrl", "ImdbId", "Rating", "Votes",
                    "TrendingRank", "DetailedAt")
                VALUES
                    (1, 'tmdb_movie', '603', 1, NULL, 'Matrix', 'The Matrix', 1999, 'Catalog overview', 'https://image.test/603.jpg', 'tt0133093', 8.2, 500, 1, now()),
                    (2, 'tmdb_movie', '604', 1, NULL, 'Matrix Reloaded', 'The Matrix Reloaded', 2003, NULL, 'https://image.test/604.jpg', 'tt0234215', 7.0, 300, 2, now()),
                    (3, 'tmdb_movie', '605', 1, NULL, 'Remake Catalog', NULL, 2020, NULL, NULL, NULL, NULL, NULL, NULL, NULL),
                    (4, 'tmdb_movie', '606', 1, NULL, 'Same Imdb', NULL, 2001, NULL, NULL, 'tt0133093', NULL, NULL, NULL, NULL),
                    (5, 'anilist', '154587', 2, 1, 'Frieren Season 1', NULL, 2023, NULL, NULL, NULL, NULL, NULL, NULL, NULL),
                    (6, 'anilist', '154588', 2, 1, 'Frieren Season 2', NULL, 2026, NULL, NULL, NULL, NULL, NULL, NULL, NULL),
                    (7, 'anilist', '999001', 2, 1, 'Unmapped Anime', NULL, 2024, NULL, 'https://image.test/999001.jpg', NULL, 8.0, 100, 3, NULL),
                    (8, 'tmdb_movie', '700', 1, NULL, 'Unrelated', NULL, 2010, NULL, NULL, NULL, NULL, NULL, NULL, now());
                INSERT INTO "WorkRelations" ("Id", "WorkId", "RelatedWorkId", "ExternalWorkId", "WorkRelationTypeId", "SourceKey") VALUES
                    (1, 501, NULL, 2, 1, 'manual'),
                    (2, 501, 503, NULL, 9, 'tmdb'),
                    (3, 501, NULL, 3, 9, 'manual'),
                    (4, 503, NULL, 4, 11, 'tmdb'),
                    (5, 502, NULL, 5, 1, 'anilist'),
                    (6, 501, NULL, 6, 6, 'anilist'),
                    (7, 501, NULL, 7, 11, 'anilist');
                INSERT INTO "ExternalWorkFeeds" ("Id", "Key", "Namespace", "MediaTypeId", "DiscoverFeedTypeId", "Page", "RefreshedAt", "RetryAfter")
                VALUES (1, 'tmdb_movie/1/0/1/1//en', 'tmdb_movie', 1, 1, 1, now(), now() + interval '1 hour');
                INSERT INTO "ExternalWorkFeedItems" ("FeedId", "Position", "ExternalWorkId") VALUES (1, 1, 1), (1, 2, 8);
                UPDATE "ExternalWorkSyncs" SET "ListedOn" = '2026-10-01', "Cursor" = 5, "ChangesReadAt" = now(), "CompletedAt" = now();
                """);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            // A Work keeps its own fields and takes only the empty catalog fields of its entry; the trending rank is list state.
            // The later filter facts migration has every film read again.
            Assert.AreEqual(1L, await ScalarAsync(cs, """
                SELECT count(*) FROM "Works" WHERE "Id" = 501 AND "CanonicalTitle" = 'Kept Film' AND "Overview" = 'Own overview' AND "OriginalTitle" = 'The Matrix'
                    AND "ImageUrl" = 'https://image.test/603.jpg' AND "Rating" = 8.2 AND "Votes" = 500 AND "CatalogNamespace" = 'tmdb_movie' AND "TrendingRank" IS NULL AND "FetchedAt" IS NULL
                """));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "Works" WHERE "Id" = 503 AND "CanonicalTitle" = 'Library Remake' AND "CatalogNamespace" = 'tmdb_movie' AND "FetchedAt" IS NULL"""));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "Works" WHERE "Id" = 502 AND "CatalogNamespace" IS NULL"""), "A season's entry does not describe its series.");

            // Relation targets became minimal Works with their identity, and the relations name them.
            var reloaded = (long)(await ScalarAsync(cs, """SELECT "WorkId" FROM "WorkExternalIdentities" WHERE "Namespace" = 'tmdb_movie' AND "Value" = '604'"""))!;
            Assert.AreEqual(1L, await ScalarAsync(cs, $"""
                SELECT count(*) FROM "Works" WHERE "Id" = {reloaded} AND "MediaTypeId" = 1 AND "CanonicalTitle" = 'Matrix Reloaded' AND "OriginalTitle" = 'The Matrix Reloaded' AND "ReleaseYear" = 2003
                    AND "CatalogNamespace" = 'tmdb_movie' AND "DetailedAt" IS NULL AND "FetchedAt" IS NULL AND "Votes" = 300 AND "TrendingRank" IS NULL
                """));
            Assert.AreEqual("tt0234215", await ScalarAsync(cs, $"""SELECT "Value" FROM "WorkExternalIdentities" WHERE "WorkId" = {reloaded} AND "Namespace" = 'imdb'"""));
            Assert.AreEqual(reloaded, await ScalarAsync(cs, """SELECT "RelatedWorkId" FROM "WorkRelations" WHERE "Id" = 1 AND "SourceKey" = 'manual'"""));
            var unmapped = (long)(await ScalarAsync(cs, """SELECT "WorkId" FROM "WorkExternalIdentities" WHERE "Namespace" = 'anilist' AND "Value" = '999001'"""))!;
            Assert.AreEqual(1L, await ScalarAsync(cs, $"""
                SELECT count(*) FROM "Works" WHERE "Id" = {unmapped} AND "MediaTypeId" = 2 AND "MediaSubtypeId" = 1 AND "CatalogNamespace" = 'anilist' AND "DetailedAt" IS NULL AND "FetchedAt" IS NULL
                """));
            Assert.AreEqual(unmapped, await ScalarAsync(cs, """SELECT "RelatedWorkId" FROM "WorkRelations" WHERE "Id" = 7"""));
            Assert.AreEqual(502L, await ScalarAsync(cs, """SELECT "RelatedWorkId" FROM "WorkRelations" WHERE "Id" = 6"""), "A mapped anime season is its series.");
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "WorkRelations" WHERE "Id" = 5"""), "A relation to the Work's own season says nothing.");
            Assert.AreEqual("manual", await ScalarAsync(cs, """SELECT string_agg("SourceKey", ',') FROM "WorkRelations" WHERE "WorkId" = 501 AND "RelatedWorkId" = 503 AND "WorkRelationTypeId" = 9"""),
                "Of two relations that now say the same, a person's stays.");

            // An IMDb id another Work holds stays there; nothing is merged.
            var sameImdb = (long)(await ScalarAsync(cs, """SELECT "WorkId" FROM "WorkExternalIdentities" WHERE "Namespace" = 'tmdb_movie' AND "Value" = '606'"""))!;
            Assert.AreEqual(0L, await ScalarAsync(cs, $"""SELECT count(*) FROM "WorkExternalIdentities" WHERE "WorkId" = {sameImdb} AND "Namespace" = 'imdb'"""));
            Assert.AreEqual(501L, await ScalarAsync(cs, """SELECT "WorkId" FROM "WorkExternalIdentities" WHERE "Namespace" = 'imdb' AND "Value" = 'tt0133093'"""));
            Assert.AreEqual(sameImdb, await ScalarAsync(cs, """SELECT "RelatedWorkId" FROM "WorkRelations" WHERE "Id" = 4"""));

            // The rest of the cache is gone; feeds load again at once and the full sync starts over.
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "WorkExternalIdentities" WHERE "Value" IN ('700', '154587', '154588')"""));
            Assert.AreEqual(6L, await ScalarAsync(cs, """SELECT count(*) FROM "Works" """));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "ExternalWorkFeedItems" """));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "ExternalWorkFeeds" WHERE "RefreshedAt" IS NULL AND "RetryAfter" <= now()"""));
            Assert.AreEqual(3L, await ScalarAsync(cs, """
                SELECT count(*) FROM "ExternalWorkSyncs" WHERE "ListedOn" IS NULL AND "Cursor" IS NULL AND "ChangesReadAt" IS NULL AND "CompletedAt" IS NULL AND "RequestsPerMinute" > 0
                """), "TMDB films, AniList and TheTVDB's card of 0024; the TMDB series catalog went with 0023.");
            Assert.AreEqual(DBNull.Value, await ScalarAsync(cs, """SELECT to_regclass('"ExternalWorks"')::text"""));
            Assert.AreEqual(0L, await ScalarAsync(cs, """
                SELECT count(*) FROM information_schema.columns WHERE table_schema = current_schema() AND column_name = 'ExternalWorkId' AND table_name IN ('WorkRelations', 'ExternalWorkFeedItems')
                """));
            await ExecuteAsync(cs, $"""INSERT INTO "ExternalWorkFeedItems" ("FeedId", "Position", "WorkId", "SeasonNumber") VALUES (1, 1, 502, 1), (1, 2, 502, 2), (1, 3, {unmapped}, NULL)""");
            await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """INSERT INTO "ExternalWorkFeedItems" ("FeedId", "Position", "WorkId", "SeasonNumber") VALUES (1, 4, 502, 1)"""));

            // The library tie: a wanted Work and a person's relation are tied, a catalog title is not.
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(DISTINCT "WorkId") FROM "WorkLibraryRelations" WHERE "WorkId" = 503"""));
            Assert.AreEqual(1L, await ScalarAsync(cs, $"""SELECT count(DISTINCT "WorkId") FROM "WorkLibraryRelations" WHERE "WorkId" = {reloaded}"""));
            Assert.AreEqual(0L, await ScalarAsync(cs, $"""SELECT count(*) FROM "WorkLibraryRelations" WHERE "WorkId" = {unmapped}"""));
            Assert.AreEqual(20, await ScalarAsync(cs, """SELECT "Version" FROM "DatabaseSchemaVersions" WHERE "Name" = '0020_merge_external_works'"""));
            Assert.AreEqual(DatabaseBaseline.CurrentVersion, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\""));
        }

        [TestMethod]
        public async Task CatalogFilterFacts_UpgradeOnlyAddsColumns_KeepsEveryWork_AndHasTheCatalogsReadAgain()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(CatalogFilterFacts_UpgradeOnlyAddsColumns_KeepsEveryWork_AndHasTheCatalogsReadAgain));
            var options = Backup(folder.Path, out _);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 37).ToArray()).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            await ExecuteAsync(cs,
                """
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "CatalogNamespace", "Rating", "CountryOfOrigin", "Season", "SeasonYear", "FetchedAt", "DetailedAt")
                VALUES
                    (601, 1, NULL, 'Catalog Film', 'tmdb_movie', 8.2, 'US', NULL, NULL, now(), NULL),
                    (602, 2, 1, 'Catalog Anime', 'anilist', 8.4, 'JP', 4, 2023, now(), now());
                UPDATE "ExternalWorkSyncs" SET "ListedOn" = '2026-10-30', "Cursor" = 5000, "CompletedAt" = now() WHERE "Namespace" = 'anilist';
                UPDATE "ExternalWorkSyncs" SET "ListedOn" = '2026-10-30', "CompletedAt" = now() WHERE "Namespace" = 'tmdb_movie';
                """);
            var before = await ScalarAsync(cs, """SELECT count(*) FROM "Works" """);

            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            // Nothing is deleted and no existing value changes; the new facts start empty.
            Assert.AreEqual(before, await ScalarAsync(cs, """SELECT count(*) FROM "Works" """));
            Assert.AreEqual(3L, await ScalarAsync(cs, """
                SELECT count(*) FROM "Works"
                WHERE "CatalogFormatId" IS NULL AND "ReleaseStatusId" IS NULL AND "CatalogSourceId" IS NULL AND "Episodes" IS NULL AND "Chapters" IS NULL AND "Volumes" IS NULL
                    AND "DurationMinutes" IS NULL AND "GenreIds" = '{}' AND "TagIds" = '{}' AND "SiteIds" = '{}'
                """));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "Works" WHERE "Id" = 501 AND "CanonicalTitle" = 'Kept Film' AND "CatalogNamespace" IS NULL"""));
            Assert.AreEqual(1L, await ScalarAsync(cs, """
                SELECT count(*) FROM "Works" WHERE "Id" = 602 AND "CanonicalTitle" = 'Catalog Anime' AND "Rating" = 8.4 AND "CountryOfOrigin" = 'JP' AND "Season" = 4 AND "SeasonYear" = 2023
                    AND "FetchedAt" IS NOT NULL AND "DetailedAt" IS NOT NULL
                """));

            // Only the sync bookkeeping moves: TMDB's films are read again, AniList walks again from its start; both stay whole meanwhile.
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "Works" WHERE "Id" = 601 AND "CanonicalTitle" = 'Catalog Film' AND "Rating" = 8.2 AND "FetchedAt" IS NULL"""));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "ExternalWorkSyncs" WHERE "Namespace" = 'anilist' AND "ListedOn" IS NULL AND "Cursor" IS NULL AND "CompletedAt" IS NOT NULL"""));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "ExternalWorkSyncs" WHERE "Namespace" = 'tmdb_movie' AND "ListedOn" = '2026-10-30' AND "CompletedAt" IS NOT NULL"""));
            Assert.AreEqual(37, await ScalarAsync(cs, """SELECT "Version" FROM "DatabaseSchemaVersions" WHERE "Name" = '0037_catalog_filter_facts'"""));
        }

        [TestMethod]
        public async Task ContentLanguages_UpgradePreservesExistingProfilesWithoutInferringTheirPreferences()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(ContentLanguages_UpgradePreservesExistingProfilesWithoutInferringTheirPreferences));
            var options = Backup(folder.Path, out var backups);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 11).ToArray()).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            await ExecuteAsync(cs, """
                BEGIN;
                INSERT INTO "Profiles" ("Id", "OwnerAccountId", "DisplayName", "UiLocaleId")
                SELECT 501, 41, 'Kept profile', "Id" FROM "UiLocales" ORDER BY "Id" LIMIT 1;
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (41, 501);
                COMMIT;
                """);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);
            Assert.AreEqual("Kept profile", await ScalarAsync(cs, """SELECT "DisplayName" FROM "Profiles" WHERE "Id" = 501"""));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "Profiles" WHERE "Id" = 501 AND "FirstContentLanguage" IS NULL AND "SecondContentLanguage" IS NULL"""));
            Assert.AreEqual(DatabaseBaseline.CurrentVersion, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\""));
            Assert.AreEqual(1, Directory.GetDirectories(backups).Length);
        }

        [TestMethod]
        public async Task ProductionCompanionMigration_UpgradesTheFrozenBaselineWithBackup()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(ProductionCompanionMigration_UpgradesTheFrozenBaselineWithBackup));
            var options = Backup(folder.Path, out var backups);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);

            await new DatabaseBaseline(cs, options, tools, []).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            Assert.AreEqual(DatabaseBaseline.CurrentVersion, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\";"));
            Assert.AreEqual("Kept Film", await ScalarAsync(cs, "SELECT \"CanonicalTitle\" FROM \"Works\" WHERE \"Id\" = 501;"));
            Assert.AreEqual(1L, await ScalarAsync(cs, "SELECT count(*) FROM pg_tables WHERE tablename = 'PlaybackCompanionStates';"));
            Assert.AreEqual(1, Directory.GetDirectories(backups).Length);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task WantedProjection_Upgrade_PreservesDataAndRecordsTheReleaseMigration(bool fromFeedSchema)
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(WantedProjection_Upgrade_PreservesDataAndRecordsTheReleaseMigration) + fromFeedSchema);
            var options = Backup(folder.Path, out var backups);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, migrations: fromFeedSchema ? DatabaseBaseline.Migrations.Take(1).ToArray() : []).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            await ExecuteAsync(cs, "INSERT INTO \"WantedItems\" (\"WorkId\") VALUES (501);");
            if (fromFeedSchema)
                await ExecuteAsync(cs, """INSERT INTO "ExternalWorkFeeds" ("Key", "Namespace", "MediaTypeId", "DiscoverFeedTypeId", "Page") VALUES ('kept-feed', 'tmdb_movie', 1, 1, 1);""");

            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);

            Assert.AreEqual(DatabaseBaseline.CurrentVersion, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\";"));
            Assert.AreEqual(DatabaseBaseline.CurrentFingerprint, await ScalarAsync(cs, "SELECT \"Fingerprint\" FROM \"DatabaseSchemaVersions\" ORDER BY \"Version\" DESC LIMIT 1;"));
            Assert.AreEqual("Kept Film", await ScalarAsync(cs, "SELECT \"CanonicalTitle\" FROM \"Works\" WHERE \"Id\" = 501;"));
            Assert.AreEqual(1L, await ScalarAsync(cs, "SELECT count(*) FROM \"WantedItems\" WHERE \"WorkId\" = 501;"));
            Assert.AreEqual(0L, await ScalarAsync(cs, "SELECT count(*) FROM \"WantedBelowCutoff\";"));
            if (fromFeedSchema)
                Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "ExternalWorkFeeds" WHERE "Key" = 'kept-feed';"""));
            Assert.HasCount(1, Directory.GetDirectories(backups));
        }

        [TestMethod]
        public async Task Upgrade_NamingFromVersionEight_PreservesEditedVideoPatternsAndSeedsOtherMediaOnce()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(Upgrade_NamingFromVersionEight_PreservesEditedVideoPatternsAndSeedsOtherMediaOnce));
            var options = Backup(folder.Path, out var backups);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, options, tools, migrations: [.. DatabaseBaseline.Migrations.Where(migration => migration.Version <= 8)]).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, """
                UPDATE "NamingPatterns" SET "Pattern" = '{Title}/S{Season:00}/{Title} - S{Season:00}E{Episode:00} {ImdbId}', "Version" = 7 WHERE "MediaTypeId" = 2;
                UPDATE "NamingSettings" SET "ColonReplacementId" = 6, "CustomColonReplacement" = '~', "SpecialsFolder" = 'Extras - {ImdbId}', "Version" = 4 WHERE "MediaTypeId" = 2;
                """);
            var current = new DatabaseBaseline(cs, options, tools);
            await current.StartAsync(CancellationToken.None);
            await current.StartAsync(CancellationToken.None);
            Assert.AreEqual(2L, await ScalarAsync(cs, """SELECT count(*) FROM "NamingPatterns" WHERE "MediaTypeId" = 2 AND "Version" = 7 AND "Pattern" = '{Title}/S{Season:00}/{Title} - S{Season:00}E{Episode:00} {ImdbId}'"""));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "NamingSettings" WHERE "MediaTypeId" = 2 AND "Version" = 4 AND "SpecialsFolder" = 'Extras - {ImdbId}' AND "CustomColonReplacement" = '~' AND "RenamesFiles" = TRUE"""));
            Assert.AreEqual(5L, await ScalarAsync(cs, """SELECT count(*) FROM "NamingPatterns" WHERE "MediaTypeId" IN (3,6,7)"""));
            Assert.AreEqual(3L, await ScalarAsync(cs, """SELECT count(*) FROM "NamingSettings" WHERE "MediaTypeId" IN (3,6,7)"""));
            Assert.AreEqual(1, Directory.GetDirectories(backups).Length);
        }

        [TestMethod]
        public async Task Upgrade_ProductionFeedMigration_PreservesVersionOneDataAndBacksUpOnce()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(Upgrade_ProductionFeedMigration_PreservesVersionOneDataAndBacksUpOnce));
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            var options = Backup(folder.Path, out var backups);
            var current = new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null));
            await current.StartAsync(CancellationToken.None);
            await current.StartAsync(CancellationToken.None);
            Assert.AreEqual(DatabaseBaseline.CurrentVersion, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\""));
            Assert.AreEqual("Kept Film", await ScalarAsync(cs, "SELECT \"CanonicalTitle\" FROM \"Works\" WHERE \"Id\" = 501"));
            Assert.AreEqual(2L, await ScalarAsync(cs, "SELECT count(*) FROM information_schema.tables WHERE table_schema = current_schema() AND table_name IN ('ExternalWorkFeeds', 'ExternalWorkFeedItems')"));
            Assert.AreEqual(1, Directory.GetDirectories(backups).Length);
        }

        [TestMethod]
        public async Task Upgrade_FeedVersionTwoToCompanionVersionFour_PreservesFeedsAndCreatesCompanionSchema()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(Upgrade_FeedVersionTwoToCompanionVersionFour_PreservesFeedsAndCreatesCompanionSchema));
            var options = Backup(folder.Path, out var backups);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);

            CollectionAssert.AreEqual(Enumerable.Range(2, DatabaseBaseline.Migrations.Count).ToArray(), DatabaseBaseline.Migrations.Select(migration => migration.Version).ToArray(), "All production migrations must have unique contiguous numbers.");
            await new DatabaseBaseline(cs, options, tools, migrations: [DatabaseBaseline.Migrations[0]]).StartAsync(CancellationToken.None);
            Assert.AreEqual("0002_external_work_feeds", await ScalarAsync(cs,
                "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 2"));
            Assert.AreEqual(0L, await ScalarAsync(cs,
                "SELECT count(*) FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'PlaybackCompanionStates'"));
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);
            Assert.AreEqual("0003_wanted_present_asset_projection", await ScalarAsync(cs,
                "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 3"));
            Assert.AreEqual(DatabaseBaseline.CurrentVersion, await ScalarAsync(cs,
                "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\""));
            Assert.AreEqual(2L, await ScalarAsync(cs, "SELECT count(*) FROM information_schema.tables WHERE table_schema = current_schema() AND table_name IN ('AcquisitionSearchRuns', 'AcquisitionSearchTargets')"));
            Assert.AreEqual("0004_playback_companion", await ScalarAsync(cs,
                "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 4"));
            Assert.AreEqual("0005_sabnzbd_incomplete_paths", await ScalarAsync(cs,
                "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 5"));
            Assert.AreEqual("0006_torrent_sources", await ScalarAsync(cs,
                "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 6"));
            Assert.AreEqual("0007_download_cleanup_source_inventory", await ScalarAsync(cs,
                "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 7"));
            Assert.AreEqual("0008_browser_module", await ScalarAsync(cs,
                "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 8"));
            Assert.AreEqual("0009_pwa_main_profile_accent", await ScalarAsync(cs,
                "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 9"));
            Assert.AreEqual("0010_media_naming", await ScalarAsync(cs,
                "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 10"));
            Assert.AreEqual("0012_acquisition_search_jobs", await ScalarAsync(cs,
                "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 12"));
            Assert.AreEqual("0013_media_import_jobs", await ScalarAsync(cs,
                "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 13"));
            Assert.AreEqual("0014_keep_screen_on", await ScalarAsync(cs,
                "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 14"));
            Assert.AreEqual(1L, await ScalarAsync(cs,
                "SELECT count(*) FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'ProfilePlaybackPreferences' AND column_name = 'KeepScreenOn'"));
            Assert.AreEqual("0015_second_subtitle_language", await ScalarAsync(cs,
                "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 15"));
            Assert.AreEqual(1L, await ScalarAsync(cs,
                "SELECT count(*) FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'ProfilePlaybackPreferences' AND column_name = 'SecondSubtitleLanguage'"));
            Assert.AreEqual("0016_narou_source", await ScalarAsync(cs,
                "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 16"));
            Assert.AreEqual("Narou:syosetu", await ScalarAsync(cs,
                "SELECT type.\"Key\" || ':' || provider.\"Key\" FROM \"AcquisitionConnectionTypes\" AS type, \"Providers\" AS provider WHERE type.\"Id\" = 11 AND provider.\"Key\" = 'syosetu'"));
            Assert.AreEqual("0017_vpn_profiles", await ScalarAsync(cs,
                "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 17"));
            Assert.AreEqual(1L, await ScalarAsync(cs,
                "SELECT count(*) FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'VpnProfiles'"));
            Assert.AreEqual("0018_native_torrent", await ScalarAsync(cs,
                "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 18"));
            Assert.AreEqual("Torrent", await ScalarAsync(cs,
                "SELECT \"Key\" FROM \"AcquisitionConnectionTypes\" WHERE \"Id\" = 12"));
            Assert.AreEqual("0027_smart_pages_view", await ScalarAsync(cs,
                "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 27"));
            Assert.AreEqual("SmartPages", await ScalarAsync(cs,
                "SELECT \"Key\" FROM \"ReadingViewTypes\" WHERE \"Id\" = 3"));
            Assert.AreEqual(2L, await ScalarAsync(cs,
                "SELECT count(*) FROM information_schema.tables WHERE table_schema = current_schema() AND table_name IN ('MediaImportJobs','MediaImportJobRows')"));
            Assert.AreEqual(1L, await ScalarAsync(cs,
                "SELECT count(*) FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'PlaybackCompanionStates'"));
            Assert.AreEqual(2L, await ScalarAsync(cs,
                "SELECT count(*) FROM information_schema.tables WHERE table_schema = current_schema() AND table_name IN ('ExternalWorkFeeds','ExternalWorkFeedItems')"));
            await new DatabaseBaseline(cs, options, tools).StartAsync(CancellationToken.None);
            Assert.AreEqual(1, Directory.GetDirectories(backups).Length);
        }

        [TestMethod]
        public async Task Upgrade_AppliesNumberedMigrations_AfterABackup_KeepsData_AndIsConcurrencySafe()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(Upgrade_AppliesNumberedMigrations_AfterABackup_KeepsData_AndIsConcurrencySafe));
            var options = Backup(folder.Path, out var backups);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);

            // Version 1 with data and nothing pending: no backup.
            await new DatabaseBaseline(cs, options, tools, []).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            Assert.AreEqual(0, Directory.GetDirectories(backups).Length);

            DatabaseMigration[] migrations = [Probe(2, AddColumnAndTable)];
            await Task.WhenAll(new DatabaseBaseline(cs, options, tools, migrations).StartAsync(CancellationToken.None), new DatabaseBaseline(cs, options, tools, migrations).StartAsync(CancellationToken.None));

            Assert.AreEqual("Kept Film", await ScalarAsync(cs, "SELECT \"CanonicalTitle\" FROM \"Works\" WHERE \"Id\" = 501;"));
            Assert.AreEqual("migrated", await ScalarAsync(cs, "SELECT \"UpgradeNote\" FROM \"Works\" WHERE \"Id\" = 501;"));
            Assert.AreEqual(1L, await ScalarAsync(cs, "SELECT count(*) FROM \"Accounts\";"));
            Assert.AreEqual(1L, await ScalarAsync(cs, "SELECT count(*) FROM pg_tables WHERE tablename = 'UpgradeNotes';"));
            Assert.AreEqual(2, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\";"));
            Assert.AreEqual("0002_probe", await ScalarAsync(cs, "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 2;"));
            Assert.AreEqual(DatabaseBaseline.Fingerprint(2, migrations), await ScalarAsync(cs, "SELECT \"Fingerprint\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 2;"));

            // One backup, made before the migration (schema version 1); the second concurrent start found nothing pending.
            var backup = Assert.ContainsSingle(Directory.GetDirectories(backups));
            StringAssert.Contains(await File.ReadAllTextAsync(Path.Combine(backup, "backup.json")), "\"SchemaVersion\":1");
            Assert.IsTrue(File.Exists(Path.Combine(backup, BackupFiles.DumpName)));

            await new DatabaseBaseline(cs, options, tools, migrations).StartAsync(CancellationToken.None);
            Assert.AreEqual(1, Directory.GetDirectories(backups).Length);
        }

        [TestMethod]
        public async Task Upgrade_FailingMigration_RollsEverythingBack_KeepsTheBackup_AndRetries()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(Upgrade_FailingMigration_RollsEverythingBack_KeepsTheBackup_AndRetries));
            var options = Backup(folder.Path, out var backups);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, options, tools, []).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);

            var broken = new DatabaseBaseline(cs, options, tools, [Probe(2, AddColumnAndTable), Probe(3, "ALTER TABLE \"Works\" ADD COLUMN \"Broken\" int NOT NULL;")]);
            var failure = await Assert.ThrowsExactlyAsync<DatabaseUpgradeException>(() => broken.StartAsync(CancellationToken.None));
            Assert.AreEqual("0003_probe", failure.Migration);

            // Migration 2 ran inside the same transaction, yet none of it remains.
            Assert.AreEqual(1, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\";"));
            Assert.AreEqual(0L, await ScalarAsync(cs, "SELECT count(*) FROM pg_tables WHERE tablename = 'UpgradeNotes';"));
            Assert.AreEqual(0L, await ScalarAsync(cs, "SELECT count(*) FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'Works' AND column_name = 'UpgradeNote';"));
            Assert.AreEqual("Kept Film", await ScalarAsync(cs, "SELECT \"CanonicalTitle\" FROM \"Works\" WHERE \"Id\" = 501;"));
            Assert.AreEqual(1, Directory.GetDirectories(backups).Length);

            await new DatabaseBaseline(cs, options, tools, [Probe(2, AddColumnAndTable)]).StartAsync(CancellationToken.None);
            Assert.AreEqual(2, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\";"));
        }

        [TestMethod]
        public async Task Upgrade_FailedBackup_AbortsBeforeAnyMigration()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(Upgrade_FailedBackup_AbortsBeforeAnyMigration));
            var options = Backup(folder.Path, out var backups);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);

            var failing = new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, false), null), [Probe(2, AddColumnAndTable)]);
            var failure = await Assert.ThrowsExactlyAsync<DatabaseUpgradeException>(() => failing.StartAsync(CancellationToken.None));
            Assert.AreEqual("backup", failure.Migration);
            Assert.AreEqual(1, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\";"));
            Assert.AreEqual(0L, await ScalarAsync(cs, "SELECT count(*) FROM pg_tables WHERE tablename = 'UpgradeNotes';"));
            Assert.AreEqual(0, Directory.GetFileSystemEntries(backups).Length);
        }

        [TestMethod]
        [DataRow(7, 3, new[] { "update", "jularr-20261005-120000", "jularr-20261004-120000" })]
        [DataRow(5, 5, new[] { "update", "jularr-20261005-120000", "jularr-20261004-120000", "jularr-20261003-120000", "jularr-20261001-120000" })]
        public async Task Upgrade_UpdateBackup_PrunesAutomaticAndUpdateBackupsToTheLimitAndKeepsManualOnes(int storedKeep, int keep, string[] kept)
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(Upgrade_UpdateBackup_PrunesAutomaticAndUpdateBackupsToTheLimitAndKeepsManualOnes) + storedKeep);
            var options = Backup(folder.Path, out var backups);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Take(47).ToArray()).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, $"UPDATE \"InstanceSettings\" SET \"BackupKeep\" = {storedKeep};");
            WriteBackup(backups, "jularr-20261001-120000", "Automatic");
            WriteBackup(backups, "jularr-20261002-120000", "Manual");
            WriteBackup(backups, "jularr-20261003-120000", "Automatic");
            WriteBackup(backups, "jularr-20261004-120000", null);
            WriteBackup(backups, "jularr-20261005-120000", "Automatic");
            WriteBackup(backups, "jularr-20260901-120000", "Manual");
            Directory.CreateDirectory(Path.Combine(backups, "jularr-20261006-120000-left.partial"));

            // The update to 0049 lowers the old default of 7 to 3 (a chosen number stays), then prunes with it after its own backup.
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null)).StartAsync(CancellationToken.None);
            Assert.AreEqual((short)keep, await ScalarAsync(cs, "SELECT \"BackupKeep\" FROM \"InstanceSettings\";"));
            var listed = BackupFiles.List(backups);
            var update = listed[0];
            Assert.AreEqual(BackupKindType.Update, update.Kind);
            CollectionAssert.AreEqual(kept.Select(name => name == "update" ? update.Name : name).ToArray(), listed.Where(item => item.Kind != BackupKindType.Manual).Select(item => item.Name).ToArray());
            CollectionAssert.AreEqual(new[] { "jularr-20261002-120000", "jularr-20260901-120000" }, listed.Where(item => item.Kind == BackupKindType.Manual).Select(item => item.Name).ToArray());
            Assert.AreEqual(BackupKindType.Automatic, listed.Single(item => item.Name == "jularr-20261004-120000").Kind, "A backup without a kind counts as automatic.");
            Assert.IsEmpty(Directory.GetDirectories(backups, "*.partial"));
        }

        [TestMethod]
        public async Task Upgrade_PruningFails_StillStartsWithTheUpdateAndKeepsEveryBackup()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(Upgrade_PruningFails_StillStartsWithTheUpdateAndKeepsEveryBackup));
            var options = Backup(folder.Path, out var backups);
            await new DatabaseBaseline(cs).StartAsync(CancellationToken.None);
            foreach (var day in Enumerable.Range(1, 5))
            {
                WriteBackup(backups, $"jularr-202610{day:00}-120000", "Automatic");
            }

            // The keep limit cannot be read after this migration; the update stays applied and nothing is removed.
            var next = new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null),
                [.. DatabaseBaseline.Migrations, Probe(DatabaseBaseline.CurrentVersion + 1, "ALTER TABLE \"InstanceSettings\" RENAME COLUMN \"BackupKeep\" TO \"BackupKeepProbe\";")]);
            await next.StartAsync(CancellationToken.None);
            Assert.AreEqual(DatabaseBaseline.CurrentVersion + 1, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\";"));
            Assert.AreEqual(6, BackupFiles.List(backups).Count);
        }

        // A finished backup folder as BackupFiles writes it; a null kind is a manifest from before kinds were recorded.
        internal static void WriteBackup(string root, string name, string? kind)
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
            File.WriteAllText(Path.Combine(folder, BackupFiles.DumpName), "PGDMP");
            File.WriteAllText(Path.Combine(folder, "backup.json"), "{\"SchemaFingerprint\":\"" + BackupFiles.SchemaFingerprint + "\",\"CreatedAt\":\"2026-10-01T12:00:00Z\""
                + (kind is null ? "" : ",\"Kind\":\"" + kind + "\"") + "}");
        }

        [TestMethod]
        public async Task Upgrade_ChangedChecksumOfAnAppliedMigration_RefusesToStart()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(Upgrade_ChangedChecksumOfAnAppliedMigration_RefusesToStart));
            var options = Backup(folder.Path, out var backups);
            var tools = Tools(cs, FakeDump(folder.Path, true), null);
            await new DatabaseBaseline(cs, options, tools, []).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            await new DatabaseBaseline(cs, options, tools, [Probe(2, AddColumnAndTable)]).StartAsync(CancellationToken.None);

            var edited = new DatabaseBaseline(cs, options, tools, [Probe(2, AddColumnAndTable + "\n-- edited after it was applied")]);
            var failure = await Assert.ThrowsExactlyAsync<DatabaseUpgradeException>(() => edited.StartAsync(CancellationToken.None));
            Assert.AreEqual("0002_probe", failure.Migration);
            StringAssert.Contains(failure.Message, "checksum");
            Assert.AreEqual("history_mismatch", failure.Code);
            Assert.AreEqual("Kept Film", await ScalarAsync(cs, "SELECT \"CanonicalTitle\" FROM \"Works\" WHERE \"Id\" = 501;"));
            Assert.AreEqual(1, Directory.GetDirectories(backups).Length);
        }

        // A database of the baseline from before the version table existed: complete, so it is marked version 1 and keeps its data; no backup (nothing to migrate).
        [TestMethod]
        public async Task LegacyBaselineDatabase_WithoutVersionTable_IsMarkedVersionOne_WithoutABackup()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(LegacyBaselineDatabase_WithoutVersionTable_IsMarkedVersionOne_WithoutABackup));
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, "UPDATE \"InstanceSettings\" SET \"Name\" = 'legacy'; DROP TABLE \"DatabaseSchemaVersions\";");

            var legacy = new DatabaseBaseline(cs, new BackupOptions { Path = folder.Path }, migrations: []);
            await legacy.StartAsync(CancellationToken.None);
            Assert.AreEqual("legacy", await ScalarAsync(cs, "SELECT \"Name\" FROM \"InstanceSettings\";"));
            Assert.AreEqual(1, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\";"));
            Assert.AreEqual("baseline", await ScalarAsync(cs, "SELECT \"Name\" FROM \"DatabaseSchemaVersions\" WHERE \"Version\" = 1;"));
            Assert.AreEqual(0, Directory.GetFileSystemEntries(folder.Path).Length);
            Assert.AreEqual(0L, await ScalarAsync(cs, "SELECT count(*) FROM pg_namespace WHERE nspname = 'jularr_baseline_check';"));

            await legacy.StartAsync(CancellationToken.None);
            Assert.AreEqual(1L, await ScalarAsync(cs, "SELECT count(*) FROM \"DatabaseSchemaVersions\";"));
        }

        [TestMethod]
        public async Task LegacyBaselineDatabase_WithAMissingColumn_IsRefusedAndNothingIsRecorded()
        {
            var cs = TestPostgres.ResolveConnectionString(nameof(LegacyBaselineDatabase_WithAMissingColumn_IsRefusedAndNothingIsRecorded));
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, "DROP TABLE \"DatabaseSchemaVersions\"; ALTER TABLE \"InstanceSettings\" DROP COLUMN \"Name\" CASCADE;");
            var error = await Assert.ThrowsExactlyAsync<DatabaseUpgradeException>(() => new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None));
            StringAssert.Contains(error.Message, "InstanceSettings.Name");
            Assert.AreEqual(0L, await ScalarAsync(cs, "SELECT count(*) FROM pg_tables WHERE tablename = 'DatabaseSchemaVersions';"));
        }

        [TestMethod]
        public async Task CoverFileTriedMigration_AddsTheColumn_AndKeepsTheStoredCovers()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(CoverFileTriedMigration_AddsTheColumn_AndKeepsTheStoredCovers));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            await ExecuteAsync(cs, "INSERT INTO \"WorkCovers\" (\"WorkId\", \"CoverKindId\", \"SourceUrl\", \"FailedAt\") VALUES (501, 1, 'https://coverartarchive.org/release-group/x/front-500', now());");

            var sql = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0064_cover_file_tried.sql"));
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, sql)]).StartAsync(CancellationToken.None);
            Assert.AreEqual(1L, await ScalarAsync(cs, "SELECT count(*) FROM \"WorkCovers\" WHERE \"WorkId\" = 501 AND \"FileTriedAt\" IS NULL AND \"FailedAt\" IS NOT NULL;"));
        }

        [TestMethod]
        public async Task DownloadsWithoutWorkMigration_LetsAReleaseNameNoWantedItem_AndKeepsTheReleases()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(DownloadsWithoutWorkMigration_LetsAReleaseNameNoWantedItem_AndKeepsTheReleases));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            await ExecuteAsync(cs, "INSERT INTO \"WantedItems\" (\"Id\", \"WorkId\") VALUES (601, 501); INSERT INTO \"AcquisitionReleases\" (\"WantedItemId\", \"ReleaseIdentity\", \"Title\", \"AcquisitionReleaseStatusTypeId\") VALUES (601, '1:a', 'A.Release', 1);");

            var sql = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0067_downloads_without_work.sql"));
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, sql)]).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, "INSERT INTO \"AcquisitionReleases\" (\"WantedItemId\", \"ReleaseIdentity\", \"Title\", \"AcquisitionReleaseStatusTypeId\") VALUES (NULL, '1:a', 'A.Release', 1), (NULL, '1:a', 'A.Release', 1);");
            Assert.AreEqual(1L, await ScalarAsync(cs, "SELECT count(*) FROM \"AcquisitionReleases\" WHERE \"WantedItemId\" = 601;"));
            Assert.AreEqual(2L, await ScalarAsync(cs, "SELECT count(*) FROM \"AcquisitionReleases\" WHERE \"WantedItemId\" IS NULL;"));
        }

        [TestMethod]
        public async Task StorageMountIdentityMigration_AddsAnEmptyIdentity_AndKeepsTheConnections()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(StorageMountIdentityMigration_AddsAnEmptyIdentity_AndKeepsTheConnections));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, "INSERT INTO \"StorageMounts\" (\"Name\", \"StorageProtocolTypeId\", \"SharePath\", \"IsReadOnly\") VALUES ('media', 3, '/media', FALSE);");

            var sql = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0068_storage_mount_identity.sql"));
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, sql)]).StartAsync(CancellationToken.None);
            Assert.AreEqual(1L, await ScalarAsync(cs, "SELECT count(*) FROM \"StorageMounts\" WHERE \"Name\" = 'media' AND \"FilesystemIdentity\" IS NULL;"));
            await ExecuteAsync(cs, "UPDATE \"StorageMounts\" SET \"FilesystemIdentity\" = 'nfs4:AB' WHERE \"Name\" = 'media';");
        }

        [TestMethod]
        public async Task RedownloadFailedMigration_SwitchesItOn_AndKeepsTheSettings()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(RedownloadFailedMigration_SwitchesItOn_AndKeepsTheSettings));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, "UPDATE \"InstanceSettings\" SET \"WantedSearchIntervalMinutes\" = 7 WHERE \"Id\" = 1;");

            var sql = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0069_redownload_failed.sql"));
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, sql)]).StartAsync(CancellationToken.None);
            Assert.AreEqual(true, await ScalarAsync(cs, "SELECT \"RedownloadFailed\" FROM \"InstanceSettings\" WHERE \"Id\" = 1;"));
            Assert.AreEqual((short)7, await ScalarAsync(cs, "SELECT \"WantedSearchIntervalMinutes\" FROM \"InstanceSettings\" WHERE \"Id\" = 1;"));
        }

        [TestMethod]
        public async Task PlayOnTvMigration_AddsEmptyLaunchTables_AndKeepsTheSessions()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(PlayOnTvMigration_AddsEmptyLaunchTables_AndKeepsTheSessions));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            // Launches link to remote grants, which the earlier companion migration adds.
            await ExecuteAsync(cs, await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0004_playback_companion.sql")));
            var sessions = await ScalarAsync(cs, "SELECT count(*) FROM \"AccountSessions\";");

            var sql = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0070_play_on_tv.sql"));
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, sql)]).StartAsync(CancellationToken.None);
            Assert.AreEqual(0L, await ScalarAsync(cs, "SELECT count(*) FROM \"PlaybackLaunchTargets\";"));
            Assert.AreEqual(0L, await ScalarAsync(cs, "SELECT count(*) FROM \"PlaybackLaunches\";"));
            Assert.AreEqual(sessions, await ScalarAsync(cs, "SELECT count(*) FROM \"AccountSessions\";"));
        }

        [TestMethod]
        public async Task LegacyBaselineDatabase_WithAPendingMigration_BacksUpThenMarksVersionOneAndMigrates()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(LegacyBaselineDatabase_WithAPendingMigration_BacksUpThenMarksVersionOneAndMigrates));
            var options = Backup(folder.Path, out var backups);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            await ExecuteAsync(cs, "DROP TABLE \"DatabaseSchemaVersions\";");

            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, AddColumnAndTable)]).StartAsync(CancellationToken.None);
            Assert.AreEqual(2L, await ScalarAsync(cs, "SELECT count(*) FROM \"DatabaseSchemaVersions\";"));
            Assert.AreEqual("migrated", await ScalarAsync(cs, "SELECT \"UpgradeNote\" FROM \"Works\" WHERE \"Id\" = 501;"));
            Assert.AreEqual(1, Directory.GetDirectories(backups).Length);
        }

        [TestMethod]
        public async Task DatabaseUpgrade_FailedUpdate_IsReturnedForTheMaintenancePage_AndACurrentDatabaseReturnsNull()
        {
            var cs = TestPostgres.ResolveConnectionString(nameof(DatabaseUpgrade_FailedUpdate_IsReturnedForTheMaintenancePage_AndACurrentDatabaseReturnsNull));
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);

            // Without a backup tool the pending migration cannot start.
            using var failing = new ServiceCollection().AddLogging()
                .AddSingleton(new DatabaseBaseline(cs, new BackupOptions(), null, [Probe(2, "SELECT 1;")])).BuildServiceProvider();
            var failure = await DatabaseUpgrade.RunAsync(failing);
            Assert.AreEqual("backup", failure!.Migration);
            Assert.AreEqual(1, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\";"));

            using var current = new ServiceCollection().AddLogging().AddSingleton(new DatabaseBaseline(cs, migrations: [])).BuildServiceProvider();
            Assert.IsNull(await DatabaseUpgrade.RunAsync(current));
        }

        // The maintenance page is self-contained (the 503 server serves no asset), names the failed step in German, never the reason (SQL, paths).
        [TestMethod]
        public void MaintenancePage_IsSelfContained_AndNamesTheMigration_WithoutTheReason()
        {
            var page = DatabaseMaintenance.Page(new DatabaseUpgradeFailure("0002_<script>", "relation \"Works\" secret detail"));
            StringAssert.Contains(page, "Datenbank-Update fehlgeschlagen");
            StringAssert.Contains(page, "Die Datenbank-Änderung 0002_&lt;script&gt; ist fehlgeschlagen und wurde zurückgenommen.");
            StringAssert.Contains(page, "Starte die vorherige Version wieder");
            StringAssert.Contains(page, "data-error-code=\"503\"");
            StringAssert.Contains(page, "<style>");
            StringAssert.Contains(page, "<svg");
            Assert.DoesNotContain("secret detail", page);
            Assert.DoesNotContain("<script>", page);
            Assert.DoesNotContain("<link", page);
            Assert.DoesNotContain("src=", page);
            Assert.DoesNotContain("http-equiv", page);
        }

        [TestMethod]
        public void MaintenancePage_NamesTheStep_ForBackupAndBaseline()
        {
            var backup = DatabaseMaintenance.Page(new DatabaseUpgradeFailure("backup", "reason"));
            StringAssert.Contains(backup, "Die Sicherung vor dem Update ist fehlgeschlagen. Es wurde nichts geändert.");
            Assert.DoesNotContain("Datenbank-Änderung", backup);
            Assert.DoesNotContain("class=\"hint\"", backup);

            var baseline = DatabaseMaintenance.Page(new DatabaseUpgradeFailure("baseline 0001_x", "reason"));
            StringAssert.Contains(baseline, "Die Datenbank passt nicht zu dem, was diese Version erwartet.");
            Assert.DoesNotContain("0001_x", baseline);
        }

        [TestMethod]
        public void MaintenancePage_ShowsTheHint_ForAKnownCode_AndNeverTheMessage()
        {
            var full = DatabaseMaintenance.Page(new DatabaseUpgradeFailure("backup", "pg_dump: /var/secret/path: No space left", "backup_disk_full"));
            StringAssert.Contains(full, "Auf dem Datenträger ist nicht genug Platz für die Sicherung.");
            Assert.DoesNotContain("/var/secret/path", full);

            var unknown = DatabaseMaintenance.Page(new DatabaseUpgradeFailure("backup", "reason", "<b>unknown</b>"));
            Assert.DoesNotContain("class=\"hint\"", unknown);
            Assert.DoesNotContain("unknown", unknown);
        }

        // A refusal (nothing ran, nothing was rolled back) must not get the "change X failed and was rolled back" sentence or its advice.
        [TestMethod]
        public void MaintenancePage_ARefusalWithACode_NeverSaysAMigrationWasRolledBack()
        {
            foreach (var (code, text, todo) in new[]
            {
                ("database_newer", "gehört zu einer neueren Version", "Starte die neuere Version wieder"),
                ("history_mismatch", "passen nicht zu dieser Version", "zuletzt aktualisiert hat"),
                ("changed_during_backup", "während der Sicherung", "nur ein Jularr"),
                ("database_unreachable", "Die Datenbank ist nicht erreichbar", "JULARR_DB"),
                ("database_error", "unerwartet", "Grund aus dem Log"),
                ("install_failed", "Die erste Einrichtung der Datenbank ist fehlgeschlagen", "Es gibt keine vorherige Version")
            })
            {
                var page = DatabaseMaintenance.Page(new DatabaseUpgradeFailure("version 9", "reason", code));
                StringAssert.Contains(page, text);
                StringAssert.Contains(page, todo);
                Assert.DoesNotContain("zurückgenommen", page);
                Assert.DoesNotContain("version 9", page);
                Assert.DoesNotContain("Starte die vorherige Version wieder", page);
                StringAssert.Contains(page, "data-error-code=\"503\"");
            }
        }

        // Every request to the status listener builds a page: the catalogs are parsed once, not per lookup.
        [TestMethod]
        public void MaintenancePage_ReadsTheCatalogsOnce()
        {
            var first = DatabaseMaintenance.GermanTexts;
            DatabaseMaintenance.Page(new DatabaseUpgradeFailure("0002_x", "reason"));
            DatabaseMaintenance.Page(new DatabaseUpgradeFailure("backup", "reason"));
            Assert.IsGreaterThan(1000, first.Count);
            Assert.AreSame(first, DatabaseMaintenance.GermanTexts);
        }

        // Nothing listens on the port: the start waits a moment, then reports a failure the page can show, instead of an unhandled exception.
        [TestMethod]
        public async Task Upgrade_AnUnreachableDatabase_IsRetriedThenReportedWithItsCode()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            var cs = $"Host=127.0.0.1;Port={port};Username=u;Password=p;Database=d;Timeout=2";
            var baseline = new DatabaseBaseline(cs, migrations: []) { ConnectRetryFor = TimeSpan.FromMilliseconds(300), ConnectRetryDelay = TimeSpan.FromMilliseconds(50) };
            using var services = new ServiceCollection().AddLogging().AddSingleton(baseline).BuildServiceProvider();
            var clock = Stopwatch.StartNew();
            var failure = await DatabaseUpgrade.RunAsync(services);
            Assert.AreEqual("database_unreachable", failure!.Code);
            Assert.AreEqual("database", failure.Migration);
            Assert.IsGreaterThanOrEqualTo(250, clock.ElapsedMilliseconds);
        }

        // Any other exception (not a DatabaseUpgradeException) is a failure for the page too; only the caller's own cancel passes through.
        [TestMethod]
        public async Task Upgrade_AnyOtherException_BecomesAFailure_AndOnlyTheCallersCancelPassesThrough()
        {
            using var failing = new ServiceCollection().AddLogging().AddSingleton<DatabaseBaseline>(new ThrowingBaseline(new InvalidOperationException("secret detail"))).BuildServiceProvider();
            var failure = await DatabaseUpgrade.RunAsync(failing);
            Assert.AreEqual("database", failure!.Migration);
            Assert.AreEqual("database_error", failure.Code);
            var page = DatabaseMaintenance.Page(failure);
            Assert.DoesNotContain("secret detail", page);

            using var source = new CancellationTokenSource();
            await source.CancelAsync();
            using var cancelled = new ServiceCollection().AddLogging().AddSingleton<DatabaseBaseline>(new ThrowingBaseline(new OperationCanceledException(source.Token))).BuildServiceProvider();
            await Assert.ThrowsAsync<OperationCanceledException>(() => DatabaseUpgrade.RunAsync(cancelled, source.Token));
        }

        private sealed class ThrowingBaseline(Exception exception) : DatabaseBaseline("Host=127.0.0.1", migrations: [])
        {
            public override Task StartAsync(CancellationToken cancellationToken) => Task.FromException(exception);
        }

        [TestMethod]
        public async Task Upgrade_ARejectedSignIn_IsNotRetried()
        {
            var admin = TestPostgres.ResolveConnectionString(nameof(Upgrade_ARejectedSignIn_IsNotRetried));
            var cs = new Npgsql.NpgsqlConnectionStringBuilder(admin) { Password = "not-the-password" }.ConnectionString;
            var baseline = new DatabaseBaseline(cs, migrations: []) { ConnectRetryFor = TimeSpan.FromSeconds(30), ConnectRetryDelay = TimeSpan.FromSeconds(10) };
            using var services = new ServiceCollection().AddLogging().AddSingleton(baseline).BuildServiceProvider();
            var clock = Stopwatch.StartNew();
            var failure = await DatabaseUpgrade.RunAsync(services);
            Assert.AreEqual("database_unreachable", failure!.Code);
            Assert.IsLessThan(8000, clock.ElapsedMilliseconds);
        }

        [TestMethod]
        public void BackupFolder_AChosenFolderThatIsGone_IsUnusable_TheDefaultMayBeCreated()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var gone = Path.Combine(folder.Path, "unmounted");
            var defaultFolder = Path.Combine(folder.Path, "default");
            Assert.IsTrue(BackupFiles.IsUnusableChoice(gone, defaultFolder));
            Assert.IsFalse(BackupFiles.IsUnusableChoice(defaultFolder + Path.DirectorySeparatorChar, defaultFolder));
            Directory.CreateDirectory(gone);
            Assert.IsFalse(BackupFiles.IsUnusableChoice(gone, defaultFolder));
            Assert.IsTrue(BackupFiles.IsUnusableChoice("relative/folder", defaultFolder));
        }

        [TestMethod]
        public async Task Upgrade_AChosenBackupFolderThatIsGone_StopsBeforeTheBackup_AndCreatesNothing()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(Upgrade_AChosenBackupFolderThatIsGone_StopsBeforeTheBackup_AndCreatesNothing));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), []).StartAsync(CancellationToken.None);
            var gone = Path.Combine(folder.Path, "unmounted", "backups");
            await ExecuteAsync(cs, "ALTER TABLE \"InstanceSettings\" ADD COLUMN \"BackupPath\" varchar(500) NULL; UPDATE \"InstanceSettings\" SET \"BackupPath\" = '" + gone + "' WHERE \"Id\" = 1;");

            var failure = await Assert.ThrowsExactlyAsync<DatabaseUpgradeException>(() =>
                new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, AddColumnAndTable)]).StartAsync(CancellationToken.None));
            Assert.AreEqual("backup", failure.Migration);
            Assert.AreEqual("backup_folder_unusable", failure.Code);
            Assert.IsFalse(Directory.Exists(Path.GetDirectoryName(gone)));
            Assert.AreEqual(1, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\";"));
            StringAssert.Contains(DatabaseMaintenance.Page(new DatabaseUpgradeFailure(failure.Migration, failure.Reason, failure.Code)), "Sicherungsordner");
        }

        [TestMethod]
        public async Task Upgrade_ADatabaseOfANewerRelease_IsRefusedWithTheNewerCode()
        {
            var cs = TestPostgres.ResolveConnectionString(nameof(Upgrade_ADatabaseOfANewerRelease_IsRefusedWithTheNewerCode));
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, "INSERT INTO \"DatabaseSchemaVersions\" (\"Version\", \"Name\", \"Fingerprint\") VALUES (2, '0002_future', repeat('a', 64));");
            var failure = await Assert.ThrowsExactlyAsync<DatabaseUpgradeException>(() => new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None));
            Assert.AreEqual("database_newer", failure.Code);
        }

        [TestMethod]
        public async Task MaintenanceHost_AnswersEveryRequestWith503AndThePage()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            using var stop = new CancellationTokenSource();
            var host = DatabaseMaintenance.RunAsync(["--urls", "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture)], new DatabaseUpgradeFailure("0002_probe", "reason"), stop.Token);
            try
            {
                using var client = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture)) };
                HttpResponseMessage? response = null;
                for (var attempt = 0; attempt < 50 && response is null; attempt++)
                {
                    try
                    {
                        response = await client.GetAsync("/Admin/Works");
                    }
                    catch (HttpRequestException)
                    {
                        await Task.Delay(100);
                    }
                }

                Assert.AreEqual(HttpStatusCode.ServiceUnavailable, response!.StatusCode);
                StringAssert.Contains(await response.Content.ReadAsStringAsync(), "0002_probe");
                Assert.AreEqual(HttpStatusCode.ServiceUnavailable, (await client.PostAsync("/api/anything", new StringContent(""))).StatusCode);
            }
            finally
            {
                await stop.CancelAsync();
                await host;
            }
        }

        // The frozen baseline (schema version 1): after the release freeze a changed database/*.sql fails here; schema changes are new migrations.
        [TestMethod]
        public void Baseline_MatchesTheFrozenHash()
        {
            var database = Path.Combine(RepositoryRoot(), "database");
            var content = new StringBuilder();
            foreach (var name in DatabaseBaseline.Baselines)
            {
                content.Append(name).Append('\n').Append(File.ReadAllText(Path.Combine(database, name + ".sql")).Replace("\r\n", "\n", StringComparison.Ordinal));
            }

            var actual = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content.ToString())));
            var frozen = File.ReadAllText(Path.Combine(database, "baseline.sha256")).Trim();
            Assert.AreEqual(frozen, actual, "The baseline database/*.sql changed after the release freeze. Add a numbered migration database/migrations/NNNN_short_name.sql instead (docs/DEVELOPMENT.md); node scripts/freeze-baseline.mjs is for releases only.");
            Assert.AreEqual(frozen, DatabaseBaseline.Fingerprint(1, []), "The embedded baselines differ from database/*.sql.");

            // Every baseline file is part of the hash.
            CollectionAssert.AreEquivalent(DatabaseBaseline.Baselines.Select(name => name + ".sql").ToArray(), Directory.GetFiles(database, "*.sql").Select(file => Path.GetFileName(file)).ToArray());
        }

        // A migration file that is not embedded (or misnamed) would silently never run.
        [TestMethod]
        public async Task BaseSessionMigration_KeepsTheSessions_AndEveryRowHasExactlyOneProof()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(BaseSessionMigration_KeepsTheSessions_AndEveryRowHasExactlyOneProof));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            await ExecuteAsync(cs, "INSERT INTO \"AccountSessions\" (\"AccountId\", \"TokenHash\", \"ExpiresAt\") VALUES (41, decode(repeat('0a', 32), 'hex'), now() + interval '1 day');");

            var sql = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0076_account_sessions_base.sql"));
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, sql)]).StartAsync(CancellationToken.None);
            Assert.AreEqual(1L, await ScalarAsync(cs, "SELECT count(*) FROM \"AccountSessions\" WHERE \"TokenHash\" IS NOT NULL AND \"BaseSessionId\" IS NULL;"));

            // A row with a base session id and no hash is allowed once; a second one with the same id, one with both proofs and one with none are not.
            await ExecuteAsync(cs, "INSERT INTO \"AccountSessions\" (\"AccountId\", \"BaseSessionId\", \"ExpiresAt\") VALUES (41, '00000000-0000-0000-0000-00000000000b', now() + interval '1 day');");
            foreach (var (insert, constraint) in new[]
            {
                ("\"BaseSessionId\", \"ExpiresAt\") VALUES (41, '00000000-0000-0000-0000-00000000000b', now() + interval '1 day'", "UX_AccountSessions_BaseSessionId"),
                ("\"BaseSessionId\", \"TokenHash\", \"ExpiresAt\") VALUES (41, '00000000-0000-0000-0000-00000000000c', decode(repeat('0b', 32), 'hex'), now() + interval '1 day'", "CK_AccountSessions_Proof"),
                ("\"ExpiresAt\") VALUES (41, now() + interval '1 day'", "CK_AccountSessions_Proof"),
            })
            {
                var error = await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, "INSERT INTO \"AccountSessions\" (\"AccountId\", " + insert + ");"));
                Assert.AreEqual(constraint, error.ConstraintName);
            }
        }

        [TestMethod]
        public async Task DevicePairingLimitsMigration_KeepsPairingsAndAttempts_AsApprovals()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(DevicePairingLimitsMigration_KeepsPairingsAndAttempts_AsApprovals));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await InsertWorkAsync(cs);
            await ExecuteAsync(cs, """
                INSERT INTO "DevicePairings" ("Code", "DevicePlatform", "ExpiresAt") VALUES ('123456', 'AndroidTV', now() + interval '10 minutes');
                INSERT INTO "DevicePairingAttempts" ("AccountId") VALUES (41);
                """);

            var sql = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0080_device_pairing_limits.sql"));
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, sql)]).StartAsync(CancellationToken.None);
            Assert.AreEqual(0L, Convert.ToInt64(await ScalarAsync(cs, "SELECT sum(\"FailedAttempts\") FROM \"DevicePairings\" WHERE \"Code\" = '123456';")));
            Assert.AreEqual(1L, await ScalarAsync(cs, "SELECT count(*) FROM \"DevicePairingAttempts\" WHERE \"AccountId\" = 41 AND NOT \"IsLookUp\";"));
        }

        [TestMethod]
        public async Task VpnPerSourceMigration_KeepsEverySourceDirect_AndRefusesVpnForTheLanOnlyOnes()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(VpnPerSourceMigration_KeepsEverySourceDirect_AndRefusesVpnForTheLanOnlyOnes));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, """
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl", "ProtectedApiKey") VALUES (7, 'Indexer', 1, 'https://indexer.example.test', decode('00', 'hex')), (8, 'Sab', 2, 'http://192.0.2.5:8080', decode('00', 'hex'));
                """);

            var sql = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0077_vpn_per_source_providers.sql"))
                + await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0078_vpn_per_source.sql"));
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, sql)]).StartAsync(CancellationToken.None);
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "AcquisitionConnections" WHERE "UseVpn" """));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "Providers" WHERE "UseVpn" """));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "InstanceSettings" WHERE "BrowserUseVpn" """));

            // A source may choose VPN, a LAN-only one may not (the list is NetworkSources).
            await ExecuteAsync(cs, """UPDATE "AcquisitionConnections" SET "UseVpn" = TRUE WHERE "Id" = 7""");
            await ExecuteAsync(cs, """UPDATE "Providers" SET "UseVpn" = TRUE WHERE "Key" = 'tmdb'""");
            foreach (var type in NetworkSources.LanOnlyConnectionTypes)
            {
                var error = await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, $"""UPDATE "AcquisitionConnections" SET "AcquisitionConnectionTypeId" = {(int)type}, "UseVpn" = TRUE WHERE "Id" = 7"""));
                Assert.AreEqual("AcquisitionConnections_UseVpn_check", error.ConstraintName);
            }

            foreach (var key in NetworkSources.LanOnlyProviderKeys)
            {
                var error = await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, $"""UPDATE "Providers" SET "UseVpn" = TRUE WHERE "Key" = '{key}'"""));
                Assert.AreEqual("Providers_UseVpn_check", error.ConstraintName);
            }
        }

        [TestMethod]
        public async Task DownloadSpeedSamplesMigration_AddsTheTable_AndKeepsTheDataOfBefore()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(DownloadSpeedSamplesMigration_AddsTheTable_AndKeepsTheDataOfBefore));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, """
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl", "ProtectedApiKey") VALUES (8, 'Sab', 2, 'http://192.0.2.5:8080', decode('00', 'hex'));
                """);

            var sql = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0079_download_speed_samples.sql"));
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, sql)]).StartAsync(CancellationToken.None);
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "AcquisitionConnections" """));
            await ExecuteAsync(cs, """INSERT INTO "DownloadSpeedSamples" ("ClientKey", "BucketStart", "ByteSum", "SampleCount") VALUES ('Sabnzbd-8', now(), 100, 2)""");

            // One row per client and bucket, a sum that is never negative and a sample count above zero.
            var twice = await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """INSERT INTO "DownloadSpeedSamples" SELECT "ClientKey", "BucketStart", 1, 1 FROM "DownloadSpeedSamples" """));
            Assert.AreEqual("DownloadSpeedSamples_pkey", twice.ConstraintName);
            var negative = await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """INSERT INTO "DownloadSpeedSamples" VALUES ('Usenet', now(), -1, 1)"""));
            Assert.AreEqual("DownloadSpeedSamples_ByteSum_check", negative.ConstraintName);
            var empty = await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """INSERT INTO "DownloadSpeedSamples" VALUES ('Usenet', now(), 1, 0)"""));
            Assert.AreEqual("DownloadSpeedSamples_SampleCount_check", empty.ConstraintName);
        }

        [TestMethod]
        public async Task PlaybackAudioSyncMigration_AddsTheTable_AndKeepsTheDataOfBefore()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(PlaybackAudioSyncMigration_AddsTheTable_AndKeepsTheDataOfBefore));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, """
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl", "ProtectedApiKey") VALUES (8, 'Sab', 2, 'http://192.0.2.5:8080', decode('00', 'hex'));
                """);

            var sql = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0085_playback_audio_sync.sql"));
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, sql)]).StartAsync(CancellationToken.None);
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "AcquisitionConnections" """));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "PlaybackAudioSync" """));
        }

        [TestMethod]
        public async Task SubtitleMemoryMigration_AddsTheTables_AndKeepsTheDataOfBefore()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(SubtitleMemoryMigration_AddsTheTables_AndKeepsTheDataOfBefore));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, """
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl", "ProtectedApiKey") VALUES (8, 'Sab', 2, 'http://192.0.2.5:8080', decode('00', 'hex'));
                """);

            var sql = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0099_subtitle_memory.sql"));
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, sql)]).StartAsync(CancellationToken.None);
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "AcquisitionConnections" """));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "PlaybackSubtitleSync" """));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "PlaybackSubtitleChoice" """));
        }

        [TestMethod]
        public async Task VpnTrafficSamplesMigration_AddsTheTable_AndDeletesWithTheProfile()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(VpnTrafficSamplesMigration_AddsTheTable_AndDeletesWithTheProfile));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);

            var profiles = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0017_vpn_profiles.sql"));
            var sql = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0081_vpn_traffic_samples.sql"));
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, profiles), Probe(3, sql)]).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, """INSERT INTO "VpnProfiles" ("Id", "Name", "ProtectedConfiguration", "EndpointHost", "EndpointPort", "TunnelAddresses", "DnsServers", "HasIpv6Route") VALUES (1, 'Example', decode('00', 'hex'), 'vpn.example.com', 51820, ARRAY['192.0.2.2'], ARRAY['192.0.2.1'], FALSE)""");
            await ExecuteAsync(cs, """INSERT INTO "VpnTrafficSamples" VALUES (1, now(), 100, 50)""");

            // One row per profile and bucket, never negative bytes, and the rows go with their profile.
            var twice = await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """INSERT INTO "VpnTrafficSamples" SELECT "VpnProfileId", "BucketStart", 1, 1 FROM "VpnTrafficSamples" """));
            Assert.AreEqual("VpnTrafficSamples_pkey", twice.ConstraintName);
            var negative = await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """INSERT INTO "VpnTrafficSamples" VALUES (1, now() - interval '1 hour', -1, 1)"""));
            Assert.AreEqual("VpnTrafficSamples_ReceivedBytes_check", negative.ConstraintName);
            await ExecuteAsync(cs, """DELETE FROM "VpnProfiles" WHERE "Id" = 1""");
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "VpnTrafficSamples" """));
        }

        [TestMethod]
        public async Task AudiobooksMigration_AddsPartsAndListeningProgress_AndKeepsTheDataOfBefore()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(AudiobooksMigration_AddsPartsAndListeningProgress_AndKeepsTheDataOfBefore));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, """
                BEGIN;
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (501, 3, 'Book');
                INSERT INTO "WorkEditions" ("Id", "WorkId", "EditionFormatId") VALUES (1, 501, 3);
                INSERT INTO "Accounts" ("Id", "Username", "Email", "DisplayName", "AccountRoleTypeId") VALUES (41, 'reader', 'reader@example.test', 'Reader', 1);
                INSERT INTO "Profiles" ("Id", "OwnerAccountId", "DisplayName", "UiLocaleId") VALUES (101, 41, 'Reader', 1);
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (41, 101);
                COMMIT;
                """);

            var sql = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0083_audiobooks.sql"));
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, sql)]).StartAsync(CancellationToken.None);
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "WorkEditions" WHERE "EditionFormatId" = 3"""));
            Assert.AreEqual("AudioPlay", await ScalarAsync(cs, """SELECT "Key" FROM "EditionFormats" WHERE "Id" = 5"""));
            Assert.AreEqual(2L, await ScalarAsync(cs, """SELECT count(*) FROM information_schema.columns WHERE table_name = 'StoredFiles' AND column_name IN ('PartNumber', 'PartTitle')"""));

            // One place per profile, edition and volume, also without a volume; it goes with the edition.
            await ExecuteAsync(cs, """INSERT INTO "ListeningProgress" ("ProfileId", "WorkId", "WorkEditionId", "PositionMs") VALUES (101, 501, 1, 5)""");
            var twice = await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """INSERT INTO "ListeningProgress" ("ProfileId", "WorkId", "WorkEditionId", "PositionMs") VALUES (101, 501, 1, 6)"""));
            Assert.AreEqual("UX_ListeningProgress_Target", twice.ConstraintName);
            await ExecuteAsync(cs, """DELETE FROM "WorkEditions" """);
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "ListeningProgress" """));
        }

        [TestMethod]
        public async Task MusicFactsMigration_AddsSongFactsAndAlbumKinds_AndKeepsTheDataOfBefore()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(MusicFactsMigration_AddsSongFactsAndAlbumKinds_AndKeepsTheDataOfBefore));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, """
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (501, 6, 'Album');
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number", "Title") VALUES (1, 501, 5, 1, 'Song'), (2, 501, 5, 2, 'Other');
                """);

            var sql = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0091_music_facts.sql"));
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, sql)]).StartAsync(CancellationToken.None);
            Assert.AreEqual(2L, await ScalarAsync(cs, """SELECT count(*) FROM "WorkUnits" WHERE "DurationMs" IS NULL AND "RecordingId" IS NULL"""));

            // A recording lies on several songs; a length is positive and an id has a uuid's shape.
            await ExecuteAsync(cs, """UPDATE "WorkUnits" SET "DurationMs" = 1000, "RecordingId" = '11111111-0000-0000-0000-000000000001'""");
            var length = await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """UPDATE "WorkUnits" SET "DurationMs" = 0"""));
            Assert.AreEqual("WorkUnits_DurationMs_check", length.ConstraintName);
            var shape = await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """UPDATE "WorkUnits" SET "RecordingId" = 'x'"""));
            Assert.AreEqual("WorkUnits_RecordingId_check", shape.ConstraintName);
            await ExecuteAsync(cs, """INSERT INTO "MusicAlbums" ("WorkId", "AlbumKindId", "SecondaryKindIds") VALUES (501, 2, '{1,3}')""");
            await ExecuteAsync(cs, """DELETE FROM "Works" """);
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "MusicAlbums" """));
        }

        [TestMethod]
        public async Task AudiobookIsNotTheEbookMigration_AudioCoversNoBookLanguage_AndAsksForNewWantedStates()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(AudiobookIsNotTheEbookMigration_AudioCoversNoBookLanguage_AndAsksForNewWantedStates));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 90).ToArray()).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, """
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (501, 3, 'Book');
                INSERT INTO "WorkEditions" ("Id", "WorkId", "EditionFormatId") VALUES (1, 501, 3);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 501, 1);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (1, 501, 1, 2);
                INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (1, 'Books', 3, '/books', FALSE);
                INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES (1, 'Books', 3, 1, 'books');
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt") VALUES (1, 'book.m4b', 1, now(), 1, now());
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (801, 501);
                DELETE FROM "WantedStateRequests";
                """);

            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null)).StartAsync(CancellationToken.None);
            Assert.AreEqual(2L, await ScalarAsync(cs, """SELECT "WorkListStatusId"::bigint FROM "WorkListEntries" WHERE "Id" = 501"""));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "WantedStateRequests" """));
        }

        [TestMethod]
        public async Task AudiobookScanMigration_AddsWhenTagsWereRead_EmptyForTheFilesThere()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(AudiobookScanMigration_AddsWhenTagsWereRead_EmptyForTheFilesThere));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);

            var sql = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0084_audiobook_scan.sql"));
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, sql)]).StartAsync(CancellationToken.None);
            Assert.AreEqual("timestamp with time zone YES", await ScalarAsync(cs, """SELECT data_type || ' ' || is_nullable FROM information_schema.columns WHERE table_name = 'StoredFiles' AND column_name = 'TagsCheckedAt'"""));
        }

        [TestMethod]
        public async Task PerformanceSamplesNetworkMigration_AddsANullableColumn_AndKeepsTheSamplesOfBefore()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(PerformanceSamplesNetworkMigration_AddsANullableColumn_AndKeepsTheSamplesOfBefore));
            var options = Backup(folder.Path, out _);
            await new DatabaseBaseline(cs, migrations: []).StartAsync(CancellationToken.None);
            await ExecuteAsync(cs, """INSERT INTO "PerformanceSamples" ("SampledAt", "ProcessorPercent", "MemoryBytes") VALUES (now() - interval '1 minute', 5, 100)""");

            var sql = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "database", "migrations", "0089_performance_samples_network.sql"));
            await new DatabaseBaseline(cs, options, Tools(cs, FakeDump(folder.Path, true), null), [Probe(2, sql)]).StartAsync(CancellationToken.None);

            // The sample of before stays, with no network figure; a figure is never negative.
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "PerformanceSamples" WHERE "NetworkBytesPerSecond" IS NULL"""));
            await ExecuteAsync(cs, """INSERT INTO "PerformanceSamples" VALUES (now(), 6, 200, 1500)""");
            var negative = await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """INSERT INTO "PerformanceSamples" VALUES (now() + interval '1 minute', 6, 200, -1)"""));
            Assert.AreEqual("PerformanceSamples_NetworkBytesPerSecond_check", negative.ConstraintName);
        }

        // The CHECK constraints of the migration name exactly the LAN-only list of NetworkSources.
        [TestMethod]
        public void VpnPerSourceMigration_CheckMatchesTheLanOnlyList()
        {
            var sql = File.ReadAllText(Path.Combine(RepositoryRoot(), "database", "migrations", "0077_vpn_per_source_providers.sql"))
                + File.ReadAllText(Path.Combine(RepositoryRoot(), "database", "migrations", "0078_vpn_per_source.sql"));
            var types = System.Text.RegularExpressions.Regex.Match(sql, @"""AcquisitionConnectionTypeId"" NOT IN \(([\d, ]+)\)").Groups[1].Value.Split(',', StringSplitOptions.TrimEntries).Select(int.Parse);
            var keys = System.Text.RegularExpressions.Regex.Match(sql, @"""Key"" NOT IN \(([^)]+)\)").Groups[1].Value.Split(',', StringSplitOptions.TrimEntries).Select(key => key.Trim('\''));
            CollectionAssert.AreEquivalent(NetworkSources.LanOnlyConnectionTypes.Select(type => (int)type).ToArray(), types.ToArray());
            CollectionAssert.AreEquivalent(NetworkSources.LanOnlyProviderKeys.ToArray(), keys.ToArray());
        }

        [TestMethod]
        public void Migrations_AreEmbeddedFromTheMigrationsFolder_ContiguousFromTwo()
        {
            var folder = Path.Combine(RepositoryRoot(), "database", "migrations");
            var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.sql").Select(file => Path.GetFileNameWithoutExtension(file)).Order(StringComparer.Ordinal).ToArray() : [];
            CollectionAssert.AreEqual(files, DatabaseBaseline.Migrations.Select(migration => migration.Name).ToArray());
            for (var index = 0; index < files.Length; index++)
            {
                StringAssert.StartsWith(files[index], (index + 2).ToString("0000", CultureInfo.InvariantCulture) + "_");
            }
        }

        private static string RepositoryRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Jularr.sln")))
            {
                directory = directory.Parent;
            }

            return directory?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
        }
    }
}
