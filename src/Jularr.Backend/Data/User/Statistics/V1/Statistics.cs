using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.User.Statistics.V1
{
    // The last days, or everything with 0.
    public sealed class ReadStatisticsParametersV1 : BaseParameters
    {
        public ReadStatisticsParametersV1(int days, MediaType[]? mediaTypeIds = null, MediaSubtype[]? mediaSubtypeIds = null)
        {
            Days = days;
            MediaTypeIds = mediaTypeIds ?? [];
            MediaSubtypeIds = mediaSubtypeIds ?? [];
        }

        // A type counts its Works without subtype, a subtype counts that subtype across types; none counts everything.
        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeIds))]
        public MediaType[] MediaTypeIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeIds))]
        public MediaSubtype[] MediaSubtypeIds { get; }

        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.Days))]
        public int Days { get; }
    }

    public sealed class ProfileStatisticsV1 : BaseResponse
    {
        public ProfileStatisticsV1(long watchedMs, long sessions, long gamePlayedMs, BaseDataList<MediaTypeCompletedV1> completed, BaseDataList<WorkTimeV1> topWorks)
        {
            WatchedMs = watchedMs;
            Sessions = sessions;
            GamePlayedMs = gamePlayedMs;
            Completed = completed;
            TopWorks = topWorks;
        }

        // Time in the player, pauses included.
        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.DurationMs))]
        public long WatchedMs { get; }

        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.Count))]
        public long Sessions { get; }

        // Retro games, all time.
        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.DurationMs))]
        public long GamePlayedMs { get; }

        public BaseDataList<MediaTypeCompletedV1> Completed { get; }

        public BaseDataList<WorkTimeV1> TopWorks { get; }
    }

    public sealed class MediaTypeCompletedV1 : BaseResponse
    {
        public MediaTypeCompletedV1(MediaType mediaTypeId, long count)
        {
            MediaTypeId = mediaTypeId;
            Count = count;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.Count))]
        public long Count { get; }
    }

    public sealed class WorkTimeV1 : BaseResponse
    {
        public WorkTimeV1(long workId, string title, long durationMs, MediaType mediaTypeId = MediaType.Movie, MediaSubtype? mediaSubtypeId = null, string? posterUrl = null)
        {
            MediaTypeId = mediaTypeId;
            MediaSubtypeId = mediaSubtypeId;
            PosterUrl = posterUrl;
            WorkId = workId;
            Title = title;
            DurationMs = durationMs;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string Title { get; }

        [DataField(typeof(StatisticsFields), nameof(StatisticsFields.DurationMs))]
        public long DurationMs { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeId), false)]
        public MediaSubtype? MediaSubtypeId { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ImageUrl))]
        public string? PosterUrl { get; }
    }
}
