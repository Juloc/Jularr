namespace Jularr.Backend.Data.Enums.Media
{
    // The orders of the library's albums: Newest is what arrived last, Year the latest release first.
    public enum MusicAlbumOrder : byte
    {
        Newest = 1,
        Title = 2,
        Artist = 3,
        Year = 4
    }

    // The orders of the library's songs.
    public enum MusicSongOrder : byte
    {
        Title = 1,
        Artist = 2,
        Album = 3,
        Newest = 4
    }
}
