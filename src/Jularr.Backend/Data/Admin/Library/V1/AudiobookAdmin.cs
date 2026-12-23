using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;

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
}
