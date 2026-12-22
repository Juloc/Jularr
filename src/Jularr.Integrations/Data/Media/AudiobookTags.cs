namespace Jularr.Integrations.Data.Media
{
    // What an audiobook or audio play file says about itself; a value the file does not carry is null.
    internal sealed record AudiobookTags(string? Album, string? Authors, string? Title, int? Track, int? Disc, bool IsAudioPlay, IReadOnlyList<AudiobookNarrator> Narrators,
        string? Language, string? Publisher, int? Year, decimal? Volume, string? Isbn, int? AniListId);

    // Credit is the figure a voice plays in an audio play.
    internal sealed record AudiobookNarrator(string Name, string? Credit);
}
