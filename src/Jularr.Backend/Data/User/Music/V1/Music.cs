using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;

namespace Jularr.Backend.Data.User.Music.V1
{
    public sealed class MusicParametersV1 : BaseParameters
    {
    }

    public sealed class MusicAlbumParametersV1 : BaseParameters
    {
        public MusicAlbumParametersV1(long workId)
        {
            WorkId = workId;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }
    }

    public sealed class PlayQueueItemParametersV1 : BaseParameters
    {
        public PlayQueueItemParametersV1(long itemId)
        {
            ItemId = itemId;
        }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.ItemId))]
        public long ItemId { get; }
    }

    public sealed class ReadRecentMusicParametersV1 : BaseParameters
    {
        public ReadRecentMusicParametersV1(int page = 1, int pageSize = 25)
        {
            Page = page;
            PageSize = pageSize;
        }

        public int Page { get; }
        public int PageSize { get; }
    }

    // Exactly one of an album, a list of songs, a playlist, the liked songs and an artist. Without a start song the first one starts, with shuffle any.
    public sealed class StartPlayQueueDataV1 : BaseData
    {
        public StartPlayQueueDataV1(long? albumWorkId = null, long[]? workUnitIds = null, long? startWorkUnitId = null, bool shuffle = false, MusicPlaySource? source = null,
            long? playlistId = null, bool liked = false, long? artistId = null)
        {
            ArtistId = artistId;
            AlbumWorkId = albumWorkId;
            WorkUnitIds = workUnitIds;
            StartWorkUnitId = startWorkUnitId;
            Shuffle = shuffle;
            Source = source;
            PlaylistId = playlistId;
            Liked = liked;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id), false)]
        public long? AlbumWorkId { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.WorkUnitIds), false)]
        public long[]? WorkUnitIds { get; }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.Id), false)]
        public long? StartWorkUnitId { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.Flag))]
        public bool Shuffle { get; }

        // Its songs with a file, in its order.
        [DataField(typeof(MusicPlaylistFields), nameof(MusicPlaylistFields.Id), false)]
        public long? PlaylistId { get; }

        // The liked songs with a file, latest first.
        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.Flag))]
        public bool Liked { get; }

        // The songs with a file of the artist's albums, by the album's year, then disc and number.
        [DataField(typeof(PersonFields), nameof(PersonFields.Id), false)]
        public long? ArtistId { get; }

        // Where a list of songs comes from; an album, a playlist, the liked songs and an artist are their own source.
        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.SourceId), false)]
        public MusicPlaySource? Source { get; }
    }

    // Exactly one of an album and a list of songs; next to the current song, else at the end.
    public sealed class AddPlayQueueDataV1 : BaseData
    {
        public AddPlayQueueDataV1(long? albumWorkId = null, long[]? workUnitIds = null, bool next = false)
        {
            AlbumWorkId = albumWorkId;
            WorkUnitIds = workUnitIds;
            Next = next;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id), false)]
        public long? AlbumWorkId { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.WorkUnitIds), false)]
        public long[]? WorkUnitIds { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.Flag))]
        public bool Next { get; }
    }

    // The item goes before another one; without one to the end.
    public sealed class MovePlayQueueItemDataV1 : BaseData
    {
        public MovePlayQueueItemDataV1(long? beforeItemId = null)
        {
            BeforeItemId = beforeItemId;
        }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.ItemId), false)]
        public long? BeforeItemId { get; }
    }

    // Version is the one the device read. Shuffle and repeat stay as they are without a value. TakeOver: this device plays from now on, so the saves of any other are outdated.
    public sealed class SavePlayQueueStateDataV1 : BaseData
    {
        public SavePlayQueueStateDataV1(long version, long? currentItemId, long positionMs, bool? isShuffled = null, RepeatMode? repeat = null, bool takeOver = false)
        {
            Version = version;
            CurrentItemId = currentItemId;
            PositionMs = positionMs;
            IsShuffled = isShuffled;
            Repeat = repeat;
            TakeOver = takeOver;
        }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.Version))]
        public long Version { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.ItemId), false)]
        public long? CurrentItemId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs))]
        public long PositionMs { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.IsShuffled), false)]
        public bool? IsShuffled { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.RepeatModeId), false)]
        public RepeatMode? Repeat { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.TakeOver), false)]
        public bool TakeOver { get; }
    }

    public sealed class PlayQueueVersionV1(long version) : BaseResponse
    {
        public long Version { get; } = version;
    }

    // A song as a listener sees it. Without a media asset no file of it is here and it cannot play.
    public sealed class SongV1(long workUnitId, long albumWorkId, string albumTitle, string? title, IReadOnlyList<string> artists, int? discNumber, decimal number, long? durationMs,
        string? coverUrl, long? mediaAssetId, bool isLiked, IReadOnlyList<MusicArtistRefV1>? artistRefs = null) : BaseResponse
    {
        public long WorkUnitId { get; } = workUnitId;
        public long AlbumWorkId { get; } = albumWorkId;
        public string AlbumTitle { get; } = albumTitle;
        public string? Title { get; } = title;
        public IReadOnlyList<string> Artists { get; } = artists;
        public int? DiscNumber { get; } = discNumber;
        public decimal Number { get; } = number;
        public long? DurationMs { get; } = durationMs;
        public string? CoverUrl { get; } = coverUrl;
        public long? MediaAssetId { get; } = mediaAssetId;
        public bool IsPlayable => MediaAssetId is not null;
        public bool IsLiked { get; } = isLiked;

        // The people behind Artists, in the same order.
        public IReadOnlyList<MusicArtistRefV1> ArtistRefs { get; } = artistRefs ?? [];
    }

    public sealed class PlayQueueItemV1(long itemId, SongV1 song) : BaseResponse
    {
        public long ItemId { get; } = itemId;
        public SongV1 Song { get; } = song;
    }

    public sealed class PlayQueueV1(long version, long? currentItemId, long positionMs, bool isShuffled, RepeatMode repeat, IReadOnlyList<PlayQueueItemV1> items) : BaseResponse
    {
        public long Version { get; } = version;
        public long? CurrentItemId { get; } = currentItemId;
        public long PositionMs { get; } = positionMs;
        public bool IsShuffled { get; } = isShuffled;
        public RepeatMode Repeat { get; } = repeat;
        public IReadOnlyList<PlayQueueItemV1> Items { get; } = items;
    }

    public sealed class RecentAlbumV1(long workId, string title, IReadOnlyList<string> artists, int? releaseYear, string? coverUrl, DateTime playedAt, bool isWatchlisted = false) : BaseResponse
    {
        public bool IsWatchlisted { get; } = isWatchlisted;
        public long WorkId { get; } = workId;
        public string Title { get; } = title;
        public IReadOnlyList<string> Artists { get; } = artists;
        public int? ReleaseYear { get; } = releaseYear;
        public string? CoverUrl { get; } = coverUrl;
        public DateTime PlayedAt { get; } = playedAt;
    }
}
