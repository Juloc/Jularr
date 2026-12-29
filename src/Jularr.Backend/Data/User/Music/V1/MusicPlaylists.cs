using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;

namespace Jularr.Backend.Data.User.Music.V1
{
    public sealed class MusicSongParametersV1 : BaseParameters
    {
        public MusicSongParametersV1(long workUnitId)
        {
            WorkUnitId = workUnitId;
        }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.Id))]
        public long WorkUnitId { get; }
    }

    public sealed class ReadLikedSongsParametersV1 : BaseParameters
    {
        public ReadLikedSongsParametersV1(int page = 1, int pageSize = 100)
        {
            Page = page;
            PageSize = pageSize;
        }

        public int Page { get; }
        public int PageSize { get; }
    }

    public sealed class ReadPlaylistsParametersV1 : BaseParameters
    {
        public ReadPlaylistsParametersV1(int page = 1, int pageSize = 100)
        {
            Page = page;
            PageSize = pageSize;
        }

        public int Page { get; }
        public int PageSize { get; }
    }

    public sealed class PlaylistParametersV1 : BaseParameters
    {
        public PlaylistParametersV1(long playlistId)
        {
            PlaylistId = playlistId;
        }

        [DataField(typeof(MusicPlaylistFields), nameof(MusicPlaylistFields.Id))]
        public long PlaylistId { get; }
    }

    public sealed class PlaylistSongParametersV1 : BaseParameters
    {
        public PlaylistSongParametersV1(long playlistId, long itemId)
        {
            PlaylistId = playlistId;
            ItemId = itemId;
        }

        [DataField(typeof(MusicPlaylistFields), nameof(MusicPlaylistFields.Id))]
        public long PlaylistId { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.ItemId))]
        public long ItemId { get; }
    }

    public sealed class CreatePlaylistDataV1 : BaseData
    {
        public CreatePlaylistDataV1(string name, bool isShared = false)
        {
            Name = name;
            IsShared = isShared;
        }

        [DataField(typeof(MusicPlaylistFields), nameof(MusicPlaylistFields.Name))]
        public string Name { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.Flag))]
        public bool IsShared { get; }
    }

    // Name and sharing together; the version is the one read.
    public sealed class UpdatePlaylistDataV1 : BaseData
    {
        public UpdatePlaylistDataV1(string name, bool isShared, long version)
        {
            Name = name;
            IsShared = isShared;
            Version = version;
        }

        [DataField(typeof(MusicPlaylistFields), nameof(MusicPlaylistFields.Name))]
        public string Name { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.Flag))]
        public bool IsShared { get; }

        [DataField(typeof(MusicPlaylistFields), nameof(MusicPlaylistFields.Version))]
        public long Version { get; }
    }

    // Exactly one of an album (its songs with a file) and a list of songs; new ones go to the end.
    public sealed class AddPlaylistSongsDataV1 : BaseData
    {
        public AddPlaylistSongsDataV1(long? albumWorkId = null, long[]? workUnitIds = null)
        {
            AlbumWorkId = albumWorkId;
            WorkUnitIds = workUnitIds;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id), false)]
        public long? AlbumWorkId { get; }

        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.WorkUnitIds), false)]
        public long[]? WorkUnitIds { get; }
    }

    public sealed class CreatePlaylistResultV1(long playlistId) : BaseResponse
    {
        public long PlaylistId { get; } = playlistId;
    }

    public sealed class PlaylistVersionV1(long version) : BaseResponse
    {
        public long Version { get; } = version;
    }

    // Added is how many songs were not in the playlist yet.
    public sealed class AddPlaylistSongsResultV1(int added, long version) : BaseResponse
    {
        public int Added { get; } = added;
        public long Version { get; } = version;
    }

    // Count, length and covers are of the songs the reader's library shows.
    public sealed class PlaylistV1(long id, string name, bool isShared, bool isOwn, string ownerName, int songCount, long durationMs, IReadOnlyList<string> coverUrls, long version,
        DateTime createdAt, DateTime updatedAt) : BaseResponse
    {
        public long Id { get; } = id;
        public string Name { get; } = name;
        public bool IsShared { get; } = isShared;
        public bool IsOwn { get; } = isOwn;
        public string OwnerName { get; } = ownerName;
        public int SongCount { get; } = songCount;
        public long DurationMs { get; } = durationMs;
        public IReadOnlyList<string> CoverUrls { get; } = coverUrls;
        public long Version { get; } = version;
        public DateTime CreatedAt { get; } = createdAt;
        public DateTime UpdatedAt { get; } = updatedAt;
    }

    public sealed class SongPlaylistV1(long playlistId, long itemId) : BaseResponse
    {
        public long PlaylistId { get; } = playlistId;
        public long ItemId { get; } = itemId;
    }

    public sealed class PlaylistSongV1(long itemId, DateTime addedAt, SongV1 song) : BaseResponse
    {
        public long ItemId { get; } = itemId;
        public DateTime AddedAt { get; } = addedAt;
        public SongV1 Song { get; } = song;
    }

    public sealed class PlaylistDetailV1(PlaylistV1 playlist, IReadOnlyList<PlaylistSongV1> items) : BaseResponse
    {
        public PlaylistV1 Playlist { get; } = playlist;
        public IReadOnlyList<PlaylistSongV1> Items { get; } = items;
    }
}
