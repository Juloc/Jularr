using Jularr.Backend.Data.Admin.Network.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Storage;

namespace Jularr.Backend.Data.Admin.Activity.V1
{
    public sealed class ReadDownloadStatisticsParametersV1 : BaseParameters
    {
    }

    // What the graphs of the Downloads overview draw: the speed of the last 24 hours per client, the last 7 days of finished downloads, the space of the download storages and the VPN tunnels.
    public sealed class DownloadStatisticsV1(int bucketMinutes, DateTime speedStart, BaseDataList<DownloadClientSpeedV1> speeds, BaseDataList<DownloadDayV1> days,
        BaseDataList<DownloadStorageSpaceV1> storages, BaseDataList<DownloadTunnelV1> tunnels) : BaseResponse
    {
        // Minutes one speed value covers.
        public int BucketMinutes { get; } = bucketMinutes;

        // The start of the first speed value; the others follow every BucketMinutes.
        public DateTime SpeedStart { get; } = speedStart;
        public BaseDataList<DownloadClientSpeedV1> Speeds { get; } = speeds;

        // Seven days, today last (UTC days).
        public BaseDataList<DownloadDayV1> Days { get; } = days;
        public BaseDataList<DownloadStorageSpaceV1> Storages { get; } = storages;
        public BaseDataList<DownloadTunnelV1> Tunnels { get; } = tunnels;
    }

    // The average speed of one client per bucket (bytes per second, 0 while it was idle or not recorded), oldest first.
    public sealed class DownloadClientSpeedV1(string key, DownloadClientKind downloadClientKindId, long? acquisitionConnectionId, string name, long[] bytesPerSecond, long peakBytesPerSecond) : BaseResponse
    {
        // The same key as ReadDownloadClientsV1 names the client with.
        public string Key { get; } = key;
        public DownloadClientKind DownloadClientKindId { get; } = downloadClientKindId;
        public long? AcquisitionConnectionId { get; } = acquisitionConnectionId;
        public string Name { get; } = name;
        public long[] BytesPerSecond { get; } = bytesPerSecond;
        public long PeakBytesPerSecond { get; } = peakBytesPerSecond;
    }

    // One UTC day of finished downloads; the success rate is null when none finished.
    public sealed class DownloadDayV1(DateOnly day, int completedCount, long completedBytes, int failedCount, decimal? successPercent) : BaseResponse
    {
        public DateOnly Day { get; } = day;
        public int CompletedCount { get; } = completedCount;
        public long CompletedBytes { get; } = completedBytes;
        public int FailedCount { get; } = failedCount;
        public decimal? SuccessPercent { get; } = successPercent;
    }

    // The folder of a download area on a storage mount with what the mount's last check measured (null while unchecked).
    public sealed class DownloadStorageSpaceV1(DownloadStorageArea downloadStorageAreaId, bool isComplete, long storageMountId, string name, long? freeBytes, long? totalBytes, long? reserveBytes) : BaseResponse
    {
        public DownloadStorageArea DownloadStorageAreaId { get; } = downloadStorageAreaId;

        // The folder of finished downloads; otherwise the one of downloads in progress.
        public bool IsComplete { get; } = isComplete;
        public long StorageMountId { get; } = storageMountId;
        public string Name { get; } = name;
        public long? FreeBytes { get; } = freeBytes;
        public long? TotalBytes { get; } = totalBytes;
        public long? ReserveBytes { get; } = reserveBytes;
    }

    // A VPN profile's tunnel as it runs now; never the keys or addresses.
    public sealed class DownloadTunnelV1(long vpnProfileId, string name, VpnTunnelPhase phase, DateTime? startedAt, long? uptimeSeconds, long receivedBytes, long sentBytes,
        string? exitCountryCode, DownloadTrafficV1 traffic) : BaseResponse
    {
        public long VpnProfileId { get; } = vpnProfileId;
        public string Name { get; } = name;
        public VpnTunnelPhase Phase { get; } = phase;
        public DateTime? StartedAt { get; } = startedAt;

        // Since the start while connected.
        public long? UptimeSeconds { get; } = uptimeSeconds;
        public long ReceivedBytes { get; } = receivedBytes;
        public long SentBytes { get; } = sentBytes;

        // The country of the tunnel's exit in upper case (for example DE); null while unknown.
        public string? ExitCountryCode { get; } = exitCountryCode;

        // What moved through the tunnel in the last 24 hours, per bucket as the speed series.
        public DownloadTrafficV1 Traffic { get; } = traffic;
    }

    // Bytes that moved through a tunnel in each bucket (not per second), oldest first, aligned with SpeedStart and BucketMinutes; 0 for a bucket without traffic.
    public sealed class DownloadTrafficV1(long[] receivedBytes, long[] sentBytes) : BaseResponse
    {
        public long[] ReceivedBytes { get; } = receivedBytes;
        public long[] SentBytes { get; } = sentBytes;
    }
}
