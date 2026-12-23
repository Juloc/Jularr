using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.Logic.Media
{
    // An AniList entry in one season of a Work's TheTVDB series; ambiguous when the entry names another series too.
    internal sealed class AnimeMappingData : BaseData
    {
        public AnimeMappingData(int aniListId, int seasonNumber, int aniListEpisode, int firstEpisode, int? lastEpisode, bool isAmbiguous)
        {
            AniListId = aniListId;
            SeasonNumber = seasonNumber;
            AniListEpisode = aniListEpisode;
            FirstEpisode = firstEpisode;
            LastEpisode = lastEpisode;
            IsAmbiguous = isAmbiguous;
        }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.AniListId))]
        public int AniListId { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.SeasonNumber))]
        public int SeasonNumber { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.AniListEpisode))]
        public int AniListEpisode { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.FirstEpisode))]
        public int FirstEpisode { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.LastEpisode))]
        public int? LastEpisode { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.IsAmbiguous))]
        public bool IsAmbiguous { get; }
    }

    internal sealed class AnimeMappingLookupData : BaseData
    {
        public AnimeMappingLookupData(int aniListId)
        {
            AniListId = aniListId;
        }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.AniListId))]
        public int AniListId { get; }
    }

    internal sealed class AnimeMappingSeriesData : BaseData
    {
        public AnimeMappingSeriesData(int tvdbId)
        {
            TvdbId = tvdbId;
        }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.TvdbId))]
        public int TvdbId { get; }
    }

    // The loaded release: its ETag for the next conditional download and how many rows it gave.
    internal sealed class AnimeMappingSourceData : BaseData
    {
        public AnimeMappingSourceData(string? eTag, long rows)
        {
            ETag = eTag;
            Rows = rows;
        }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.ETag))]
        public string? ETag { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.Rows))]
        public long Rows { get; }
    }

    // A new release replacing every row: JSON rows of AniListId, TvdbId, SeasonNumber, AniListEpisode, FirstEpisode and LastEpisode.
    internal sealed class AnimeMappingLoadData : BaseData
    {
        public AnimeMappingLoadData(string mappings, string? eTag, string schemaVersion, DateTime? generatedAt)
        {
            Mappings = mappings;
            ETag = eTag;
            SchemaVersion = schemaVersion;
            GeneratedAt = generatedAt;
        }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.Mappings))]
        public string Mappings { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.ETag))]
        public string? ETag { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.SchemaVersion))]
        public string SchemaVersion { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.GeneratedAt))]
        public DateTime? GeneratedAt { get; }
    }

    // The days a source is asked about.
    internal sealed class AirTimeWindowData : BaseData
    {
        public AirTimeWindowData(DateTime from, DateTime to)
        {
            From = from;
            To = to;
        }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.From))]
        public DateTime From { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.To))]
        public DateTime To { get; }
    }

    // A series to ask TVmaze about, by the ids its Work has.
    internal sealed class AirTimeTargetData : BaseData
    {
        public AirTimeTargetData(long workId, string? tvdbId, string? imdbId, string? tvMazeId)
        {
            WorkId = workId;
            TvdbId = tvdbId;
            ImdbId = imdbId;
            TvMazeId = tvMazeId;
        }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.WorkId))]
        public long WorkId { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.ProviderId))]
        public string? TvdbId { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.ProviderId))]
        public string? ImdbId { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.ProviderId))]
        public string? TvMazeId { get; }
    }

    internal sealed class TvMazeIdData : BaseData
    {
        public TvMazeIdData(long workId, string? tvMazeId)
        {
            WorkId = workId;
            TvMazeId = tvMazeId;
        }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.WorkId))]
        public long WorkId { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.ProviderId))]
        public string? TvMazeId { get; }
    }

    // TVmaze's moments of one Work: JSON rows of Season, Episode, AirDate and AirsAt.
    internal sealed class TvMazeTimeData : BaseData
    {
        public TvMazeTimeData(long workId, string releaseTimes)
        {
            WorkId = workId;
            ReleaseTimes = releaseTimes;
        }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.WorkId))]
        public long WorkId { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.ReleaseTimes))]
        public string ReleaseTimes { get; }
    }

    // AniList's schedule: JSON rows of AniListId, Episode and AirsAt.
    internal sealed class ReleaseTimeData : BaseData
    {
        public ReleaseTimeData(string releaseTimes)
        {
            ReleaseTimes = releaseTimes;
        }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.ReleaseTimes))]
        public string ReleaseTimes { get; }
    }

    // MyDubList's loaded German dub list: the ETags of its two files and how many AniList entries it gave.
    internal sealed class AnimeDubSourceData : BaseData
    {
        public AnimeDubSourceData(string? eTag, string? mappingETag, long rows)
        {
            ETag = eTag;
            MappingETag = mappingETag;
            Rows = rows;
        }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.ETag))]
        public string? ETag { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.MappingETag))]
        public string? MappingETag { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.Rows))]
        public long Rows { get; }
    }

    // A new German dub list replacing every row: a JSON array of AniList ids.
    internal sealed class AnimeDubLoadData : BaseData
    {
        public AnimeDubLoadData(string aniListIds, string? eTag, string? mappingETag)
        {
            AniListIds = aniListIds;
            ETag = eTag;
            MappingETag = mappingETag;
        }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.AniListIds))]
        public string AniListIds { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.ETag))]
        public string? ETag { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.MappingETag))]
        public string? MappingETag { get; }
    }

    // Works, each as a whole or at one season, to look up: a JSON array of WorkId and SeasonNumber.
    internal sealed class AnimeDubLookupData : BaseData
    {
        public AnimeDubLookupData(string works)
        {
            Works = works;
        }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.Works))]
        public string Works { get; }
    }

    // A Work, as a whole or at one season, that has a German dub.
    internal sealed class AnimeDubWorkData : BaseData
    {
        public AnimeDubWorkData(long workId, int? seasonNumber)
        {
            WorkId = workId;
            SeasonNumber = seasonNumber;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.SeasonNumber), false)]
        public int? SeasonNumber { get; }
    }
}
