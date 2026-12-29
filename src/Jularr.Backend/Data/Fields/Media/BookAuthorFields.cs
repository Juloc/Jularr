using Jularr.Backend.Data.Enums.Field;
using NpgsqlTypes;

namespace Jularr.Backend.Data.Fields.Media
{
    public static class BookAuthorFields
    {
        public static readonly StringField GndId = new(NpgsqlDbType.Varchar) { MaximumLength = 20, AllowBlank = false };
        public static readonly StringField Name = new(NpgsqlDbType.Varchar) { MaximumLength = 300, AllowBlank = false };
        public static readonly StringField LifeDates = new(NpgsqlDbType.Varchar) { MaximumLength = 50 };
        public static readonly StringField Query = new() { MaximumLength = 200, AllowBlank = false, Trim = true, Format = StringFormat.SingleLine };
        public static readonly StringField Language = new(NpgsqlDbType.Varchar) { MaximumLength = 2, Format = StringFormat.Language };
        public static readonly BoolField Switch = new();
        // The titles of an author as JSON rows.
        public static readonly StringField Entries = new();
        public static readonly LongField ProposalId = new() { Minimum = 1 };
        public static readonly LongArrayField ProposalIds = new() { Minimum = 1 };
    }
}
