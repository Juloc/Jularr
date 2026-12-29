using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;
using Jularr.Backend.Data.Fields.Profile;

namespace Jularr.Backend.Data.Logic.Playback
{
    internal sealed record PlayQueueRowData(long? CurrentItemId, long PositionMs, bool IsShuffled, RepeatMode RepeatModeId, long Version, long ReplacedVersion);

    internal sealed record PlayQueueOrderRowData(long Id, int SortOrder, int OriginalOrder);

    internal sealed record SongRowData(long ItemId, long WorkUnitId, long WorkId, string AlbumTitle, string? Title, string[] Artists, long[] ArtistIds, int? DiscNumber, decimal Number,
        long? DurationMs, string? CoverUrl, long? MediaAssetId, bool IsLiked);

    internal sealed record SongIdRowData(long Id);

    internal sealed record NewPlayQueueItemRowData(long Id, int SortOrder);

    internal sealed record RecentAlbumRowData(long WorkId, string Title, string[] Artists, int? ReleaseYear, string? CoverUrl, DateTime PlayedAt, bool IsWatchlisted);

    internal sealed class PlayQueueStateData : BaseData
    {
        public PlayQueueStateData(long profileId, long? currentItemId, long positionMs, bool isShuffled, RepeatMode repeatModeId, long version, long replacedVersion)
        {
            ProfileId = profileId;
            CurrentItemId = currentItemId;
            PositionMs = positionMs;
            IsShuffled = isShuffled;
            RepeatModeId = repeatModeId;
            Version = version;
            ReplacedVersion = replacedVersion;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.ItemId), false)]
        public long? CurrentItemId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs))]
        public long PositionMs { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.Flag))]
        public bool IsShuffled { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.RepeatModeId))]
        public RepeatMode RepeatModeId { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.Version))]
        public long Version { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.Version))]
        public long ReplacedVersion { get; }
    }

    // Parallel lists: an existing item's id, or a new item's song, with its two places.
    internal sealed class PlayQueueOrderData : BaseData
    {
        public PlayQueueOrderData(long profileId, long[] ids, int[] sortOrders, int[] originalOrders, MusicPlaySource? sourceId = null)
        {
            ProfileId = profileId;
            Ids = ids;
            SortOrders = sortOrders;
            OriginalOrders = originalOrders;
            SourceId = sourceId;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.Ids))]
        public long[] Ids { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.Orders))]
        public int[] SortOrders { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.Orders))]
        public int[] OriginalOrders { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.SourceId), false)]
        public MusicPlaySource? SourceId { get; }
    }

    internal sealed class ArtistSongLookupData(long profileId, long personId) : BaseData
    {
        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; } = profileId;

        [DataField(typeof(PersonFields), nameof(PersonFields.Id))]
        public long PersonId { get; } = personId;
    }

    internal sealed class SongLookupData : BaseData
    {
        public SongLookupData(long profileId, long? albumWorkId = null, long[]? workUnitIds = null)
        {
            ProfileId = profileId;
            AlbumWorkId = albumWorkId;
            WorkUnitIds = workUnitIds;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id), false)]
        public long? AlbumWorkId { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.WorkUnitIds), false)]
        public long[]? WorkUnitIds { get; }
    }
}
