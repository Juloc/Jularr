using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Fields.Library;

namespace Jularr.Backend.Data.Admin.Library.V1
{
    public sealed class DeleteLibraryFilesParametersV1 : BaseParameters
    {
    }

    public sealed class DeleteLibraryFilesDataV1 : BaseData
    {
        public DeleteLibraryFilesDataV1(long[] storedFileIds)
        {
            StoredFileIds = storedFileIds;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Ids))]
        public long[] StoredFileIds { get; }
    }

    // Files that could not be removed, on an unreachable library or with an unusable recycle folder, stay where they are; the reason is the most frequent one.
    public sealed class DeleteLibraryFilesResultV1 : BaseResponse
    {
        public DeleteLibraryFilesResultV1(int deletedCount, int keptCount, FileKeptReason? keptReasonId)
        {
            DeletedCount = deletedCount;
            KeptCount = keptCount;
            KeptReasonId = keptReasonId;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.DeletedCount))]
        public int DeletedCount { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.KeptCount))]
        public int KeptCount { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.KeptReasonId))]
        public FileKeptReason? KeptReasonId { get; }
    }
}
