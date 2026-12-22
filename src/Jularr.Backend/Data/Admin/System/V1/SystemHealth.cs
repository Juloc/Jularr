using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Instance;
using Jularr.Backend.Data.Fields.Instance;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.Admin.System.V1
{
    public sealed class ReadSystemHealthParametersV1 : BaseParameters
    {
    }

    // What the Owner needs to see at a glance: tools, queues, storage, backups and the library's size.
    public sealed class SystemHealthV1 : BaseResponse
    {
        public SystemHealthV1(long databaseBytes, long queuedOperations, long failedOperations, long profiles, long storageOffline, long catalogWorks, DateTime? catalogCountedAt, DateTime? lastBackupAt,
            BaseDataList<ToolStateV1> tools, BaseDataList<MediaTypeCountV1> library)
        {
            DatabaseBytes = databaseBytes;
            QueuedOperations = queuedOperations;
            FailedOperations = failedOperations;
            Profiles = profiles;
            StorageOffline = storageOffline;
            CatalogWorks = catalogWorks;
            CatalogCountedAt = catalogCountedAt;
            LastBackupAt = lastBackupAt;
            Tools = tools;
            Library = library;
        }

        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.Bytes))]
        public long DatabaseBytes { get; }

        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.Count))]
        public long QueuedOperations { get; }

        // Failures not yet dismissed.
        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.Count))]
        public long FailedOperations { get; }

        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.Count))]
        public long Profiles { get; }

        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.Count))]
        public long StorageOffline { get; }

        // Titles only the catalog knows (no tie to the library) as the worker counted them at CatalogCountedAt (0 while that is null: not counted yet);
        // the library's own titles are counted per type below.
        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.Count))]
        public long CatalogWorks { get; }

        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.At))]
        public DateTime? CatalogCountedAt { get; }

        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.At))]
        public DateTime? LastBackupAt { get; }

        public BaseDataList<ToolStateV1> Tools { get; }

        // Works and stored bytes per media type.
        public BaseDataList<MediaTypeCountV1> Library { get; }
    }

    public sealed class ToolStateV1 : BaseResponse
    {
        public ToolStateV1(string key, bool isAvailable)
        {
            Key = key;
            IsAvailable = isAvailable;
        }

        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.ToolKey))]
        public string Key { get; }

        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.IsAvailable))]
        public bool IsAvailable { get; }
    }

    public sealed class MediaTypeCountV1 : BaseResponse
    {
        public MediaTypeCountV1(MediaType mediaTypeId, long count, long bytes)
        {
            MediaTypeId = mediaTypeId;
            Count = count;
            Bytes = bytes;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.Count))]
        public long Count { get; }

        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.Bytes))]
        public long Bytes { get; }
    }

    public sealed class ReadPerformanceParametersV1 : BaseParameters
    {
    }

    public sealed class ResourceSampleV1 : BaseResponse
    {
        public ResourceSampleV1(DateTime at, decimal processorPercent, long memoryBytes, long? networkBytesPerSecond = null)
        {
            At = at;
            ProcessorPercent = processorPercent;
            MemoryBytes = memoryBytes;
            NetworkBytesPerSecond = networkBytesPerSecond;
        }

        [DataField(typeof(PerformanceFields), nameof(PerformanceFields.At))]
        public DateTime At { get; }

        [DataField(typeof(PerformanceFields), nameof(PerformanceFields.ProcessorPercent))]
        public decimal ProcessorPercent { get; }

        [DataField(typeof(PerformanceFields), nameof(PerformanceFields.MemoryBytes))]
        public long MemoryBytes { get; }

        // What the host moved over its network per second since the sample before; null where it does not tell.
        [DataField(typeof(PerformanceFields), nameof(PerformanceFields.BytesPerSecond))]
        public long? NetworkBytesPerSecond { get; }
    }

    // The last 24 hours of the process's load, and the memory it may use at most.
    public sealed class ResourceHistoryV1 : BaseResponse
    {
        public ResourceHistoryV1(long availableMemoryBytes, BaseDataList<ResourceSampleV1> samples)
        {
            AvailableMemoryBytes = availableMemoryBytes;
            Samples = samples;
        }

        [DataField(typeof(PerformanceFields), nameof(PerformanceFields.MemoryBytes))]
        public long AvailableMemoryBytes { get; }

        // Oldest first.
        public BaseDataList<ResourceSampleV1> Samples { get; }
    }

    public sealed class ServiceTimingV1 : BaseResponse
    {
        public ServiceTimingV1(string service, long count, long errors, int averageMilliseconds, int maximumMilliseconds)
        {
            Service = service;
            Count = count;
            Errors = errors;
            AverageMilliseconds = averageMilliseconds;
            MaximumMilliseconds = maximumMilliseconds;
        }

        [DataField(typeof(PerformanceFields), nameof(PerformanceFields.Service))]
        public string Service { get; }

        [DataField(typeof(PerformanceFields), nameof(PerformanceFields.Count))]
        public long Count { get; }

        [DataField(typeof(PerformanceFields), nameof(PerformanceFields.Count))]
        public long Errors { get; }

        [DataField(typeof(PerformanceFields), nameof(PerformanceFields.Milliseconds))]
        public int AverageMilliseconds { get; }

        [DataField(typeof(PerformanceFields), nameof(PerformanceFields.Milliseconds))]
        public int MaximumMilliseconds { get; }
    }

    // The services that took the most time in the last 24 hours, and what all calls came to.
    public sealed class ServiceTimingsV1 : BaseResponse
    {
        public ServiceTimingsV1(long calls, long errors, int averageMilliseconds, BaseDataList<ServiceTimingV1> services, BaseDataList<ServiceTimingV1> pages, BaseDataList<ServiceTimingV1> requests)
        {
            Requests = requests;
            Calls = calls;
            Errors = errors;
            AverageMilliseconds = averageMilliseconds;
            Services = services;
            Pages = pages;
        }

        [DataField(typeof(PerformanceFields), nameof(PerformanceFields.Count))]
        public long Calls { get; }

        [DataField(typeof(PerformanceFields), nameof(PerformanceFields.Count))]
        public long Errors { get; }

        [DataField(typeof(PerformanceFields), nameof(PerformanceFields.Milliseconds))]
        public int AverageMilliseconds { get; }

        public BaseDataList<ServiceTimingV1> Services { get; }

        // Every Razor page by its view path (Service), the slowest on average first; a page's time holds the services it called.
        public BaseDataList<ServiceTimingV1> Pages { get; }

        // The services of pages and the API, without the System workers, the slowest on average first.
        public BaseDataList<ServiceTimingV1> Requests { get; }
    }
}
