using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.User.Music.V1
{
    // Search is over title and artists; genre is one of the names the genres list gives.
    public sealed class ReadMusicAlbumsParametersV1 : BaseParameters
    {
        public ReadMusicAlbumsParametersV1(int page = 1, int pageSize = 48, string? search = null, string? genre = null, MusicAlbumOrder order = MusicAlbumOrder.Newest)
        {
            Page = page;
            PageSize = pageSize;
            Search = search;
            Genre = genre;
            Order = order;
        }

        public int Page { get; }
        public int PageSize { get; }

        [DataField(typeof(MusicLibraryFields), nameof(MusicLibraryFields.Search))]
        public string? Search { get; }

        [DataField(typeof(MusicLibraryFields), nameof(MusicLibraryFields.Genre))]
        public string? Genre { get; }

        [DataField(typeof(MusicLibraryFields), nameof(MusicLibraryFields.AlbumOrder))]
        public MusicAlbumOrder Order { get; }
    }

    // Search is over title, album and artists.
    public sealed class ReadMusicSongsParametersV1 : BaseParameters
    {
        public ReadMusicSongsParametersV1(int page = 1, int pageSize = 100, string? search = null, MusicSongOrder order = MusicSongOrder.Title)
        {
            Page = page;
            PageSize = pageSize;
            Search = search;
            Order = order;
        }

        public int Page { get; }
        public int PageSize { get; }

        [DataField(typeof(MusicLibraryFields), nameof(MusicLibraryFields.Search))]
        public string? Search { get; }

        [DataField(typeof(MusicLibraryFields), nameof(MusicLibraryFields.SongOrder))]
        public MusicSongOrder Order { get; }
    }

    public sealed class MusicArtistRefV1(long id, string name) : BaseResponse
    {
        public long Id { get; } = id;
        public string Name { get; } = name;
    }

    // An album with a file here. SongCount counts its songs that have one.
    public sealed class MusicAlbumItemV1(long workId, string title, IReadOnlyList<MusicArtistRefV1> artists, int? year, AlbumKind? albumKindId, string? coverUrl, int songCount) : BaseResponse
    {
        public long WorkId { get; } = workId;
        public string Title { get; } = title;
        public IReadOnlyList<MusicArtistRefV1> Artists { get; } = artists;
        public int? Year { get; } = year;
        public AlbumKind? AlbumKindId { get; } = albumKindId;
        public string? CoverUrl { get; } = coverUrl;
        public int SongCount { get; } = songCount;
    }

    public sealed class MusicGenreV1(string genre, int count) : BaseResponse
    {
        public string Genre { get; } = genre;
        public int Count { get; } = count;
    }
}
