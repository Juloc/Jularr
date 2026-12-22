namespace Jularr.Backend.Data.Enums.Media
{
    // How an edition is published (EditionFormats).
    public enum EditionFormat : byte
    {
        Print = 1,
        Ebook = 2,
        Audiobook = 3,
        Comic = 4,
        // A recording with divided roles; Audiobook is read by one or a few.
        AudioPlay = 5
    }
}
