using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data.Admin.Backup.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.System.Backup.V1;
using Jularr.Backend.Data.System.Operation.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.System.Backup.V1;
using Jularr.Backend.Service.System.Operation.V1;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class BackupTests
    {
        private const string Route = "/api/v1/admin/backups";

        [TestMethod]
        public async Task Backups_Folder_ListsCopiesOfThisSchemaAndRestoresOnlyBeforeSetupCompletes()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var missingTool = Path.Combine(folder.Path, "missing", "pg_tool.exe");
            using var keys = new LibraryTests.TemporaryDirectory();
            await using var host = await CreateHostAsync(new Dictionary<string, string>
            {
                ["Backup:Path"] = folder.Path,
                ["Backup:PgDumpPath"] = missingTool,
                ["Backup:PgRestorePath"] = missingTool,
                ["DataProtection:KeyDirectory"] = keys.Path
            });
            await WriteBackupAsync(folder.Path, "jularr-20261001-120000", BackupFiles.SchemaFingerprint);
            await WriteBackupAsync(folder.Path, "jularr-20261002-120000", "other-schema");
            Directory.CreateDirectory(Path.Combine(folder.Path, "jularr-20261003-120000.partial"));
            Directory.CreateDirectory(Path.Combine(folder.Path, "jularr-20261001-120000", "keys"));
            await File.WriteAllTextAsync(Path.Combine(folder.Path, "jularr-20261001-120000", "keys", "key-1.xml"), "<key />");
            Directory.CreateDirectory(Path.Combine(folder.Path, "notes"));

            // Newest first; only finished backup folders count.
            var backups = await ReadAsync(host);
            Assert.IsTrue(backups.IsConfigured);
            Assert.IsTrue(backups.CanRestore);
            CollectionAssert.AreEqual(new[] { "jularr-20261002-120000", "jularr-20261001-120000" }, backups.Items.Select(item => item.Name).ToArray());
            CollectionAssert.AreEqual(new[] { false, true }, backups.Items.Select(item => item.IsCompatible).ToArray());

            // Restores need this schema and a working pg_restore.
            using var other = await host.SendAsync(HttpMethod.Post, Route + "/jularr-20261002-120000/restore", new RestoreBackupDataV1(null));
            StringAssert.Contains(await other.Content.ReadAsStringAsync(), "backup_incompatible");
            using var noTool = await host.SendAsync(HttpMethod.Post, Route + "/jularr-20261001-120000/restore", new RestoreBackupDataV1(null));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, noTool.StatusCode, await noTool.Content.ReadAsStringAsync());
            Assert.IsTrue(File.Exists(Path.Combine(keys.Path, "key-1.xml")));
            using var traversal = await host.SendAsync(HttpMethod.Post, Route + "/..%2Fnotes/removal");
            Assert.AreNotEqual(HttpStatusCode.OK, traversal.StatusCode);
            Assert.IsTrue(Directory.Exists(Path.Combine(folder.Path, "notes")));

            // A finished setup is never replaced.
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceSetupState\" SET \"CompletedAt\" = now()");
            Assert.IsFalse((await ReadAsync(host)).CanRestore);
            using var completed = await host.SendAsync(HttpMethod.Post, Route + "/jularr-20261001-120000/restore", new RestoreBackupDataV1(null));
            StringAssert.Contains(await completed.Content.ReadAsStringAsync(), "setup_completed");

            // Deleting removes the folder; pruning keeps the newest.
            using var deleted = await host.SendAsync(HttpMethod.Post, Route + "/jularr-20261002-120000/removal");
            Assert.AreEqual(HttpStatusCode.OK, deleted.StatusCode, await deleted.Content.ReadAsStringAsync());
            Assert.AreEqual(1, (await ReadAsync(host)).Items.Count);
            await WriteBackupAsync(folder.Path, "jularr-20261004-120000", BackupFiles.SchemaFingerprint);
            BackupFiles.Prune(folder.Path, 1);
            CollectionAssert.AreEqual(new[] { "jularr-20261004-120000" }, (await ReadAsync(host)).Items.Select(item => item.Name).ToArray());
            Assert.IsFalse(Directory.Exists(Path.Combine(folder.Path, "jularr-20261003-120000.partial")));
            Assert.AreEqual(new DateTime(2026, 10, 4, 12, 0, 0, DateTimeKind.Utc), (await ReadAsync(host)).Items[0].CreatedAt);
        }

        [TestMethod]
        public async Task Backups_OwnersFolder_IsCheckedOnSave_ListsAndDeletesThere_AndEmptyGoesBack()
        {
            using var standard = new LibraryTests.TemporaryDirectory();
            using var chosen = new LibraryTests.TemporaryDirectory();
            var missingTool = Path.Combine(standard.Path, "missing", "pg_tool.exe");
            await using var host = await CreateHostAsync(new Dictionary<string, string>
            {
                ["Backup:Path"] = standard.Path,
                ["Backup:PgDumpPath"] = missingTool,
                ["Backup:PgRestorePath"] = missingTool
            });
            await WriteBackupAsync(standard.Path, "jularr-20261001-120000", BackupFiles.SchemaFingerprint);
            await WriteBackupAsync(chosen.Path, "jularr-20261005-120000", BackupFiles.SchemaFingerprint);

            var backups = await ReadAsync(host);
            Assert.AreEqual(standard.Path, backups.Folder);
            Assert.IsNull(backups.ChosenFolder);

            // A folder that does not exist, or is not absolute, is refused and nothing changes.
            foreach (var wrong in new[] { Path.Combine(chosen.Path, "missing"), "relative/folder" })
            {
                using var refused = await host.SendAsync(HttpMethod.Put, Route + "/folder", new SaveBackupFolderDataV1(wrong));
                Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode, wrong);
            }

            Assert.IsNull((await ReadAsync(host)).ChosenFolder);

            // The Owner's folder: the list and deleting work there.
            using var saved = await host.SendAsync(HttpMethod.Put, Route + "/folder", new SaveBackupFolderDataV1(chosen.Path));
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            backups = await ReadAsync(host);
            Assert.AreEqual(chosen.Path, backups.ChosenFolder);
            CollectionAssert.AreEqual(new[] { "jularr-20261005-120000" }, backups.Items.Select(item => item.Name).ToArray());
            Assert.IsFalse(Directory.EnumerateFiles(chosen.Path, ".jularr-write-check-*").Any(), "The write check leaves nothing behind.");
            using var deleted = await host.SendAsync(HttpMethod.Post, Route + "/jularr-20261005-120000/removal");
            Assert.AreEqual(HttpStatusCode.OK, deleted.StatusCode, await deleted.Content.ReadAsStringAsync());
            Assert.IsFalse(Directory.Exists(Path.Combine(chosen.Path, "jularr-20261005-120000")));

            // Empty goes back to the default folder.
            using var reset = await host.SendAsync(HttpMethod.Put, Route + "/folder", new SaveBackupFolderDataV1(""));
            Assert.AreEqual(HttpStatusCode.OK, reset.StatusCode, await reset.Content.ReadAsStringAsync());
            backups = await ReadAsync(host);
            Assert.IsNull(backups.ChosenFolder);
            CollectionAssert.AreEqual(new[] { "jularr-20261001-120000" }, backups.Items.Select(item => item.Name).ToArray());
        }

        [TestMethod]
        public async Task Backups_Queue_RunOneAtATimeAndFailWithoutPgDumpLeavingNothingBehind()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            await using var host = await CreateHostAsync(new Dictionary<string, string>
            {
                ["Backup:Path"] = folder.Path,
                ["Backup:PgDumpPath"] = Path.Combine(folder.Path, "missing", "pg_dump.exe")
            });

            // One queued backup at a time.
            using var queued = await host.SendAsync(HttpMethod.Post, Route);
            Assert.IsTrue((await queued.Content.ReadFromJsonAsync<UpdateResult>())!.Success);
            using var again = await host.SendAsync(HttpMethod.Post, Route);
            Assert.IsFalse((await again.Content.ReadFromJsonAsync<UpdateResult>())!.Success);
            Assert.IsTrue((await ReadAsync(host)).IsRunning);

            // The worker claims it like a scan; without pg_dump nothing half-written stays.
            await using var scope = host.Services.CreateAsyncScope();
            var claimed = await scope.ServiceProvider.GetRequiredService<ClaimOperationV1>().ExecuteAsync<ClaimOperationResultV1>(new ClaimOperationParametersV1(OperationType.Backup), default, CancellationToken.None);
            Assert.AreEqual(OperationType.Backup, claimed.OperationTypeId);
            var failure = await Assert.ThrowsExactlyAsync<ServiceUnavailableException>(() =>
                scope.ServiceProvider.GetRequiredService<ExecuteBackupV1>().ExecuteAsync<UpdateResult>(new OperationParametersV1(claimed.OperationId!.Value), default, CancellationToken.None));
            Assert.AreEqual("backup_tool_missing", failure.Code);
            await scope.ServiceProvider.GetRequiredService<FailOperationV1>().ExecuteAsync<UpdateResult>(new OperationParametersV1(claimed.OperationId!.Value), new FailOperationDataV1(failure.Code),
                CancellationToken.None);
            Assert.AreEqual(0, Directory.GetFileSystemEntries(folder.Path).Length);
            var state = await ReadAsync(host);
            Assert.IsFalse(state.IsRunning);
            Assert.AreEqual("backup_tool_missing", state.ErrorKey);
        }

        [TestMethod]
        public async Task Backups_AChosenFolderThatIsGone_FailsWithBackupFolderUnusable_AndCreatesNothing()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            using var tools = new LibraryTests.TemporaryDirectory();
            using var chosen = new LibraryTests.TemporaryDirectory();
            await using var host = await CreateHostAsync(new Dictionary<string, string>
            {
                ["Backup:Path"] = folder.Path,
                ["Backup:PgDumpPath"] = DatabaseMigrationTests.FakeDump(tools.Path, true)
            });
            var gone = Path.Combine(chosen.Path, "unmounted");
            Directory.CreateDirectory(gone);
            using var savedGone = await host.SendAsync(HttpMethod.Put, Route + "/folder", new SaveBackupFolderDataV1(gone));
            Assert.IsTrue(savedGone.IsSuccessStatusCode);
            Directory.Delete(gone);

            await using var scope = host.Services.CreateAsyncScope();
            Assert.IsTrue((await scope.ServiceProvider.GetRequiredService<ScheduleBackupV1>().ExecuteAsync<UpdateResult>(new BackupScheduleParametersV1(true), default)).Success);
            var claimed = await scope.ServiceProvider.GetRequiredService<ClaimOperationV1>().ExecuteAsync<ClaimOperationResultV1>(new ClaimOperationParametersV1(OperationType.Backup), default, CancellationToken.None);
            var failure = await Assert.ThrowsExactlyAsync<ServiceUnavailableException>(() =>
                scope.ServiceProvider.GetRequiredService<ExecuteBackupV1>().ExecuteAsync<UpdateResult>(new OperationParametersV1(claimed.OperationId!.Value), default, CancellationToken.None));
            Assert.AreEqual("backup_folder_unusable", failure.Code);
            Assert.IsFalse(Directory.Exists(gone));
            Assert.AreEqual(0, Directory.GetFileSystemEntries(folder.Path).Length);
        }

        [TestMethod]
        public async Task Backups_ManualOnesAreNeverPruned_AutomaticOnesKeepTheNewestThree()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            using var tools = new LibraryTests.TemporaryDirectory();
            await using var host = await CreateHostAsync(new Dictionary<string, string>
            {
                ["Backup:Path"] = folder.Path,
                ["Backup:PgDumpPath"] = DatabaseMigrationTests.FakeDump(tools.Path, true)
            });
            foreach (var day in Enumerable.Range(1, 4))
            {
                DatabaseMigrationTests.WriteBackup(folder.Path, $"jularr-202610{day:00}-120000", day == 1 ? "Manual" : "Automatic");
            }

            await using var scope = host.Services.CreateAsyncScope();
            async Task RunAsync()
            {
                var claimed = await scope.ServiceProvider.GetRequiredService<ClaimOperationV1>().ExecuteAsync<ClaimOperationResultV1>(new ClaimOperationParametersV1(OperationType.Backup), default, CancellationToken.None);
                await scope.ServiceProvider.GetRequiredService<ExecuteBackupV1>().ExecuteAsync<UpdateResult>(new OperationParametersV1(claimed.OperationId!.Value), default, CancellationToken.None);
            }

            // Back up now: a manual backup, the others stay as they are.
            using var queued = await host.SendAsync(HttpMethod.Post, Route);
            Assert.IsTrue((await queued.Content.ReadFromJsonAsync<UpdateResult>())!.Success);
            await RunAsync();
            var afterManual = (await ReadAsync(host)).Items;
            Assert.AreEqual(5, afterManual.Count);
            Assert.AreEqual(BackupKindType.Manual, afterManual[0].Kind);

            // The schedule's backup prunes the automatic ones to the default of 3; both manual ones stay.
            Assert.IsTrue((await scope.ServiceProvider.GetRequiredService<ScheduleBackupV1>().ExecuteAsync<UpdateResult>(new BackupScheduleParametersV1(true), default)).Success);
            await RunAsync();
            var items = (await ReadAsync(host)).Items;
            CollectionAssert.AreEqual(new[] { BackupKindType.Automatic, BackupKindType.Manual, BackupKindType.Automatic, BackupKindType.Automatic, BackupKindType.Manual },
                items.Select(item => item.Kind).ToArray());
            CollectionAssert.AreEqual(new[] { afterManual[0].Name, "jularr-20261004-120000", "jularr-20261003-120000", "jularr-20261001-120000" }, items.Skip(1).Select(item => item.Name).ToArray());
        }

        [TestMethod]
        public async Task Schedule_FollowsTheOwnersInterval_ZeroSwitchesItOff_AndRunNowQueuesAnyway()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            await using var host = await CreateHostAsync(new Dictionary<string, string>
            {
                ["Backup:Path"] = folder.Path,
                ["Backup:PgDumpPath"] = Path.Combine(folder.Path, "missing", "pg_dump.exe")
            });
            await using var scope = host.Services.CreateAsyncScope();
            var schedule = scope.ServiceProvider.GetRequiredService<ScheduleBackupV1>();
            async Task<bool> QueuedAsync(bool isForced = false) => (await schedule.ExecuteAsync<UpdateResult>(new BackupScheduleParametersV1(isForced), default)).Success;
            Task<object?> CountAsync() => host.ScalarAsync("SELECT count(*) FROM \"Operations\" WHERE \"OperationTypeId\" = 3");

            // 0 hours: no automatic backup, but the Owner's run now still queues one.
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceSettings\" SET \"BackupIntervalHours\" = 0");
            Assert.IsFalse(await QueuedAsync());
            Assert.AreEqual(0L, await CountAsync());
            Assert.IsTrue(await QueuedAsync(isForced: true));
            await host.Fixture.RunSqlAsync("DELETE FROM \"Operations\" WHERE \"OperationTypeId\" = 3");

            // A backup younger than the interval keeps the next one away; an older one does not.
            await WriteBackupAsync(folder.Path, DateTime.UtcNow.AddHours(-3).ToString("'jularr-'yyyyMMdd-HHmmss"), BackupFiles.SchemaFingerprint);
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceSettings\" SET \"BackupIntervalHours\" = 6");
            Assert.IsFalse(await QueuedAsync());
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceSettings\" SET \"BackupIntervalHours\" = 2");
            Assert.IsTrue(await QueuedAsync());
            Assert.AreEqual(1L, await CountAsync());
            Assert.IsFalse(await QueuedAsync(), "One is already waiting.");
        }

        [TestMethod]
        public async Task Backups_SealedKeyRing_ComesBackOnlyWithThePassphrase()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            using var source = new LibraryTests.TemporaryDirectory();
            using var keys = new LibraryTests.TemporaryDirectory();
            var missingTool = Path.Combine(folder.Path, "missing", "pg_tool.exe");
            await using var host = await CreateHostAsync(new Dictionary<string, string>
            {
                ["Backup:Path"] = folder.Path,
                ["Backup:PgRestorePath"] = missingTool,
                ["DataProtection:KeyDirectory"] = keys.Path
            });
            await WriteBackupAsync(folder.Path, "jularr-20261001-120000", BackupFiles.SchemaFingerprint);
            await File.WriteAllTextAsync(Path.Combine(source.Path, "key-7.xml"), "<key id=\"7\" />");
            BackupFiles.SealKeys(source.Path, Path.Combine(folder.Path, "jularr-20261001-120000", BackupFiles.SealedKeysName), "correct horse");
            Assert.IsFalse(File.ReadAllText(Path.Combine(folder.Path, "jularr-20261001-120000", BackupFiles.SealedKeysName)).Contains("key id", StringComparison.Ordinal));
            Assert.IsTrue((await ReadAsync(host)).Items.Single().IsSealed);

            // A wrong passphrase restores nothing; the right one brings the keys back before the database.
            using var wrong = await host.SendAsync(HttpMethod.Post, Route + "/jularr-20261001-120000/restore", new RestoreBackupDataV1("wrong"));
            StringAssert.Contains(await wrong.Content.ReadAsStringAsync(), "backup_passphrase");
            Assert.IsFalse(File.Exists(Path.Combine(keys.Path, "key-7.xml")));
            using var right = await host.SendAsync(HttpMethod.Post, Route + "/jularr-20261001-120000/restore", new RestoreBackupDataV1("correct horse"));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, right.StatusCode, await right.Content.ReadAsStringAsync());
            Assert.AreEqual("<key id=\"7\" />", File.ReadAllText(Path.Combine(keys.Path, "key-7.xml")));
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task BasesSecretKeyChangesOnlyWhenTheDatabaseWasRestored(bool restores)
        {
            if (OperatingSystem.IsWindows()) Assert.Inconclusive("The stand-in for pg_restore is a shell script.");
            using var folder = new LibraryTests.TemporaryDirectory();
            using var source = new LibraryTests.TemporaryDirectory();
            using var keys = new LibraryTests.TemporaryDirectory();
            var tool = Path.Combine(folder.Path, "pg-restore.sh");
            await File.WriteAllTextAsync(tool, "#!/bin/sh\nexit " + (restores ? "0" : "1") + "\n");
            File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var baseData = Path.Combine(folder.Path, "base-data");
            Directory.CreateDirectory(baseData);
            await File.WriteAllTextAsync(Path.Combine(baseData, "secret.key"), "the key in use");
            await using var host = await CreateHostAsync(new Dictionary<string, string>
            {
                ["Backup:Path"] = folder.Path,
                ["Backup:PgRestorePath"] = tool,
                ["DataProtection:KeyDirectory"] = keys.Path,
                ["BASE_DATA"] = baseData
            });
            await WriteBackupAsync(folder.Path, "jularr-20261001-120000", BackupFiles.SchemaFingerprint);
            var backedUp = Path.Combine(source.Path, "backed-up.key");
            await File.WriteAllTextAsync(backedUp, "the key of the backup");
            BackupFiles.SealKeys(source.Path, Path.Combine(folder.Path, "jularr-20261001-120000", BackupFiles.SealedKeysName), "correct horse", backedUp);

            using var answer = await host.SendAsync(HttpMethod.Post, Route + "/jularr-20261001-120000/restore", new RestoreBackupDataV1("correct horse"));

            Assert.AreEqual(restores, answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());
            Assert.AreEqual(restores ? "the key of the backup" : "the key in use", await File.ReadAllTextAsync(Path.Combine(baseData, "secret.key")));
        }

        private static async Task WriteBackupAsync(string root, string name, string fingerprint)
        {
            var folder = Path.Combine(root, name);
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(Path.Combine(folder, BackupFiles.DumpName), "dump");
            await File.WriteAllTextAsync(Path.Combine(folder, "backup.json"), "{\"SchemaFingerprint\":\"" + fingerprint + "\",\"CreatedAt\":\"2026-10-01T12:00:00Z\"}");
        }

        private static async Task<BackupsV1> ReadAsync(Host host)
        {
            using var read = await host.SendAsync(HttpMethod.Get, Route);
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            return (await read.Content.ReadFromJsonAsync<BackupsV1>())!;
        }

        private static async Task<Host> CreateHostAsync(IReadOnlyDictionary<string, string> settings)
        {
            var host = await Host.CreateAsync(library: true, settings: settings);
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode, await login.Content.ReadAsStringAsync());
            return host;
        }
    }
}
