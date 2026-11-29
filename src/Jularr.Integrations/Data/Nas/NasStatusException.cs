namespace Jularr.Integrations.Data.Nas
{
    // The NAS refused a request with a status of its own (a file in use, a read-only file); the status name says which.
    public sealed class NasStatusException(string status) : IOException("The SMB server answered " + status + ".")
    {
        public string Status { get; } = status;
    }
}
