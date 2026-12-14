using Jularr.Backend.Service.Core;
using Jularr.Backend.Tests.Infrastructure;
using Npgsql;
using static Jularr.Backend.Tests.DatabaseBaselineTests;

namespace Jularr.Backend.Tests
{
    // Migration 0074: profiles go. Each account keeps its main profile; the others are deleted with their data; no PIN, no Profiles module.
    [TestClass]
    public sealed class ProfilesGoMigrationTests
    {
        private static readonly string[] Counted = ["Profiles", "AccountProfiles", "MediaProgress", "Collections", "Notifications", "ProfileHomeShelves", "AccountSessions", "DevicePairings"];

        private static BackupOptions Backup(string folder)
        {
            var backups = Directory.CreateDirectory(Path.Combine(folder, "backups")).FullName;
            var keys = Directory.CreateDirectory(Path.Combine(folder, "keys")).FullName;
            File.WriteAllText(Path.Combine(keys, "key-1.xml"), "<key/>");
            return new BackupOptions { Path = backups, KeyDirectory = keys };
        }

        private static async Task<string> CountsAsync(string cs)
        {
            var parts = new List<string>();
            foreach (var table in Counted)
            {
                parts.Add($"{table}={await ScalarAsync(cs, $"SELECT count(*) FROM \"{table}\"")}");
            }

            return string.Join(", ", parts);
        }

        private static async Task<string> RowsAsync(string cs, string statement)
        {
            await using var connection = new NpgsqlConnection(cs);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(statement, connection);
            await using var reader = await command.ExecuteReaderAsync();
            var rows = new List<string>();
            while (await reader.ReadAsync())
            {
                rows.Add(string.Join("/", Enumerable.Range(0, reader.FieldCount).Select(index => reader.IsDBNull(index) ? "null" : reader.GetValue(index).ToString())));
            }

            return string.Join(" ", rows);
        }

        private static Task SeedAccountsAsync(string cs) => ExecuteAsync(cs,
            """
            INSERT INTO "Accounts" ("Id", "Username", "Email", "DisplayName", "AccountRoleTypeId") VALUES
                (41, 'go_a', 'a@example.test', 'Account A', 1),
                (42, 'go_b', 'b@example.test', 'Account B', 1),
                (43, 'go_c', 'c@example.test', 'Account C', 1);
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (501, 1, 'Film One'), (502, 1, 'Film Two');
            """);

        private static Task SeedProfileAsync(string cs, long id, long owner, string name) => ExecuteAsync(cs,
            $"""
            INSERT INTO "Profiles" ("Id", "OwnerAccountId", "DisplayName", "UiLocaleId")
            SELECT {id}, {owner}, '{name}', "Id" FROM "UiLocales" ORDER BY "Id" LIMIT 1;
            INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES ({owner}, {id});
            """);

        private static Task GiveHistoryAsync(string cs, long profile, string label, long work) => ExecuteAsync(cs,
            $"""
            INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "ProgressPositionTypeId", "PositionMs", "DurationMs") VALUES ({profile}, {work}, 1, 1000, 5000);
            INSERT INTO "Collections" ("ProfileId", "Name") VALUES ({profile}, '{label}');
            INSERT INTO "Notifications" ("ProfileId", "NotificationTypeId", "Subject") VALUES ({profile}, 1, '{label}');
            INSERT INTO "ProfileHomeShelves" ("ProfileId", "HomeShelfTypeId", "Position") VALUES ({profile}, 1, 1) ON CONFLICT DO NOTHING;
            """);

        private static Task SessionAsync(string cs, string token, long account, long? profile) => ExecuteAsync(cs,
            $"""
            INSERT INTO "AccountSessions" ("AccountId", "ActiveProfileId", "TokenHash", "ExpiresAt")
            VALUES ({account}, {(profile is null ? "NULL" : profile.ToString())}, sha256('{token}'::bytea), now() + interval '1 day');
            """);

        [TestMethod]
        public async Task ProfilesGo_UpgradeKeepsTheMainProfileOfEveryAccountAndItsHistory_AndDeletesTheOtherProfilesWithTheirRows()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(ProfilesGo_UpgradeKeepsTheMainProfileOfEveryAccountAndItsHistory_AndDeletesTheOtherProfilesWithTheirRows));
            var options = Backup(folder.Path);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 74).ToArray()).StartAsync(CancellationToken.None);

            // A owns 101 (oldest, its main) and 102 (with history and a PIN); B owns 103 and also uses A's 102; the module is on.
            await SeedAccountsAsync(cs);
            await SeedProfileAsync(cs, 101, 41, "A main");
            await SeedProfileAsync(cs, 102, 41, "A second");
            await SeedProfileAsync(cs, 103, 42, "B main");
            await ExecuteAsync(cs, """
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (42, 102);
                UPDATE "Profiles" SET "PinHash" = 'x', "PinLength" = 4 WHERE "Id" = 102;
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Profiles';
                UPDATE "Accounts" SET "PwaMainProfileId" = 102 WHERE "Id" = 41;
                """);
            await GiveHistoryAsync(cs, 101, "main A", 501);
            await GiveHistoryAsync(cs, 102, "second A", 501);
            await GiveHistoryAsync(cs, 102, "second B", 502);
            await GiveHistoryAsync(cs, 103, "main B", 501);
            await SessionAsync(cs, "s1", 41, 102);
            await SessionAsync(cs, "s2", 42, 102);
            await SessionAsync(cs, "s3", 42, null);
            await SessionAsync(cs, "s4", 43, null);
            await ExecuteAsync(cs, """INSERT INTO "DevicePairings" ("Code", "DevicePlatform", "ExpiresAt", "ApprovedAccountId", "ApprovedProfileId") VALUES ('123456', 'tv', now() + interval '10 minutes', 42, 102);""");

            var before = await CountsAsync(cs);
            await new DatabaseBaseline(cs, options, Tools(cs, DatabaseMigrationTests.FakeDump(folder.Path, true), null)).StartAsync(CancellationToken.None);
            var after = await CountsAsync(cs);
            Console.WriteLine("profiles-go row counts before: " + before);
            Console.WriteLine("profiles-go row counts after:  " + after);

            Assert.AreEqual(DatabaseBaseline.CurrentVersion, await ScalarAsync(cs, "SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\""));
            Assert.AreEqual(1, Directory.GetDirectories(Path.Combine(folder.Path, "backups")).Length, "the update backs up first");

            // One link per account, to its own first profile; the main profile is kept in PwaMainProfileId.
            Assert.AreEqual("41/101 42/103", await RowsAsync(cs, """SELECT "AccountId", "ProfileId" FROM "AccountProfiles" ORDER BY 1, 2"""));
            Assert.AreEqual("41/101 42/103 43/null", await RowsAsync(cs, """SELECT "Id", "PwaMainProfileId" FROM "Accounts" ORDER BY 1"""));
            Assert.AreEqual("101 103", await RowsAsync(cs, """SELECT "Id" FROM "Profiles" ORDER BY 1"""));

            // The history of the main profiles stays; the second profile's rows are gone.
            Assert.AreEqual("101/1 103/1", await RowsAsync(cs, """SELECT "ProfileId", count(*) FROM "MediaProgress" GROUP BY 1 ORDER BY 1"""));
            Assert.AreEqual("101/main A 103/main B", await RowsAsync(cs, """SELECT "ProfileId", "Name" FROM "Collections" ORDER BY 1"""));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "Notifications" WHERE "ProfileId" = 102"""));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "ProfileHomeShelves" WHERE "ProfileId" = 102"""));
            Assert.AreEqual("Profiles=2, AccountProfiles=2, MediaProgress=2, Collections=2, Notifications=2, ProfileHomeShelves=2, AccountSessions=4, DevicePairings=1", after);

            // Every session carries the main profile of its account (an account without a profile keeps none), and the pairing moves to it.
            Assert.AreEqual("41/101 42/103 42/103 43/null", await RowsAsync(cs, """SELECT "AccountId", "ActiveProfileId" FROM "AccountSessions" ORDER BY 1, 2"""));
            Assert.AreEqual("42/103", await RowsAsync(cs, """SELECT "ApprovedAccountId", "ApprovedProfileId" FROM "DevicePairings" """));

            // No PIN, no view, no module.
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM information_schema.columns WHERE table_name = 'Profiles' AND column_name LIKE 'Pin%'"""));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM pg_views WHERE viewname = 'SelectableProfiles'"""));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "InstanceModules" WHERE "Key" = 'Profiles'"""));
            await Assert.ThrowsExactlyAsync<PostgresException>(() => ExecuteAsync(cs, """INSERT INTO "InstanceModules" ("Key") VALUES ('Profiles')"""));
        }

        [TestMethod]
        public async Task ProfilesGo_AProfileThatIsOnlyTheMainProfileOfAnotherAccount_StaysAndItsOwnerBecomesThatAccount()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(ProfilesGo_AProfileThatIsOnlyTheMainProfileOfAnotherAccount_StaysAndItsOwnerBecomesThatAccount));
            var options = Backup(folder.Path);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 74).ToArray()).StartAsync(CancellationToken.None);
            await SeedAccountsAsync(cs);
            await SeedProfileAsync(cs, 101, 41, "A main");
            await SeedProfileAsync(cs, 102, 41, "A second");
            await ExecuteAsync(cs, """INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (43, 102);""");
            await GiveHistoryAsync(cs, 102, "shared", 501);

            await new DatabaseBaseline(cs, options, Tools(cs, DatabaseMigrationTests.FakeDump(folder.Path, true), null)).StartAsync(CancellationToken.None);

            // C had only A's second profile: it stays as C's profile with its history; A keeps its first.
            Assert.AreEqual("101/41 102/43", await RowsAsync(cs, """SELECT "Id", "OwnerAccountId" FROM "Profiles" ORDER BY 1"""));
            Assert.AreEqual("41/101 43/102", await RowsAsync(cs, """SELECT "AccountId", "ProfileId" FROM "AccountProfiles" ORDER BY 1, 2"""));
            Assert.AreEqual("43/102", await RowsAsync(cs, """SELECT "Id", "PwaMainProfileId" FROM "Accounts" WHERE "Id" = 43"""));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "MediaProgress" WHERE "ProfileId" = 102"""));
        }

        [TestMethod]
        public async Task ProfilesGo_TheProfileTheAccountNamedAsItsMainProfile_IsKept_EvenWhenItIsTheNewerOne()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var cs = TestPostgres.ResolveConnectionString(nameof(ProfilesGo_TheProfileTheAccountNamedAsItsMainProfile_IsKept_EvenWhenItIsTheNewerOne));
            var options = Backup(folder.Path);
            await new DatabaseBaseline(cs, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 74).ToArray()).StartAsync(CancellationToken.None);
            await SeedAccountsAsync(cs);
            await SeedProfileAsync(cs, 201, 43, "C older");
            await SeedProfileAsync(cs, 202, 43, "C newer");
            await ExecuteAsync(cs, """UPDATE "Accounts" SET "PwaMainProfileId" = 202 WHERE "Id" = 43""");
            await GiveHistoryAsync(cs, 201, "older", 501);
            await GiveHistoryAsync(cs, 202, "newer", 502);
            await SessionAsync(cs, "c-session", 43, 201);

            await new DatabaseBaseline(cs, options, Tools(cs, DatabaseMigrationTests.FakeDump(folder.Path, true), null)).StartAsync(CancellationToken.None);

            // The newer profile is the one C named as its main profile: it stays with its history, the older one is gone, and the session moves to it.
            Assert.AreEqual("202/43", await RowsAsync(cs, """SELECT "Id", "OwnerAccountId" FROM "Profiles" WHERE "Id" IN (201, 202) ORDER BY 1"""));
            Assert.AreEqual("43/202", await RowsAsync(cs, """SELECT "AccountId", "ProfileId" FROM "AccountProfiles" WHERE "AccountId" = 43"""));
            Assert.AreEqual("43/202", await RowsAsync(cs, """SELECT "Id", "PwaMainProfileId" FROM "Accounts" WHERE "Id" = 43"""));
            Assert.AreEqual("202", await RowsAsync(cs, """SELECT "ActiveProfileId" FROM "AccountSessions" WHERE "AccountId" = 43"""));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "MediaProgress" WHERE "ProfileId" = 202"""));
            Assert.AreEqual(1L, await ScalarAsync(cs, """SELECT count(*) FROM "Collections" WHERE "ProfileId" = 202 AND "Name" = 'newer'"""));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "MediaProgress" WHERE "ProfileId" = 201"""));
            Assert.AreEqual(0L, await ScalarAsync(cs, """SELECT count(*) FROM "Collections" WHERE "ProfileId" = 201"""));
        }

        [TestMethod]
        public async Task ProfilesGo_AFreshInstallEqualsAnUpgradedDatabase_OfAnyProfileData()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var fresh = TestPostgres.ResolveConnectionString(nameof(ProfilesGo_AFreshInstallEqualsAnUpgradedDatabase_OfAnyProfileData) + "Fresh");
            var upgraded = TestPostgres.ResolveConnectionString(nameof(ProfilesGo_AFreshInstallEqualsAnUpgradedDatabase_OfAnyProfileData) + "Upgraded");
            await new DatabaseBaseline(fresh).StartAsync(CancellationToken.None);

            await new DatabaseBaseline(upgraded, migrations: DatabaseBaseline.Migrations.Where(migration => migration.Version < 74).ToArray()).StartAsync(CancellationToken.None);
            await SeedAccountsAsync(upgraded);
            await SeedProfileAsync(upgraded, 101, 41, "A main");
            await SeedProfileAsync(upgraded, 102, 41, "A second");
            await new DatabaseBaseline(upgraded, Backup(folder.Path), Tools(upgraded, DatabaseMigrationTests.FakeDump(folder.Path, true), null)).StartAsync(CancellationToken.None);

            const string Schema =
                """
                SELECT md5(string_agg(line, E'\n' ORDER BY line)) FROM (
                    SELECT 'column ' || table_name || '.' || column_name || ' ' || data_type || ' ' || is_nullable || ' ' || coalesce(column_default, '') AS line
                    FROM information_schema.columns WHERE table_schema = 'public'
                    UNION ALL SELECT 'constraint ' || conrelid::regclass || ' ' || pg_get_constraintdef(oid) FROM pg_constraint WHERE connamespace = 'public'::regnamespace
                    UNION ALL SELECT 'index ' || indexdef FROM pg_indexes WHERE schemaname = 'public'
                    UNION ALL SELECT 'view ' || viewname || ' ' || definition FROM pg_views WHERE schemaname = 'public'
                ) AS lines
                """;
            Assert.AreEqual(await ScalarAsync(fresh, Schema), await ScalarAsync(upgraded, Schema));
            Assert.AreEqual(0L, await ScalarAsync(fresh, """SELECT count(*) FROM "InstanceModules" WHERE "Key" = 'Profiles'"""));
            Assert.AreEqual(0L, await ScalarAsync(fresh, """SELECT count(*) FROM information_schema.columns WHERE table_name = 'Profiles' AND column_name LIKE 'Pin%'"""));
        }
    }
}
