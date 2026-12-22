using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Profile;

namespace Jularr.Backend.Data.Logic.Library
{
    // What an audiobook read is narrowed to: one Work or one asset, or neither for everything the profile listens to.
    internal sealed class AudiobookQueryData : BaseData
    {
        public AudiobookQueryData(long profileId, long? workId = null, long? mediaAssetId = null)
        {
            ProfileId = profileId;
            WorkId = workId;
            MediaAssetId = mediaAssetId;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id), false)]
        public long? WorkId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id), false)]
        public long? MediaAssetId { get; }
    }

    internal sealed record AudiobookRowData(long MediaAssetId, long WorkId, long WorkEditionId, EditionFormat EditionFormatId, string BookTitle, string? EditionTitle, string? EditionName,
        string? LanguageCode, string? Publisher, int? ReleaseYear, decimal? VolumeNumber, int PartCount, long KnownMs, bool HasUnknownLength, long FirstFileId, long FirstSizeBytes,
        DateTime FirstModifiedAt, long? PositionMs, bool IsCompleted, DateTime? UpdatedAt);

    internal sealed record AudiobookNarratorRowData(long WorkEditionId, string Name, string? Credit);

    internal sealed record AudiobookPartRowData(long MediaAssetId, long StoredFileId, int? PartNumber, string? PartTitle, long? DurationMs);

    internal sealed record AudiobookChapterRowData(long StoredFileId, long StartMs, long EndMs, string? Title);

    internal sealed record AudiobookBookRowData(string[] Authors, string? SeriesName, decimal? SeriesPosition);

    // The first file of an audiobook on its storage, for the picture inside it.
    internal sealed record AudiobookFileRowData(long StorageMountId, string RootRelativePath, string RelativePath);

    internal sealed record AudiobookPosterRowData(string? PosterUrl, string? ContentType, string? Version);
}
