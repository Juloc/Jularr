namespace Jularr.Backend.Data.Enums.Operation
{
    // Why an entry of the queue stands there, for its filter: it downloads, its files' quality is not one the profile allows, it waits for a person to assign its files,
    // for a check at its source, for anything else of a person (storage, library), or for its indexer's pause.
    public enum QueueReasonType : byte
    {
        Downloading = 1,
        QualityNotAllowed = 2,
        Mapping = 3,
        Source = 4,
        OtherWait = 5,
        Limited = 6
    }
}
