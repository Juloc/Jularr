namespace Jularr.Backend.Data.Enums.Library
{
    // The states the file list is filtered by; a file may be in more than one (missing and without a work).
    public enum LibraryFileStateType : byte
    {
        Present = 1,
        Missing = 2,
        WithoutWork = 3
    }
}
