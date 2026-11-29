namespace Jularr.Backend.Data.Enums.Operation
{
    // As Sonarr's blocklist choice: the release stays allowed, is blocked and its target searched at once, or is only blocked.
    public enum QueueBlocklistMethodType : byte
    {
        DoNotBlocklist = 1,
        BlocklistAndSearch = 2,
        BlocklistOnly = 3
    }
}
