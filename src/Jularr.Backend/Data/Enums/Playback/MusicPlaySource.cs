namespace Jularr.Backend.Data.Enums.Playback
{
    // Where a queued or played song was started from.
    public enum MusicPlaySource : byte
    {
        Album = 1,
        Artist = 2,
        Playlist = 3,
        Queue = 4
    }
}
