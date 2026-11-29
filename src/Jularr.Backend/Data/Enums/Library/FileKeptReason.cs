namespace Jularr.Backend.Data.Enums.Library
{
    // Why a library file that should go stays where it is.
    public enum FileKeptReason : byte
    {
        NoPermission = 1,
        Unreachable = 2,
        InUse = 3,
        ReadOnly = 4,
        Other = 5
    }
}
