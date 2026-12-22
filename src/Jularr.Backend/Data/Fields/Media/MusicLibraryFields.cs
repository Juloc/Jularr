using Jularr.Backend.Data.Enums.Field;
using Jularr.Backend.Data.Enums.Media;

namespace Jularr.Backend.Data.Fields.Media
{
    public static class MusicLibraryFields
    {
        public static readonly StringField Search = new() { MaximumLength = 200, Required = false, Trim = true, Format = StringFormat.SingleLine };
        public static readonly StringField Genre = new() { MaximumLength = 200, Required = false, Trim = true, Format = StringFormat.SingleLine };
        public static readonly EnumField AlbumOrder = new(typeof(MusicAlbumOrder));
        public static readonly EnumField SongOrder = new(typeof(MusicSongOrder));
    }
}
