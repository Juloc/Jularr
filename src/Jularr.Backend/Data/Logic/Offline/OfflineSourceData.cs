using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Storage;

namespace Jularr.Backend.Data.Logic.Offline
{
    // The played video file of an asset a profile may open, with what the manifest says about its title.
    internal sealed class OfflineSourceData : BaseData
    {
        public OfflineSourceData(long mediaAssetId, long workId, MediaType mediaTypeId, string title, decimal? seasonNumber, decimal? episodeNumber, string? unitTitle, long storedFileId,
            string relativePath, string rootRelativePath, long libraryRootId, long storageMountId, bool wakeOnDemand, string? wakeMacAddress, string? wakeBroadcastAddress, long? durationMs,
            string? videoCodec, int? bitDepth, int? width, int? height, string? dynamicRange, string? posterUrl)
        {
            MediaAssetId = mediaAssetId;
            WorkId = workId;
            MediaTypeId = mediaTypeId;
            Title = title;
            SeasonNumber = seasonNumber;
            EpisodeNumber = episodeNumber;
            UnitTitle = unitTitle;
            StoredFileId = storedFileId;
            RelativePath = relativePath;
            RootRelativePath = rootRelativePath;
            LibraryRootId = libraryRootId;
            StorageMountId = storageMountId;
            WakeOnDemand = wakeOnDemand;
            WakeMacAddress = wakeMacAddress;
            WakeBroadcastAddress = wakeBroadcastAddress;
            DurationMs = durationMs;
            VideoCodec = videoCodec;
            BitDepth = bitDepth;
            Width = width;
            Height = height;
            DynamicRange = dynamicRange;
            PosterUrl = posterUrl;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string Title { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitNumber), false)]
        public decimal? SeasonNumber { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitNumber), false)]
        public decimal? EpisodeNumber { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitTitle))]
        public string? UnitTitle { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id))]
        public long StoredFileId { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.RelativePath))]
        public string RelativePath { get; }

        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.RelativePath))]
        public string RootRelativePath { get; }

        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.Id))]
        public long LibraryRootId { get; }

        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.Id))]
        public long StorageMountId { get; }

        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.WakeOnDemand))]
        public bool WakeOnDemand { get; }

        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.WakeMacAddress))]
        public string? WakeMacAddress { get; }

        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.WakeBroadcastAddress))]
        public string? WakeBroadcastAddress { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.DurationMs))]
        public long? DurationMs { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Codec))]
        public string? VideoCodec { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.BitDepth), false)]
        public int? BitDepth { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Width))]
        public int? Width { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Height))]
        public int? Height { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.DynamicRange))]
        public string? DynamicRange { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ImageUrl), false)]
        public string? PosterUrl { get; }
    }
}
