namespace Jularr.Integrations.Data.Apple
{
    internal enum AppleBooksFailure : byte
    {
        Unavailable,
        InvalidResponse
    }

    internal sealed class AppleBooksException(AppleBooksFailure failure, string message, Exception? innerException = null) : Exception(message, innerException)
    {
        public AppleBooksFailure Failure { get; } = failure;
    }

    // One audiobook as Apple's search names it. The description only tells the language; it is never stored.
    internal sealed record AppleAudiobook(long CollectionId, string CollectionName, string ArtistName, string? ReleaseDate, string? Description);

    // IsTruncated: a store answered as many as it gives at most, so there may be more.
    internal sealed record AppleAudiobooksRead(IReadOnlyList<AppleAudiobook> Audiobooks, bool IsTruncated);
}
