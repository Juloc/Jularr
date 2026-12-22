using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Library;

namespace Jularr.Backend.Data.User.Listening.V1
{
    public sealed class ReadAudiobookListParametersV1 : BaseParameters
    {
        public ReadAudiobookListParametersV1(int page = 1, int pageSize = 60, EditionFormat? kind = null, string? query = null, long? narratorId = null, long? seriesId = null,
            string? language = null, AudiobookListState? state = null, AudiobookListSort sort = AudiobookListSort.Added)
        {
            Page = page;
            PageSize = pageSize;
            Kind = kind;
            Query = query;
            NarratorId = narratorId;
            SeriesId = seriesId;
            Language = language;
            State = state;
            Sort = sort;
        }

        public int Page { get; }
        public int PageSize { get; }

        [DataField(typeof(AudiobookListFields), nameof(AudiobookListFields.KindId), false)]
        public EditionFormat? Kind { get; }

        // Part of the title, of an author's name or of a narrator's name.
        [DataField(typeof(AudiobookListFields), nameof(AudiobookListFields.Query), false)]
        public string? Query { get; }

        [DataField(typeof(AudiobookListFields), nameof(AudiobookListFields.PersonId), false)]
        public long? NarratorId { get; }

        [DataField(typeof(AudiobookListFields), nameof(AudiobookListFields.SeriesId), false)]
        public long? SeriesId { get; }

        [DataField(typeof(AudiobookListFields), nameof(AudiobookListFields.LanguageCode), false)]
        public string? Language { get; }

        [DataField(typeof(AudiobookListFields), nameof(AudiobookListFields.StateId), false)]
        public AudiobookListState? State { get; }

        [DataField(typeof(AudiobookListFields), nameof(AudiobookListFields.SortId))]
        public AudiobookListSort Sort { get; }
    }

    public sealed class ReadAudiobookGroupsParametersV1 : BaseParameters
    {
        public ReadAudiobookGroupsParametersV1(int page = 1, int pageSize = 100)
        {
            Page = page;
            PageSize = pageSize;
        }

        public int Page { get; }
        public int PageSize { get; }
    }

    // One audiobook of the overview. No position means not started.
    public sealed class AudiobookListItemV1(long mediaAssetId, long workId, string title, decimal? volumeNumber, IReadOnlyList<string> authors, IReadOnlyList<AudiobookNarratorV1> narrators,
        string? languageCode, EditionFormat kind, long? seriesId, string? seriesName, decimal? seriesPosition, long? totalDurationMs, string coverUrl, DateTime addedAt, long? positionMs,
        bool isCompleted, DateTime? updatedAt) : BaseResponse
    {
        public long MediaAssetId { get; } = mediaAssetId;
        public long WorkId { get; } = workId;
        public string Title { get; } = title;
        public decimal? VolumeNumber { get; } = volumeNumber;
        public IReadOnlyList<string> Authors { get; } = authors;
        public IReadOnlyList<AudiobookNarratorV1> Narrators { get; } = narrators;
        public string? LanguageCode { get; } = languageCode;
        public EditionFormat Kind { get; } = kind;
        public long? SeriesId { get; } = seriesId;
        public string? SeriesName { get; } = seriesName;
        public decimal? SeriesPosition { get; } = seriesPosition;
        public long? TotalDurationMs { get; } = totalDurationMs;
        public string CoverUrl { get; } = coverUrl;
        public DateTime AddedAt { get; } = addedAt;
        public long? PositionMs { get; } = positionMs;
        public bool IsCompleted { get; } = isCompleted;
        public DateTime? UpdatedAt { get; } = updatedAt;
    }

    // A narrator or a series; the id narrows the overview to it.
    public sealed class AudiobookGroupV1(long id, string name, int number, string coverUrl) : BaseResponse
    {
        public long Id { get; } = id;
        public string Name { get; } = name;
        public int Number { get; } = number;
        public string CoverUrl { get; } = coverUrl;
    }
}
