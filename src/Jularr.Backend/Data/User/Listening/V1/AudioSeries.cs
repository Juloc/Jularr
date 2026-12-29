using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.User.Listening.V1
{
    public sealed class SeriesSourceParametersV1 : BaseParameters
    {
        public SeriesSourceParametersV1(string query)
        {
            Query = query;
        }

        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.Query))]
        public string Query { get; }
    }

    // A series MusicBrainz knows. Id goes into the follow; the disambiguation tells apart series of nearly the same name.
    public sealed class SeriesSourceV1(string id, string name, string? disambiguation) : BaseResponse
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public string? Disambiguation { get; } = disambiguation;
    }

    public sealed class SeriesFollowParametersV1 : BaseParameters
    {
        public SeriesFollowParametersV1(string seriesId)
        {
            SeriesId = seriesId;
        }

        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.MusicBrainzId))]
        public string SeriesId { get; }
    }

    public sealed class SeriesPageParametersV1 : BaseParameters
    {
        public SeriesPageParametersV1(int page = 1, int pageSize = 48)
        {
            Page = page;
            PageSize = pageSize;
        }

        public int Page { get; }
        public int PageSize { get; }
    }

    // LoadsAtOnce: episodes proposed from now on are requested as audiobooks at once.
    public sealed class SaveSeriesFollowDataV1 : BaseData
    {
        public SaveSeriesFollowDataV1(bool loadsAtOnce = false)
        {
            LoadsAtOnce = loadsAtOnce;
        }

        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.Switch))]
        public bool LoadsAtOnce { get; }
    }

    public sealed class SeriesFollowV1(string seriesId, string name, bool loadsAtOnce, DateTime followedAt) : BaseResponse
    {
        public string SeriesId { get; } = seriesId;
        public string Name { get; } = name;
        public bool LoadsAtOnce { get; } = loadsAtOnce;
        public DateTime FollowedAt { get; } = followedAt;
    }

    public sealed class NewEpisodeParametersV1 : BaseParameters
    {
        public NewEpisodeParametersV1(long id, int? w = null)
        {
            Id = id;
            W = w;
        }

        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.ProposalId))]
        public long Id { get; }

        [DataField(typeof(CoverCacheFields), nameof(CoverCacheFields.Width))]
        public int? W { get; }
    }

    // A new episode of a followed series. SeriesId is MusicBrainz's, Number its text; IsInLibrary says a file of this release group is there, IsRequested that the profile asked for its audiobook.
    public sealed class NewEpisodeV1(long id, string seriesId, string seriesName, string? number, string title, string? firstReleaseDate, string coverUrl, DateTime proposedAt,
        bool isInLibrary, bool isRequested) : BaseResponse
    {
        public long Id { get; } = id;
        public string SeriesId { get; } = seriesId;
        public string SeriesName { get; } = seriesName;
        public string? Number { get; } = number;
        public string Title { get; } = title;
        public string? FirstReleaseDate { get; } = firstReleaseDate;
        public string CoverUrl { get; } = coverUrl;
        public DateTime ProposedAt { get; } = proposedAt;
        public bool IsInLibrary { get; } = isInLibrary;
        public bool IsRequested { get; } = isRequested;
    }
}
