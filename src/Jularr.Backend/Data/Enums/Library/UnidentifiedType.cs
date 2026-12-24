namespace Jularr.Backend.Data.Enums.Library
{
    // What the files of a row are.
    public enum UnidentifiedKind : byte
    {
        Music = 1,
        Audiobook = 2
    }

    // How far the suggestion of a row can be trusted. There is no percentage: names and lengths are evidence, not a probability.
    public enum UnidentifiedLevel : byte
    {
        Sure = 1,
        Check = 2,
        Unknown = 3
    }

    public enum UnidentifiedReason : byte
    {
        // The names are exactly the title, or only hold its words.
        TitleExact = 1,
        TitleInName = 2,
        CreatorNamed = 3,
        CreatorNotNamed = 4,
        SeveralWorks = 5,
        // Numbers missing between the parts of an audiobook.
        PartsMissing = 6,
        // Songs of the album without a file, or files that fit no song.
        SongsMissing = 7,
        SongsUnmatched = 8,
        LengthMatches = 9,
        LengthDiffers = 10,
        NoMatch = 11
    }
}
