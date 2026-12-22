using Jularr.Backend.Data.Enums.Field;
using Jularr.Backend.Data.Enums.Media;
using NpgsqlTypes;

namespace Jularr.Backend.Data.Fields.Media
{
    public static class MusicArtistFields
    {
        public static readonly EnumField ArtistKindId = new(typeof(ArtistKind)) { Required = false };
        public static readonly StringField Address = new(NpgsqlDbType.Varchar) { MaximumLength = 500, Required = false };
        public static readonly StringField Author = new(NpgsqlDbType.Varchar) { MaximumLength = 300, Required = false };
        public static readonly StringField License = new(NpgsqlDbType.Varchar) { MaximumLength = 100, Required = false };
        public static readonly BoolField KeepPicture = new();
        // A MusicBrainz id.
        public static readonly StringField ReleaseGroupId = new(NpgsqlDbType.Varchar) { MaximumLength = 36, AllowBlank = false };
        // Release groups as JSON rows.
        public static readonly StringField Releases = new();
        public static readonly StringField Letter = new(NpgsqlDbType.Varchar) { MaximumLength = 1, Required = false, AllowBlank = false };
        public static readonly StringField Query = new() { MaximumLength = 200, Required = false, Trim = true, Format = StringFormat.SingleLine };
    }
}
