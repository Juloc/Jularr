using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.Logic.Library
{
    // What the recordings read is narrowed to: one Work, one asset or the asset a file belongs to.
    internal sealed class AudiobookRecordingQueryData : BaseData
    {
        public AudiobookRecordingQueryData(long? workId = null, long? mediaAssetId = null, long? storedFileId = null)
        {
            WorkId = workId;
            MediaAssetId = mediaAssetId;
            StoredFileId = storedFileId;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id), false)]
        public long? WorkId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id), false)]
        public long? MediaAssetId { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id), false)]
        public long? StoredFileId { get; }
    }

    // One file of an audio asset of a book, with the asset's book, edition and volume.
    internal sealed record AudiobookFileRowData(long MediaAssetId, long WorkId, long WorkEditionId, EditionFormat? EditionFormatId, string? LanguageCode, string? EditionName, string? EditionTitle,
        string? Publisher, int? ReleaseYear, decimal? VolumeNumber, long StoredFileId, int? PartNumber, string? PartTitle, long? DurationMs, long SizeBytes, string? QualityKey, bool IsMissing);

    // A recording with all its files in playing order.
    internal sealed record AudiobookRecording(AudiobookFileRowData Asset, IReadOnlyList<AudiobookNarratorData> Narrators, IReadOnlyList<AudiobookFileRowData> Files);

    internal sealed record AudiobookWorkRowData(long Id);

    internal sealed class AudiobookIdData : BaseData
    {
        public AudiobookIdData(long id)
        {
            Id = id;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long Id { get; }
    }

    // A book that may take the picture of the audiobook one of whose files this is.
    internal sealed record AudiobookPosterTargetData(long WorkId, string RelativePath);
}
