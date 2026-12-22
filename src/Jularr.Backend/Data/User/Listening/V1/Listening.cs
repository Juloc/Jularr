using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;

namespace Jularr.Backend.Data.User.Listening.V1
{
    public sealed class AudiobookCoverParametersV1 : BaseParameters
    {
        public AudiobookCoverParametersV1(long mediaAssetId, int? w = null, string? v = null)
        {
            MediaAssetId = mediaAssetId;
            W = w;
            V = v;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(CoverCacheFields), nameof(CoverCacheFields.Width))]
        public int? W { get; }

        [DataField(typeof(WorkCoverFields), nameof(WorkCoverFields.Name))]
        public string? V { get; }
    }

    public sealed class ReadListeningContinueParametersV1 : BaseParameters
    {
        public ReadListeningContinueParametersV1(int page = 1, int pageSize = 25)
        {
            Page = page;
            PageSize = pageSize;
        }

        public int Page { get; }
        public int PageSize { get; }
    }

    public sealed class UpdateAudiobookProgressDataV1 : BaseData
    {
        public UpdateAudiobookProgressDataV1(bool isCompleted)
        {
            IsCompleted = isCompleted;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsCompleted))]
        public bool IsCompleted { get; }
    }

    // In an audio play the figure is the role the narrator speaks.
    public sealed class AudiobookNarratorV1(string name, string? figure) : BaseResponse
    {
        public string Name { get; } = name;
        public string? Figure { get; } = figure;
    }

    // One recording. The place is the profile's own over all parts; no position means not started. The title is the recording's, else the book's.
    public sealed class AudiobookV1(long mediaAssetId, EditionFormat format, string title, string? editionName, string? languageCode, IReadOnlyList<AudiobookNarratorV1> narrators,
        string? publisher, int? releaseYear, decimal? volumeNumber, long? totalDurationMs, int partCount, long? positionMs, bool isCompleted, DateTime? updatedAt, string coverUrl) : BaseResponse
    {
        public long MediaAssetId { get; } = mediaAssetId;
        public EditionFormat Format { get; } = format;
        public string Title { get; } = title;
        public string? EditionName { get; } = editionName;
        public string? LanguageCode { get; } = languageCode;
        public IReadOnlyList<AudiobookNarratorV1> Narrators { get; } = narrators;
        public string? Publisher { get; } = publisher;
        public int? ReleaseYear { get; } = releaseYear;
        public decimal? VolumeNumber { get; } = volumeNumber;
        public long? TotalDurationMs { get; } = totalDurationMs;
        public int PartCount { get; } = partCount;
        public long? PositionMs { get; } = positionMs;
        public bool IsCompleted { get; } = isCompleted;
        public DateTime? UpdatedAt { get; } = updatedAt;
        public string CoverUrl { get; } = coverUrl;
    }

    public sealed class AudiobookBookV1(long workId, string title, IReadOnlyList<string> authors, string? seriesName, decimal? seriesPosition) : BaseResponse
    {
        public long WorkId { get; } = workId;
        public string Title { get; } = title;
        public IReadOnlyList<string> Authors { get; } = authors;
        public string? SeriesName { get; } = seriesName;
        public decimal? SeriesPosition { get; } = seriesPosition;
    }

    // Where a part starts in the whole; a part of unknown length counts as nothing.
    public sealed class AudiobookPartV1(int number, string? title, long offsetMs, long? durationMs) : BaseResponse
    {
        public int Number { get; } = number;
        public string? Title { get; } = title;
        public long OffsetMs { get; } = offsetMs;
        public long? DurationMs { get; } = durationMs;
    }

    // A chapter over the whole audiobook; without a title the page names it.
    public sealed class AudiobookChapterV1(int number, string? title, long startMs, long? durationMs, int partNumber) : BaseResponse
    {
        public int Number { get; } = number;
        public string? Title { get; } = title;
        public long StartMs { get; } = startMs;
        public long? DurationMs { get; } = durationMs;
        public int PartNumber { get; } = partNumber;
    }

    // Where playing goes on: the part and the position in it.
    public sealed class AudiobookResumeV1(int partNumber, long positionMs) : BaseResponse
    {
        public int PartNumber { get; } = partNumber;
        public long PositionMs { get; } = positionMs;
    }

    public sealed class AudiobookDetailV1(AudiobookV1 audiobook, AudiobookBookV1 book, IReadOnlyList<AudiobookPartV1> parts, IReadOnlyList<AudiobookChapterV1> chapters,
        AudiobookResumeV1 resume) : BaseResponse
    {
        public AudiobookV1 Audiobook { get; } = audiobook;
        public AudiobookBookV1 Book { get; } = book;
        public IReadOnlyList<AudiobookPartV1> Parts { get; } = parts;
        public IReadOnlyList<AudiobookChapterV1> Chapters { get; } = chapters;
        public AudiobookResumeV1 Resume { get; } = resume;
    }

    public sealed class ListeningContinueItemV1(long mediaAssetId, long workId, string title, decimal? volumeNumber, string? editionName, int chapterNumber, string? chapterTitle,
        long positionMs, long? totalDurationMs, DateTime updatedAt, string coverUrl) : BaseResponse
    {
        public long MediaAssetId { get; } = mediaAssetId;
        public long WorkId { get; } = workId;
        public string Title { get; } = title;
        public decimal? VolumeNumber { get; } = volumeNumber;
        public string? EditionName { get; } = editionName;
        public int ChapterNumber { get; } = chapterNumber;
        public string? ChapterTitle { get; } = chapterTitle;
        public long PositionMs { get; } = positionMs;
        public long? TotalDurationMs { get; } = totalDurationMs;
        public DateTime UpdatedAt { get; } = updatedAt;
        public string CoverUrl { get; } = coverUrl;
    }
}
