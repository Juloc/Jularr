namespace Jularr.Backend.Data.Enums.Operation
{
    // As Sonarr's removal method: the client's job and files go with the entry, or the entry is only ignored and the finished files stay in the client.
    public enum QueueRemovalMethodType : byte
    {
        RemoveFromClient = 1,
        Ignore = 2
    }
}
