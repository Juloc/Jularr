using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Integrations.Logic.Database;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Jularr.Backend.Service.Core
{
    // The one installation and upgrade owner. An empty database receives the baselines (schema version 1). A database of the frozen baseline
    // without a version table is checked for completeness and marked version 1. A versioned database receives the missing numbered migrations
    // (database/migrations) after a backup, all in one transaction together with their version entries.
    internal partial class DatabaseBaseline : IHostedService
    {
        private readonly string _connectionString;
        private readonly BackupOptions _backup;
        private readonly PostgresBackupTools _tools;
        private readonly IReadOnlyList<DatabaseMigration> _migrations;
        private readonly ILogger _logger;

        // Told what the start is doing (the backup, which migration) so a status page can show it; null when nobody listens.
        internal Action<DatabaseUpgradeProgress>? Progress { get; set; }

        // The embedded database/migrations/NNNN_name.sql scripts from version 2; the baselines (version 1) are frozen.
        internal static IReadOnlyList<DatabaseMigration> Migrations { get; } = DatabaseMigration.Embedded(typeof(DatabaseBaseline).Assembly);

        public static int CurrentVersion => 1 + Migrations.Count;
        public static string CurrentFingerprint => Fingerprint(CurrentVersion, Migrations);

        internal DatabaseBaseline(string connectionString, BackupOptions? backup = null, PostgresBackupTools? tools = null, IReadOnlyList<DatabaseMigration>? migrations = null, ILogger? logger = null)
        {
            _connectionString = connectionString;
            _logger = logger ?? NullLogger.Instance;
            _backup = backup ?? new BackupOptions();
            _tools = tools ?? new PostgresBackupTools();
            _migrations = migrations ?? Migrations;
            for (var index = 0; index < _migrations.Count; index++)
            {
                if (_migrations[index].Version != index + 2)
                {
                    throw new InvalidDataException("Database migrations must be contiguous, starting at version 2.");
                }
            }
        }

        [GeneratedRegex(@"\A\s*BEGIN;|COMMIT;\s*\z")]
        private static partial Regex Wrapper();

        // The order of a new installation.
        public static readonly string[] Baselines = ["Account", "Instance", "Media", "Acquisition", "Storage", "Library", "Playback", "Schema"];

        // Set once this process made its update backup, or installed into an empty database (there is nothing to lose then).
        private bool _nothingToBackUp;

        public virtual async Task StartAsync(CancellationToken cancellationToken)
        {
            await using var connection = new NpgsqlConnection(_connectionString);
            await OpenAsync(connection, cancellationToken);

            // The lock is kept while backing up, without a long database transaction: two instances never migrate at the same time.
            await using (var schemaLock = new NpgsqlCommand("SELECT pg_advisory_lock(1247104082);", connection))
            {
                await schemaLock.ExecuteNonQueryAsync(cancellationToken);
            }

            try
            {
                await UpgradeAsync(connection, cancellationToken);
            }
            finally
            {
                if (connection.State == global::System.Data.ConnectionState.Open)
                {
                    await using var unlock = new NpgsqlCommand("SELECT pg_advisory_unlock(1247104082);", connection);
                    await unlock.ExecuteNonQueryAsync(CancellationToken.None);
                }
            }
        }

        // How long the start waits for a database that is not up yet (a host reboot starts both containers at once); the status page shows "checking".
        internal TimeSpan ConnectRetryFor { get; set; } = TimeSpan.FromSeconds(60);
        internal TimeSpan ConnectRetryDelay { get; set; } = TimeSpan.FromSeconds(2);

        // Opens the connection, retrying while the database is only late (refused or still starting up). A wrong password or name is not late and
        // fails at once. A database that stays unreachable becomes a refusal with a code, so the maintenance page can say so.
        private async Task OpenAsync(NpgsqlConnection connection, CancellationToken ct)
        {
            var clock = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    await connection.OpenAsync(ct);
                    return;
                }
                catch (Exception exception) when (exception is NpgsqlException or global::System.Net.Sockets.SocketException or TimeoutException)
                {
                    if (IsLate(exception) && clock.Elapsed < ConnectRetryFor)
                    {
                        _logger.LogWarning("The database is not reachable yet ({Reason}); trying again.", exception.Message);
                        await Task.Delay(ConnectRetryDelay, ct);
                        continue;
                    }

                    throw new DatabaseUpgradeException("database", "The database could not be opened: " + exception.Message, exception, "database_unreachable");
                }
            }
        }

        // Refused, no route, timed out, or PostgreSQL's "starting up" (57P03); never a rejected sign-in or a missing database.
        private static bool IsLate(Exception exception) =>
            exception is TimeoutException or global::System.Net.Sockets.SocketException
            || exception is NpgsqlException { IsTransient: true }
            || exception is PostgresException { SqlState: "57P03" };

        private async Task UpgradeAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
        {
            int installedVersion;
            bool legacy;
            await using (var transaction = await connection.BeginTransactionAsync(cancellationToken))
            {
                bool isEmpty;
                await using (var empty = new NpgsqlCommand("SELECT NOT EXISTS (SELECT 1 FROM pg_catalog.pg_tables WHERE schemaname = current_schema());", connection, transaction))
                {
                    isEmpty = (bool)(await empty.ExecuteScalarAsync(cancellationToken))!;
                }

                if (isEmpty)
                {
                    await InstallFreshAsync(connection, transaction, cancellationToken);
                    await ApplyMigrationsAsync(connection, transaction, 1, cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    _nothingToBackUp = true;
                    return;
                }

                legacy = !await HasVersionTableAsync(connection, transaction, cancellationToken);
                if (legacy)
                {
                    // The baseline of an earlier build, before the version table existed: version 1 once it is complete.
                    installedVersion = 1;
                }
                else
                {
                    installedVersion = await ReadVersionAsync(connection, transaction, cancellationToken);
                    if (installedVersion == 1 + _migrations.Count)
                    {
                        return;
                    }
                }

                await transaction.CommitAsync(cancellationToken);
            }

            if (legacy)
            {
                await VerifyLegacyBaselineAsync(connection, cancellationToken);
            }

            // Nothing to migrate: no backup. Otherwise the backup comes first, and when it cannot be made the update does not run.
            var isBackedUp = _migrations.Any(migration => migration.Version > installedVersion);
            if (isBackedUp)
            {
                await BackUpAsync(connection, installedVersion, cancellationToken);
            }

            await using var migrationTransaction = await connection.BeginTransactionAsync(cancellationToken);
            if (legacy)
            {
                if (await HasVersionTableAsync(connection, migrationTransaction, cancellationToken))
                {
                    throw new DatabaseUpgradeException("baseline", "The database schema changed during its pre-upgrade backup. No migrations were applied.", code: "changed_during_backup");
                }

                await ApplyBaselineAsync(connection, migrationTransaction, "Schema", cancellationToken);
                await RecordVersionAsync(connection, migrationTransaction, 1, cancellationToken);
            }
            else if (await ReadVersionAsync(connection, migrationTransaction, cancellationToken) != installedVersion)
            {
                throw new DatabaseUpgradeException(NameOf(installedVersion), "The database schema changed during its pre-upgrade backup. No migrations were applied.", code: "changed_during_backup");
            }

            var migrating = Stopwatch.StartNew();
            await ApplyMigrationsAsync(connection, migrationTransaction, installedVersion, cancellationToken);
            await migrationTransaction.CommitAsync(cancellationToken);
            _logger.LogInformation("Database migrations took {Seconds:0.0} s.", migrating.Elapsed.TotalSeconds);
            if (isBackedUp)
            {
                await PruneBackupsAsync(connection, cancellationToken);
            }
        }

        private async Task BackUpAsync(NpgsqlConnection connection, int installedVersion, CancellationToken cancellationToken)
        {
            bool requiresKeys;
            await using (var accounts = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM \"Accounts\");", connection))
            {
                requiresKeys = (bool)(await accounts.ExecuteScalarAsync(cancellationToken))!;
            }

            var clock = Stopwatch.StartNew();
            Progress?.Invoke(new DatabaseUpgradeProgress(DatabaseUpgradePhase.BackingUp));
            var folder = await ReadBackupFolderAsync(connection, cancellationToken);
            if (BackupFiles.IsUnusableChoice(folder, _backup.Path))
            {
                throw new DatabaseUpgradeException("backup", "The backup folder chosen in the settings does not exist or cannot be written to. No migration was applied.", code: "backup_folder_unusable");
            }

            try
            {
                await BackupFiles.CreateAsync(BackupFiles.In(_backup, folder), _tools, DateTime.UtcNow, installedVersion, Fingerprint(installedVersion, _migrations), BackupKindType.Update, cancellationToken, requiresKeys);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw new DatabaseUpgradeException("backup", "The backup before the update could not be made (" + exception.Message + "). No migration was applied.", exception, ToolCode(exception));
            }

            _nothingToBackUp = true;
            _logger.LogInformation("Backup before the update took {Seconds:0.0} s.", clock.Elapsed.TotalSeconds);
        }

        // For a start that brings no migration of its own but is about to run others on this database; the database is current here.
        internal async Task BackUpOnceAsync(CancellationToken cancellationToken)
        {
            if (_nothingToBackUp)
            {
                return;
            }

            await using var connection = new NpgsqlConnection(_connectionString);
            await OpenAsync(connection, cancellationToken);
            await BackUpAsync(connection, CurrentVersionOf(_migrations), cancellationToken);
            await PruneBackupsAsync(connection, cancellationToken);
        }

        private static int CurrentVersionOf(IReadOnlyList<DatabaseMigration> migrations) => 1 + migrations.Count;

        // The Owner's backup folder, else the default. Read through JSON, so it works before the migration that adds the setting has run.
        private async Task<string> ReadBackupFolderAsync(NpgsqlConnection connection, CancellationToken ct)
        {
            await using var read = new NpgsqlCommand("SELECT to_jsonb(settings) ->> 'BackupPath' FROM \"InstanceSettings\" AS settings WHERE settings.\"Id\" = 1;", connection);
            return BackupFiles.Folder(await read.ExecuteScalarAsync(ct) as string, _backup);
        }

        // The update backup counts towards the Owner's limit like a scheduled one. Pruning never stops the start: the update is already applied.
        private async Task PruneBackupsAsync(NpgsqlConnection connection, CancellationToken ct)
        {
            try
            {
                await using var keep = new NpgsqlCommand("SELECT \"BackupKeep\" FROM \"InstanceSettings\" WHERE \"Id\" = 1;", connection);
                var limit = await keep.ExecuteScalarAsync(ct) as short? ?? throw new InvalidDataException("The instance settings have no backup limit.");
                BackupFiles.Prune(await ReadBackupFolderAsync(connection, ct), limit);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(exception, "Old backups could not be removed after the update.");
            }
        }

        private static async Task<bool> HasVersionTableAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken ct)
        {
            await using var marker = new NpgsqlCommand("SELECT to_regclass('\"DatabaseSchemaVersions\"') IS NOT NULL;", connection, transaction);
            return (bool)(await marker.ExecuteScalarAsync(ct))!;
        }

        // Completeness of an existing database without a version table: the baselines are installed into a scratch schema inside a transaction
        // that is rolled back, and every column of that installation (tables and views) must exist in the database. Nothing is changed.
        private static async Task VerifyLegacyBaselineAsync(NpgsqlConnection connection, CancellationToken ct)
        {
            string current;
            await using (var schema = new NpgsqlCommand("SELECT current_schema();", connection))
            {
                current = (string)(await schema.ExecuteScalarAsync(ct))!;
            }

            var missing = new List<string>();
            await using (var transaction = await connection.BeginTransactionAsync(ct))
            {
                await using (var scratch = new NpgsqlCommand("CREATE SCHEMA jularr_baseline_check; SELECT set_config('search_path', 'jularr_baseline_check,' || quote_ident(@Current) || ',public', true);", connection, transaction))
                {
                    scratch.Parameters.AddWithValue("Current", current);
                    await scratch.ExecuteNonQueryAsync(ct);
                }

                // The version table (Schema) is what such a database lacks; everything else must be there.
                foreach (var name in Baselines.Where(name => name != "Schema"))
                {
                    await ApplyBaselineAsync(connection, transaction, name, ct);
                }

                await using (var compare = new NpgsqlCommand(
                    """
                    SELECT expected.table_name || '.' || expected.column_name
                    FROM information_schema.columns expected
                    WHERE expected.table_schema = 'jularr_baseline_check'
                      AND NOT EXISTS (SELECT 1 FROM information_schema.columns actual
                                      WHERE actual.table_schema = @Current AND actual.table_name = expected.table_name
                                        AND actual.column_name = expected.column_name AND actual.udt_name = expected.udt_name)
                    ORDER BY 1;
                    """, connection, transaction))
                {
                    compare.Parameters.AddWithValue("Current", current);
                    await using var reader = await compare.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                    {
                        missing.Add(reader.GetString(0));
                    }
                }

                await transaction.RollbackAsync(ct);
            }

            if (missing.Count > 0)
            {
                throw new DatabaseUpgradeException("baseline", "The database has no schema version table and does not match the baseline of schema version 1 (missing: "
                    + string.Join(", ", missing.Take(10)) + (missing.Count > 10 ? ", ..." : "") + "). It was not changed.");
            }
        }

        private async Task InstallFreshAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken ct)
        {
            foreach (var name in Baselines)
            {
                try
                {
                    await ApplyBaselineAsync(connection, transaction, name, ct);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    throw new DatabaseUpgradeException("baseline " + name, exception.Message, exception, "install_failed");
                }
            }

            await RecordVersionAsync(connection, transaction, 1, ct);
        }

        private static async Task ApplyBaselineAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string name, CancellationToken ct)
        {
            using var reader = new StreamReader(typeof(DatabaseBaseline).Assembly.GetManifestResourceStream("Jularr.Database." + name + ".sql")!);
            var text = await reader.ReadToEndAsync(ct);
            if (Wrapper().Count(text) != 2 || text.Split("COMMIT;").Length != 2)
            {
                throw new InvalidDataException("The " + name + " baseline must be exactly one BEGIN ... COMMIT block.");
            }

            // No command timeout: a schema step on a large database takes as long as it takes; the start's token can still cancel it.
            await using var baseline = new NpgsqlCommand(Wrapper().Replace(text, ""), connection, transaction) { CommandTimeout = 0 };
            await baseline.ExecuteNonQueryAsync(ct);
        }

        // All pending migrations and their version entries share one transaction: a failure leaves the database exactly as it was.
        private async Task ApplyMigrationsAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, int installedVersion, CancellationToken ct)
        {
            var pending = _migrations.Where(migration => migration.Version > installedVersion).ToList();
            foreach (var migration in pending)
            {
                Progress?.Invoke(new DatabaseUpgradeProgress(DatabaseUpgradePhase.Migrating, pending.IndexOf(migration) + 1, pending.Count));
                try
                {
                    // An index or an update over a large catalog runs longer than the connection's default 30 s.
                    await using var command = new NpgsqlCommand(migration.Statement, connection, transaction) { CommandTimeout = 0 };
                    await command.ExecuteNonQueryAsync(ct);
                    await RecordVersionAsync(connection, transaction, migration.Version, ct);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    throw new DatabaseUpgradeException(migration.Name, exception.Message, exception);
                }
            }
        }

        // The code of the backup tool's failure somewhere in the exception chain, or null.
        private static string? ToolCode(Exception exception)
        {
            for (var current = exception; current is not null; current = current.InnerException)
            {
                if (current is Jularr.Integrations.Data.Database.PostgresToolException tool)
                {
                    return tool.Code;
                }
            }

            return null;
        }

        private string NameOf(int version) => version == 1 ? "baseline"
            : version > 1 && version - 2 < _migrations.Count ? _migrations[version - 2].Name
            : "version " + version.ToString(global::System.Globalization.CultureInfo.InvariantCulture);

        // The readiness probe: on a connection of its own (no lane's pool), within the limit, the database answers with this release's schema version.
        internal async Task<bool> IsCurrentAsync(TimeSpan limit, CancellationToken ct)
        {
            var seconds = Math.Max(1, (int)Math.Ceiling(limit.TotalSeconds));
            var probe = new NpgsqlConnectionStringBuilder(_connectionString) { Pooling = false, Timeout = seconds, CommandTimeout = seconds, ApplicationName = "jularr-health" };
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(limit);
            await using var connection = new NpgsqlConnection(probe.ConnectionString);
            await connection.OpenAsync(deadline.Token);
            await using var version = new NpgsqlCommand("SELECT max(\"Version\") FROM \"DatabaseSchemaVersions\";", connection);
            return await version.ExecuteScalarAsync(deadline.Token) is int installed && installed == 1 + _migrations.Count;
        }

        private async Task<int> ReadVersionAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken ct)
        {
            await using var versions = new NpgsqlCommand("SELECT \"Version\", \"Fingerprint\" FROM \"DatabaseSchemaVersions\" ORDER BY \"Version\";", connection, transaction);
            await using var reader = await versions.ExecuteReaderAsync(ct);
            var version = 0;
            while (await reader.ReadAsync(ct))
            {
                var next = reader.GetInt32(0);
                if (next > 1 + _migrations.Count)
                {
                    throw new DatabaseUpgradeException(NameOf(next), "The database belongs to a newer Jularr release. Start a compatible image or recover the previous image and backup together.", code: "database_newer");
                }

                if (next != version + 1 || reader.GetString(1) != Fingerprint(next, _migrations))
                {
                    throw new DatabaseUpgradeException(NameOf(next), "The recorded checksum of this applied migration differs from the one in this release (a migration was changed after it was applied, or a version is missing). No schema changes were applied.", code: "history_mismatch");
                }

                version = next;
            }

            return version > 0 ? version : throw new DatabaseUpgradeException("baseline", "The database schema history is empty. No schema changes were applied.");
        }

        private async Task RecordVersionAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, int version, CancellationToken ct)
        {
            await using var command = new NpgsqlCommand("INSERT INTO \"DatabaseSchemaVersions\" (\"Version\", \"Name\", \"Fingerprint\") VALUES (@Version, @Name, @Fingerprint);", connection, transaction);
            command.Parameters.AddWithValue("Version", version);
            command.Parameters.AddWithValue("Name", NameOf(version));
            command.Parameters.AddWithValue("Fingerprint", Fingerprint(version, _migrations));
            await command.ExecuteNonQueryAsync(ct);
        }

        // The cumulative SHA-256 of the baselines (line endings normalized) and of every migration up to the version; version 1 is the baseline alone.
        internal static string Fingerprint(int version, IReadOnlyList<DatabaseMigration> migrations)
        {
            if (version < 1 || version > migrations.Count + 1)
            {
                throw new ArgumentOutOfRangeException(nameof(version));
            }

            var content = new StringBuilder();
            foreach (var name in Baselines)
            {
                using var reader = new StreamReader(typeof(DatabaseBaseline).Assembly.GetManifestResourceStream("Jularr.Database." + name + ".sql")!);
                content.Append(name).Append('\n').Append(reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal));
            }

            foreach (var migration in migrations.Take(version - 1))
            {
                content.Append(migration.Version.ToString(global::System.Globalization.CultureInfo.InvariantCulture)).Append('\n')
                    .Append(migration.Statement.Replace("\r\n", "\n", StringComparison.Ordinal));
            }

            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content.ToString())));
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    internal sealed partial class DatabaseMigration(int version, string name, string statement)
    {
        public int Version { get; } = version;
        public string Name { get; } = name;
        public string Statement { get; } = statement;

        [GeneratedRegex(@"\AJularr\.Database\.Migrations\.(?<name>(?<version>\d{4})_[a-z0-9]+(?:_[a-z0-9]+)*)\.sql\z")]
        private static partial Regex Resource();

        // database/migrations/NNNN_short_name.sql, embedded as Jularr.Database.Migrations.NNNN_short_name.sql; NNNN is the schema version it creates (from 0002).
        public static IReadOnlyList<DatabaseMigration> Embedded(Assembly assembly)
        {
            var migrations = new List<DatabaseMigration>();
            foreach (var resource in assembly.GetManifestResourceNames().Where(name => name.StartsWith("Jularr.Database.Migrations.", StringComparison.Ordinal)))
            {
                var match = Resource().Match(resource);
                if (!match.Success)
                {
                    throw new InvalidDataException("The embedded migration " + resource + " must be named NNNN_short_name.sql.");
                }

                using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
                migrations.Add(new DatabaseMigration(int.Parse(match.Groups["version"].Value, global::System.Globalization.CultureInfo.InvariantCulture), match.Groups["name"].Value, reader.ReadToEnd()));
            }

            return [.. migrations.OrderBy(migration => migration.Version)];
        }
    }

    // A failed or refused database update: the step that failed (a migration name, "backup" or "baseline") and why.
    public sealed class DatabaseUpgradeException(string migration, string reason, Exception? inner = null, string? code = null)
        : InvalidOperationException("Database update failed at " + migration + ": " + reason, inner)
    {
        public string Migration { get; } = migration;
        public string Reason { get; } = reason;

        // A short machine code (a PostgresToolException code such as backup_disk_full) the maintenance page may turn into a hint; never the message.
        public string? Code { get; } = code;
    }
}
