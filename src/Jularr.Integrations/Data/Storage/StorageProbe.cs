namespace Jularr.Integrations.Data.Storage
{
    // Readable or why not, with volume space; a local folder that holds files names its filesystem.
    internal sealed class StorageProbe(bool isReadable, string? code, long? freeBytes, long? totalBytes, string? filesystemIdentity = null)
    {
        public bool IsReadable { get; } = isReadable;
        public string? Code { get; } = code;
        public long? FreeBytes { get; } = freeBytes;
        public long? TotalBytes { get; } = totalBytes;
        public string? FilesystemIdentity { get; } = filesystemIdentity;
    }
}
