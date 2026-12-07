using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Operation;

namespace Jularr.Backend.Data.Logic.Operation
{
    internal sealed class BackupAttemptData : BaseData
    {
        public BackupAttemptData(bool hasRecentAttempt)
        {
            HasRecentAttempt = hasRecentAttempt;
        }

        [DataField(typeof(BackupFields), nameof(BackupFields.HasRecentAttempt))]
        public bool HasRecentAttempt { get; }
    }

    // A person asked for the backup ("Back up now"); scheduled ones have no requester.
    internal sealed class BackupRequestData : BaseData
    {
        public BackupRequestData(bool isManual)
        {
            IsManual = isManual;
        }

        [DataField(typeof(BackupFields), nameof(BackupFields.IsManual))]
        public bool IsManual { get; }
    }

    internal sealed class BackupStateData : BaseData
    {
        public BackupStateData(bool isRunning, string? errorKey, bool canRestore)
        {
            IsRunning = isRunning;
            ErrorKey = errorKey;
            CanRestore = canRestore;
        }

        [DataField(typeof(BackupFields), nameof(BackupFields.IsRunning))]
        public bool IsRunning { get; }

        [DataField(typeof(OperationFields), nameof(OperationFields.ErrorKey))]
        public string? ErrorKey { get; }

        [DataField(typeof(BackupFields), nameof(BackupFields.CanRestore))]
        public bool CanRestore { get; }
    }

    // Only an instance that has not finished setup is replaced.
    internal sealed class BackupRestoreData : BaseData
    {
        public BackupRestoreData(bool canRestore)
        {
            CanRestore = canRestore;
        }

        [DataField(typeof(BackupFields), nameof(BackupFields.CanRestore))]
        public bool CanRestore { get; }
    }
}

namespace Jularr.Backend.Data.Logic.Operation
{
    internal sealed class BackupFolderData : BaseData
    {
        public BackupFolderData(string? backupPath)
        {
            BackupPath = backupPath;
        }

        [DataField(typeof(Fields.Instance.InstanceSettingsFields), nameof(Fields.Instance.InstanceSettingsFields.BackupPath), false)]
        public string? BackupPath { get; }
    }
}
