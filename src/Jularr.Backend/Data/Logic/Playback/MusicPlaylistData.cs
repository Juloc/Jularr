using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;
using Jularr.Backend.Data.Fields.Profile;

namespace Jularr.Backend.Data.Logic.Playback
{
    internal sealed record PlaylistRowData(long Id, long ProfileId, string Name, bool IsShared, long Version);

    internal sealed record PlaylistSummaryRowData(long Id, bool IsOwn, string OwnerName, string Name, bool IsShared, long Version, DateTime CreatedAt, DateTime UpdatedAt, int SongCount,
        long DurationMs, string[] CoverUrls);

    internal sealed record PlaylistSongRowData(long Id, long WorkUnitId, int SortOrder);

    internal sealed record PlaylistItemRowData(long Id, DateTime AddedAt);

    internal sealed record SongPlaylistRowData(long PlaylistId, long ItemId);

    internal sealed class PlaylistKeyData : BaseData
    {
        public PlaylistKeyData(long profileId, long? playlistId = null, long? workUnitId = null)
        {
            ProfileId = profileId;
            PlaylistId = playlistId;
            WorkUnitId = workUnitId;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(MusicPlaylistFields), nameof(MusicPlaylistFields.Id), false)]
        public long? PlaylistId { get; }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.Id), false)]
        public long? WorkUnitId { get; }
    }

    // Parallel lists: songs to add, or items to renumber, each with its place.
    internal sealed class PlaylistOrderData : BaseData
    {
        public PlaylistOrderData(long playlistId, long[] ids, int[] sortOrders)
        {
            PlaylistId = playlistId;
            Ids = ids;
            SortOrders = sortOrders;
        }

        [DataField(typeof(MusicPlaylistFields), nameof(MusicPlaylistFields.Id))]
        public long PlaylistId { get; }

        [DataField(typeof(MusicPlaylistFields), nameof(MusicPlaylistFields.Ids))]
        public long[] Ids { get; }

        [DataField(typeof(MusicPlaylistFields), nameof(MusicPlaylistFields.Orders))]
        public int[] SortOrders { get; }
    }

    internal sealed class PlaylistSaveData : BaseData
    {
        public PlaylistSaveData(long profileId, long? playlistId, string name, bool isShared)
        {
            ProfileId = profileId;
            PlaylistId = playlistId;
            Name = name;
            IsShared = isShared;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(MusicPlaylistFields), nameof(MusicPlaylistFields.Id), false)]
        public long? PlaylistId { get; }

        [DataField(typeof(MusicPlaylistFields), nameof(MusicPlaylistFields.Name))]
        public string Name { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.Flag))]
        public bool IsShared { get; }
    }
}
