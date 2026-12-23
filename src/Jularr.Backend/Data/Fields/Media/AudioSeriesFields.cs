using Jularr.Backend.Data.Enums.Field;
using NpgsqlTypes;

namespace Jularr.Backend.Data.Fields.Media
{
    public static class AudioSeriesFields
    {
        // A MusicBrainz id.
        public static readonly StringField MusicBrainzId = new(NpgsqlDbType.Varchar) { MaximumLength = 36, AllowBlank = false };
        public static readonly StringField Name = new(NpgsqlDbType.Varchar) { MaximumLength = 500, AllowBlank = false };
        public static readonly StringField Query = new() { MaximumLength = 200, AllowBlank = false, Trim = true, Format = StringFormat.SingleLine };
        public static readonly BoolField Switch = new();
        public static readonly StringField CoverUrl = new(NpgsqlDbType.Varchar) { MaximumLength = 500, AllowBlank = false };
        // The entries of a series as JSON rows.
        public static readonly StringField Entries = new();
        public static readonly LongField ProposalId = new() { Minimum = 1 };
        public static readonly LongArrayField ProposalIds = new() { Minimum = 1 };
    }
}
