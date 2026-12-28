namespace Jularr.Integrations.Data.Dnb
{
    internal enum DnbFailure : byte
    {
        Unavailable,
        NotFound,
        InvalidResponse
    }

    internal sealed class DnbException(DnbFailure failure, string message, Exception? innerException = null) : Exception(message, innerException)
    {
        public DnbFailure Failure { get; } = failure;
    }

    // A person as the GND knows them. RecordCount counts their records among the first hundred of the search.
    internal sealed record DnbAuthor(string GndId, string Name, string? LifeDates, int RecordCount);

    // One German spoken-word record. Date is "yyyy" or "yyyy-MM": when it is out or announced for.
    internal sealed record DnbRecord(string Title, string? Subtitle, string? Edition, IReadOnlyList<string> Narrators, string? Date, IReadOnlyList<string> Isbns);

    // IsTruncated: the person has more records than are read, the oldest are missing.
    internal sealed record DnbAuthorRecords(string GndId, string Name, string? LifeDates, IReadOnlyList<DnbRecord> Records, bool IsTruncated);

    // One title of an author as a reading or an audio play, across its CDs, downloads and reissues. FirstDate is the earliest of its records.
    internal sealed record DnbTitle(string Key, bool IsAudioPlay, string Title, IReadOnlyList<string> Narrators, string? FirstDate, IReadOnlyList<string> Isbns);
}
