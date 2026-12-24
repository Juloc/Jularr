using System.Security.Cryptography;
using Jularr.Backend.Data.Admin.Backup.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Operation;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Operation;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Database;
using Jularr.Integrations.Logic.Database;
using Microsoft.Extensions.Options;
using OperationKind = Jularr.Backend.Data.Enums.Operation.OperationType;

namespace Jularr.Backend.Service.Admin.Backup.V1
{
    [ServiceEndpoint("GET", "/api/v1/admin/backups")]
    public sealed class ReadBackupsV1 : AdminService<BackupsParametersV1>
    {
        private readonly BackupOptions _options;
        private readonly PostgresBackupTools _tools;

        internal ReadBackupsV1(IOptions<BackupOptions> options, PostgresBackupTools tools)
        {
            _options = options.Value;
            _tools = tools;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BackupsV1>()];
        protected override ModuleRequirement GetInstanceModules(BackupsParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(BackupsParametersV1 parameters, Type resultType) => new("backup.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // The latest backup operation and whether setup still accepts a restore.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    coalesce(latest."OperationStatusTypeId" IN (1, 2), FALSE) AS "IsRunning",
                    latest."ErrorKey",
                    setup."CompletedAt" IS NULL AS "CanRestore"
                FROM
                    "InstanceSetupState" AS setup
                    LEFT JOIN LATERAL (
                        SELECT
                            operation."OperationStatusTypeId",
                            operation."ErrorKey"
                        FROM
                            "Operations" AS operation
                        WHERE
                            operation."OperationTypeId" = 3
                        ORDER BY
                            operation."CreatedAt" DESC,
                            operation."Id" DESC
                        LIMIT 1
                    ) AS latest ON TRUE
                WHERE
                    setup."Id" = 1;
                """;
            var state = await Context.ReadSql.ReadRequiredAsync<BackupStateData>(sql, CancellationToken);
            var chosen = await Context.ReadBackupFolderAsync(CancellationToken);
            var folder = BackupFiles.Folder(chosen, _options);
            var items = BackupFiles.List(folder);
            return new BackupsV1(new BaseDataList<BackupV1>(items.Select(item => new BackupV1(item.Name, item.CreatedAt, item.SizeBytes, item.IsCompatible, item.IsSealed, item.Kind))), _tools.CanBackUp,
                state.IsRunning, state.ErrorKey, state.CanRestore && _tools.CanRestore, folder, chosen);
        }
    }

    [ServiceEndpoint("POST", "/api/v1/admin/backups")]
    public sealed class QueueBackupV1 : AdminService<BackupsParametersV1, NoData>
    {
        private readonly BackupOptions _options;
        private readonly PostgresBackupTools _tools;
        private readonly WorkSignals _signals;

        internal QueueBackupV1(IOptions<BackupOptions> options, PostgresBackupTools tools, WorkSignals signals)
        {
            _options = options.Value;
            _tools = tools;
            _signals = signals;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Create;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(BackupsParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(BackupsParametersV1 parameters, Type resultType) => new("backup.update");

        protected override async Task<IServiceOutput> OnCreate()
        {
            if (!_tools.CanBackUp)
            {
                throw new ServiceUnavailableException("backup_unavailable");
            }

            return new UpdateResult(await Context.QueueBackupAsync(new OperationCreationData(OperationKind.Backup, null, Auth.AccountId), CancellationToken));
        }

        protected override void OnCommitted() => _signals.Backups.Notify();
    }

    [ServiceEndpoint("POST", "/api/v1/admin/backups/{name}/removal")]
    public sealed class DeleteBackupV1 : AdminService<BackupParametersV1, NoData>
    {
        private readonly BackupOptions _options;

        internal DeleteBackupV1(IOptions<BackupOptions> options)
        {
            _options = options.Value;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(BackupParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(BackupParametersV1 parameters, Type resultType) => new("backup.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var folder = BackupFiles.Folder(await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadBackupFolderAsync(ct), CancellationToken), _options);
            Directory.Delete(BackupFiles.Resolve(folder, Parameters.Name), true);
            return new UpdateResult(true);
        }
    }

    // Where backups go. A folder must exist and take a file; inside a container it must be mounted there. Empty goes back to the default.
    [ServiceEndpoint("PUT", "/api/v1/admin/backups/folder")]
    public sealed class SaveBackupFolderV1 : AdminService<BackupsParametersV1, SaveBackupFolderDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(BackupsParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(BackupsParametersV1 parameters, Type resultType) => new("backup.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            var folder = string.IsNullOrWhiteSpace(Data.Folder) ? null : Data.Folder;
            if (folder is not null && !BackupFiles.IsUsable(folder))
            {
                throw new DataValidationException(nameof(SaveBackupFolderDataV1.Folder), "backup_folder_unusable");
            }

            await Context.SaveBackupFolderAsync(new BackupFolderData(folder), CancellationToken);
            return new UpdateResult(true);
        }
    }

    [ServiceEndpoint("POST", "/api/v1/admin/backups/{name}/restore")]
    public sealed class RestoreBackupV1 : AdminService<BackupParametersV1, RestoreBackupDataV1>
    {
        private static readonly SemaphoreSlim Running = new(1, 1);
        private readonly BackupOptions _options;
        private readonly PostgresBackupTools _tools;

        internal RestoreBackupV1(IOptions<BackupOptions> options, PostgresBackupTools tools)
        {
            _options = options.Value;
            _tools = tools;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(BackupParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(BackupParametersV1 parameters, Type resultType) => new("backup.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // A backup replaces only an instance that has not finished setup.
            var open = await Context.ExecuteBatchAsync((ctx, ct) =>
            {
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        setup."CompletedAt" IS NULL AS "CanRestore"
                    FROM
                        "InstanceSetupState" AS setup
                    WHERE
                        setup."Id" = 1;
                    """;
                return ctx.ReadSql.ReadRequiredAsync<BackupRestoreData>(sql, ct);
            }, CancellationToken);
            if (!open.CanRestore)
            {
                throw new DataValidationException(nameof(BackupParametersV1.Name), "setup_completed");
            }

            var root = BackupFiles.Folder(await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadBackupFolderAsync(ct), CancellationToken), _options);
            var folder = BackupFiles.Resolve(root, Parameters.Name);
            if (!BackupFiles.List(root).Any(item => item.Name == Parameters.Name && item.IsCompatible))
            {
                throw new DataValidationException(nameof(BackupParametersV1.Name), "backup_incompatible");
            }

            // One restore at a time; the key ring first, so a failure leaves the database untouched.
            if (!await Running.WaitAsync(0, CancellationToken))
            {
                throw new ServiceUnavailableException("backup_running");
            }

            try
            {
                byte[]? baseKey = null;
                var sealedKeys = Path.Combine(folder, BackupFiles.SealedKeysName);
                if (File.Exists(sealedKeys))
                {
                    try
                    {
                        baseKey = BackupFiles.UnsealKeys(sealedKeys, _options.KeyDirectory, Data.Passphrase ?? "");
                    }
                    catch (CryptographicException)
                    {
                        throw new DataValidationException(nameof(Data.Passphrase), "backup_passphrase");
                    }
                }

                BackupFiles.CopyKeys(Path.Combine(folder, "keys"), _options.KeyDirectory);
                var plainBaseKey = Path.Combine(folder, BackupFiles.BaseKeyName);
                if (File.Exists(plainBaseKey))
                {
                    baseKey = File.ReadAllBytes(plainBaseKey);
                }
                try
                {
                    await _tools.RestoreAsync(Path.Combine(folder, BackupFiles.DumpName), CancellationToken);
                }
                catch (PostgresToolException exception)
                {
                    throw new ServiceUnavailableException(exception.Code, exception);
                }

                // Only now is the database the one that key seals.
                if (baseKey is not null && _options.BaseKeyFile is { } keyFile)
                {
                    BackupFiles.RestoreBaseKey(keyFile, baseKey);
                }
            }
            finally
            {
                Running.Release();
            }

            return new UpdateResult(true);
        }
    }
}
