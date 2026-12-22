namespace Jularr.Backend.Data.Enums.Media
{
    // What an album is, as MusicBrainz calls a release group (MusicAlbums.AlbumKindId).
    public enum AlbumKind : byte
    {
        Album = 1,
        Ep = 2,
        Single = 3,
        Broadcast = 4,
        Other = 5
    }

    public enum AlbumSecondaryKind : byte
    {
        Live = 1,
        Compilation = 2,
        Soundtrack = 3,
        Remix = 4,
        Other = 5
    }
}
