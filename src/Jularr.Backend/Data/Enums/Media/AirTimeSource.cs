namespace Jularr.Backend.Data.Enums.Media
{
    // Who knows the moment an episode is broadcast, the better source first: this order is the one place that decides it, stored as "WorkUnits"."ReleasedAtSourceId".
    // AniList names anime only, so anime take AniList's moment and TVmaze's where AniList has none; every other series takes TVmaze's.
    public enum AirTimeSource : byte
    {
        AniList = 1,
        TvMaze = 2
    }
}
