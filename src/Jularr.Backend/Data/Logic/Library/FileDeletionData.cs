using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Acquisition;
using Jularr.Backend.Data.Fields.Instance;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Storage;

namespace Jularr.Backend.Data.Logic.Library
{
    internal sealed class DeletableFilesQueryData : BaseData
    {
        public DeletableFilesQueryData(long[] storedFileIds)
        {
            StoredFileIds = storedFileIds;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Ids))]
        public long[] StoredFileIds { get; }
    }

    // A file an administrator chose, or a subtitle beside a chosen media file, with the library it lies in.
    internal sealed class DeletableFileData : BaseData
    {
        public DeletableFileData(long storedFileId, long storageMountId, string rootPath, string relativePath, bool isMissing, bool isMedia, long? setAssetId)
        {
            SetAssetId = setAssetId;
            StoredFileId = storedFileId;
            StorageMountId = storageMountId;
            RootPath = rootPath;
            RelativePath = relativePath;
            IsMissing = isMissing;
            IsMedia = isMedia;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id))]
        public long StoredFileId { get; }

        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.Id))]
        public long StorageMountId { get; }

        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.RelativePath))]
        public string RootPath { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.RelativePath))]
        public string RelativePath { get; }

        // The asset of a game's file: its files go together.
        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id), false)]
        public long? SetAssetId { get; }

        // A file a scan no longer finds has nothing to delete on disk; only its record goes.
        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.IsMissing))]
        public bool IsMissing { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.IsMedia))]
        public bool IsMedia { get; }
    }

    internal sealed class DeletedFilesData : BaseData
    {
        public DeletedFilesData(string files, bool unmonitorsDeletedUnits)
        {
            Files = files;
            UnmonitorsDeletedUnits = unmonitorsDeletedUnits;
        }

        // JSON rows of StoredFileId; recycled ones add StorageMountId, FolderPath and RecycledPath.
        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Payload))]
        public string Files { get; }

        [DataField(typeof(InstanceSettingsFields), nameof(InstanceSettingsFields.UnmonitorsDeletedUnits))]
        public bool UnmonitorsDeletedUnits { get; }
    }

    // The unit (an episode, a volume, a track) or the season whose files an administrator deletes at once.
    internal sealed class WorkUnitFilesQueryData : BaseData
    {
        public WorkUnitFilesQueryData(long workId, long workUnitId)
        {
            WorkId = workId;
            WorkUnitId = workUnitId;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitId))]
        public long WorkUnitId { get; }
    }

    internal sealed class WorkUnitFileData : BaseData
    {
        public WorkUnitFileData(long storedFileId)
        {
            StoredFileId = storedFileId;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id))]
        public long StoredFileId { get; }
    }

    // What the unit is and whether a target wants its Work: only a season, an episode and a volume have a switch.
    internal sealed class WorkUnitTargetData : BaseData
    {
        public WorkUnitTargetData(WorkUnitType workUnitTypeId, long? wantedItemId)
        {
            WorkUnitTypeId = workUnitTypeId;
            WantedItemId = wantedItemId;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitTypeId))]
        public WorkUnitType WorkUnitTypeId { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.Id), false)]
        public long? WantedItemId { get; }
    }
}
