using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Library;

namespace Jularr.Backend.Data.Logic.Library
{
    // A music file whose stream has not been read since it last changed.
    internal sealed class MusicFileCandidateData : BaseData
    {
        public MusicFileCandidateData(long id, string relativePath, long sizeBytes, DateTime modifiedAt, string? qualityKey, string? releaseName)
        {
            Id = id;
            RelativePath = relativePath;
            SizeBytes = sizeBytes;
            ModifiedAt = modifiedAt;
            QualityKey = qualityKey;
            ReleaseName = releaseName;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id))]
        public long Id { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.RelativePath))]
        public string RelativePath { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.SizeBytes))]
        public long SizeBytes { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.ModifiedAt))]
        public DateTime ModifiedAt { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.QualityKey), false)]
        public string? QualityKey { get; }

        [DataField(typeof(AudioFileFields), nameof(AudioFileFields.ReleaseName), false)]
        public string? ReleaseName { get; }
    }

    internal sealed class MusicFileFactsData : BaseData
    {
        public MusicFileFactsData(long id, long sizeBytes, DateTime modifiedAt, string? audioCodec, int? audioBitDepth, int? audioSampleRate, int? audioBitRate, string? qualityKey, bool isQualityChosen)
        {
            Id = id;
            SizeBytes = sizeBytes;
            ModifiedAt = modifiedAt;
            AudioCodec = audioCodec;
            AudioBitDepth = audioBitDepth;
            AudioSampleRate = audioSampleRate;
            AudioBitRate = audioBitRate;
            QualityKey = qualityKey;
            IsQualityChosen = isQualityChosen;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id))]
        public long Id { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.SizeBytes))]
        public long SizeBytes { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.ModifiedAt))]
        public DateTime ModifiedAt { get; }

        [DataField(typeof(AudioFileFields), nameof(AudioFileFields.Codec), false)]
        public string? AudioCodec { get; }

        [DataField(typeof(AudioFileFields), nameof(AudioFileFields.BitDepth), false)]
        public int? AudioBitDepth { get; }

        [DataField(typeof(AudioFileFields), nameof(AudioFileFields.SampleRate), false)]
        public int? AudioSampleRate { get; }

        [DataField(typeof(AudioFileFields), nameof(AudioFileFields.BitRate), false)]
        public int? AudioBitRate { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.QualityKey), false)]
        public string? QualityKey { get; }

        [DataField(typeof(AudioFileFields), nameof(AudioFileFields.IsQualityChosen))]
        public bool IsQualityChosen { get; }
    }
}
