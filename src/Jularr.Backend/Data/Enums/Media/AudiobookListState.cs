namespace Jularr.Backend.Data.Enums.Media
{
    // Where the profile is with an audiobook; a finished one that got a new part counts as started.
    public enum AudiobookListState : byte
    {
        New = 1,
        Started = 2,
        Finished = 3
    }
}
