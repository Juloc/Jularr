using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.Admin.Library.V1
{
    public sealed class AdminAudiobookPartV1(int number, string? title, long? durationMs, long storedFileId) : BaseResponse
    {
        public int Number { get; } = number;
        public string? Title { get; } = title;
        public long? DurationMs { get; } = durationMs;
        public long StoredFileId { get; } = storedFileId;
    }

    public sealed class AdminAudiobookNarratorV1(string name, string? figure) : BaseResponse
    {
        public string Name { get; } = name;
        public string? Figure { get; } = figure;
    }

    // One recording. Kind is null for files no one has made an audiobook of; the length is null when a part's is unknown.
    public sealed class AdminAudiobookV1(long mediaAssetId, EditionFormat? kind, IReadOnlyList<AdminAudiobookNarratorV1> narrators, string? languageCode, decimal? volumeNumber,
        long? durationMs, long sizeBytes, string? quality, IReadOnlyList<AdminAudiobookPartV1> parts, IReadOnlyList<int> missingPartNumbers) : BaseResponse
    {
        public long MediaAssetId { get; } = mediaAssetId;
        public EditionFormat? Kind { get; } = kind;
        public IReadOnlyList<AdminAudiobookNarratorV1> Narrators { get; } = narrators;
        public string? LanguageCode { get; } = languageCode;
        public decimal? VolumeNumber { get; } = volumeNumber;
        public long? DurationMs { get; } = durationMs;
        public long SizeBytes { get; } = sizeBytes;
        public string? Quality { get; } = quality;
        public IReadOnlyList<AdminAudiobookPartV1> Parts { get; } = parts;
        public IReadOnlyList<int> MissingPartNumbers { get; } = missingPartNumbers;
    }

    // In an audio play the figure is the role the narrator speaks.
    public sealed class AdminAudiobookNarratorDataV1 : BaseData
    {
        public AdminAudiobookNarratorDataV1(string name, string? figure = null)
        {
            Name = name;
            Figure = figure;
        }

        [DataField(typeof(AudiobookAdminFields), nameof(AudiobookAdminFields.Name))]
        public string Name { get; }

        [DataField(typeof(AudiobookAdminFields), nameof(AudiobookAdminFields.Figure), false)]
        public string? Figure { get; }
    }

    // The whole recording: what is left out is emptied.
    public sealed class UpdateAdminAudiobookDataV1 : BaseData
    {
        public UpdateAdminAudiobookDataV1(long workId, decimal? volumeNumber, EditionFormat kind, BaseDataList<AdminAudiobookNarratorDataV1> narrators, string? languageCode)
        {
            WorkId = workId;
            VolumeNumber = volumeNumber;
            Kind = kind;
            Narrators = narrators;
            LanguageCode = languageCode;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitNumber), false)]
        public decimal? VolumeNumber { get; }

        [DataField(typeof(WorkManagementFields), nameof(WorkManagementFields.EditionFormatId), true)]
        public EditionFormat Kind { get; }

        public BaseDataList<AdminAudiobookNarratorDataV1> Narrators { get; }

        [DataField(typeof(WorkManagementFields), nameof(WorkManagementFields.LanguageCode), false)]
        public string? LanguageCode { get; }
    }
}
