namespace Jularr.Backend.Data.Enums.Acquisition
{
    // What of a book is asked for. An e-book and an audiobook are wished apart: one never fulfils the wish for the other.
    public enum BookWantType : byte
    {
        Ebook = 1,
        Audiobook = 2,
        Both = 3
    }
}
