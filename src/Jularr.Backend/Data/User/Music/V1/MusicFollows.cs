using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.User.Music.V1
{
    public sealed class MusicFollowPageParametersV1 : BaseParameters
    {
        public MusicFollowPageParametersV1(int page = 1, int pageSize = 48)
        {
            Page = page;
            PageSize = pageSize;
        }

        public int Page { get; }
        public int PageSize { get; }
    }

    // What following an artist does: which kinds count and whether new releases are requested at once instead of only proposed.
    public sealed class SaveMusicFollowDataV1 : BaseData
    {
        public SaveMusicFollowDataV1(bool loadsAtOnce = false, bool includesAlbums = true, bool includesEps = false, bool includesSingles = false, bool includesLive = false,
            bool includesCompilations = false)
        {
            LoadsAtOnce = loadsAtOnce;
            IncludesAlbums = includesAlbums;
            IncludesEps = includesEps;
            IncludesSingles = includesSingles;
            IncludesLive = includesLive;
            IncludesCompilations = includesCompilations;
        }

        [DataField(typeof(PersonFollowFields), nameof(PersonFollowFields.Switch))]
        public bool LoadsAtOnce { get; }

        [DataField(typeof(PersonFollowFields), nameof(PersonFollowFields.Switch))]
        public bool IncludesAlbums { get; }

        [DataField(typeof(PersonFollowFields), nameof(PersonFollowFields.Switch))]
        public bool IncludesEps { get; }

        [DataField(typeof(PersonFollowFields), nameof(PersonFollowFields.Switch))]
        public bool IncludesSingles { get; }

        [DataField(typeof(PersonFollowFields), nameof(PersonFollowFields.Switch))]
        public bool IncludesLive { get; }

        [DataField(typeof(PersonFollowFields), nameof(PersonFollowFields.Switch))]
        public bool IncludesCompilations { get; }
    }

    // Whether the profile follows the artist; without following, the switches are those a new follow would get.
    public sealed class MusicFollowV1(long personId, bool isFollowing, bool loadsAtOnce, bool includesAlbums, bool includesEps, bool includesSingles, bool includesLive,
        bool includesCompilations, DateTime? followedAt) : BaseResponse
    {
        public long PersonId { get; } = personId;
        public bool IsFollowing { get; } = isFollowing;
        public bool LoadsAtOnce { get; } = loadsAtOnce;
        public bool IncludesAlbums { get; } = includesAlbums;
        public bool IncludesEps { get; } = includesEps;
        public bool IncludesSingles { get; } = includesSingles;
        public bool IncludesLive { get; } = includesLive;
        public bool IncludesCompilations { get; } = includesCompilations;
        public DateTime? FollowedAt { get; } = followedAt;
    }

    public sealed class MusicFollowedArtistV1(long personId, string name, string? pictureUrl, bool loadsAtOnce, bool includesAlbums, bool includesEps, bool includesSingles,
        bool includesLive, bool includesCompilations, DateTime followedAt) : BaseResponse
    {
        public long PersonId { get; } = personId;
        public string Name { get; } = name;
        public string? PictureUrl { get; } = pictureUrl;
        public bool LoadsAtOnce { get; } = loadsAtOnce;
        public bool IncludesAlbums { get; } = includesAlbums;
        public bool IncludesEps { get; } = includesEps;
        public bool IncludesSingles { get; } = includesSingles;
        public bool IncludesLive { get; } = includesLive;
        public bool IncludesCompilations { get; } = includesCompilations;
        public DateTime FollowedAt { get; } = followedAt;
    }
}
