namespace Jularr.Backend.Data.Enums.Acquisition
{
    // What a viewer is told about a request, derived from the stored request, its download and the last search.
    public enum RequestStateType : byte
    {
        AwaitingApproval = 1,
        Searching = 2,
        Downloading = 3,
        Done = 4,
        NotFound = 5,
        Rejected = 6
    }
}
