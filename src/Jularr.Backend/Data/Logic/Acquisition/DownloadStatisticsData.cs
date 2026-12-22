using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Storage;

namespace Jularr.Backend.Data.Logic.Acquisition
{
    // A client's pace now, as the client query adds its open downloads up.
    internal sealed class DownloadClientRateData(DownloadClientKind downloadClientKindId, long? acquisitionConnectionId, string name, long bytesPerSecond) : BaseData
    {
        public DownloadClientKind DownloadClientKindId { get; } = downloadClientKindId;
        public long? AcquisitionConnectionId { get; } = acquisitionConnectionId;
        public string Name { get; } = name;
        public long BytesPerSecond { get; } = bytesPerSecond;
    }

    // The paces of one bucket for one write, as parallel lists; the bucket's rows are added to, and what is past retention leaves.
    internal sealed class DownloadSpeedSaveData(string[] clientKeys, long[] bytesPerSecond, DateTime bucketStart, DateTime cutoff) : BaseData
    {
        public string[] ClientKeys { get; } = clientKeys;
        public long[] BytesPerSecond { get; } = bytesPerSecond;
        public DateTime BucketStart { get; } = bucketStart;
        public DateTime Cutoff { get; } = cutoff;
    }

    internal sealed class DownloadStatisticsWindowData(DateTime from, DateOnly today) : BaseData
    {
        public DateTime From { get; } = from;
        public DateOnly Today { get; } = today;
    }

    internal sealed class DownloadSpeedRowData(string clientKey, DateTime bucketStart, long byteSum, int sampleCount) : BaseData
    {
        public string ClientKey { get; } = clientKey;
        public DateTime BucketStart { get; } = bucketStart;
        public long ByteSum { get; } = byteSum;
        public int SampleCount { get; } = sampleCount;
    }

    internal sealed class DownloadDayRowData(DateOnly day, int completedCount, long completedBytes, int failedCount) : BaseData
    {
        public DateOnly Day { get; } = day;
        public int CompletedCount { get; } = completedCount;
        public long CompletedBytes { get; } = completedBytes;
        public int FailedCount { get; } = failedCount;
    }

    internal sealed class DownloadStorageRowData(DownloadStorageArea downloadStorageAreaId, bool isComplete, long storageMountId, string name, long? freeBytes, long? totalBytes, long? reserveBytes) : BaseData
    {
        public DownloadStorageArea DownloadStorageAreaId { get; } = downloadStorageAreaId;
        public bool IsComplete { get; } = isComplete;
        public long StorageMountId { get; } = storageMountId;
        public string Name { get; } = name;
        public long? FreeBytes { get; } = freeBytes;
        public long? TotalBytes { get; } = totalBytes;
        public long? ReserveBytes { get; } = reserveBytes;
    }

    // What moved through each tunnel since the last pass, as parallel lists, for one bucket.
    internal sealed class VpnTrafficSaveData(long[] vpnProfileIds, long[] receivedBytes, long[] sentBytes, DateTime bucketStart, DateTime cutoff) : BaseData
    {
        public long[] VpnProfileIds { get; } = vpnProfileIds;
        public long[] ReceivedBytes { get; } = receivedBytes;
        public long[] SentBytes { get; } = sentBytes;
        public DateTime BucketStart { get; } = bucketStart;
        public DateTime Cutoff { get; } = cutoff;
    }

    internal sealed class VpnTrafficRowData(long vpnProfileId, DateTime bucketStart, long receivedBytes, long sentBytes) : BaseData
    {
        public long VpnProfileId { get; } = vpnProfileId;
        public DateTime BucketStart { get; } = bucketStart;
        public long ReceivedBytes { get; } = receivedBytes;
        public long SentBytes { get; } = sentBytes;
    }

    internal sealed class VpnProfileNameData(long id, string name) : BaseData
    {
        public long Id { get; } = id;
        public string Name { get; } = name;
    }
}
