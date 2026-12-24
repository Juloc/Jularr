using Jularr.Backend.Data.Enums.Field;
using Jularr.Backend.Data.Enums.Media;
using NpgsqlTypes;

namespace Jularr.Backend.Data.Fields.Library
{
    public static class LibraryRootFields
    {
        public static readonly LongField Id = new() { Minimum = 1 };
        public static readonly LongArrayField Ids = new() { Minimum = 1, MaximumLength = 200, IsSet = true };
        public static readonly StringField Name = new(NpgsqlDbType.Varchar) { MaximumLength = 128, AllowBlank = false, Trim = true };
        public static readonly EnumField MediaTypeId = new(typeof(MediaType));
        public static readonly EnumField MediaSubtypeId = new(typeof(MediaSubtype)) { Required = false };
        public static readonly StringField RelativePath = new(NpgsqlDbType.Varchar) { MaximumLength = 1024, Trim = true, Format = StringFormat.RelativePath };
        public static readonly LongField Version = new() { Minimum = 1 };

        // What a library holds and how it is kept, for the overview.
        public static readonly LongField WorkCount = new() { Minimum = 0 };
        public static readonly LongField MissingCount = new() { Minimum = 0 };
        public static readonly LongField UnmatchedCount = new() { Minimum = 0 };
        public static readonly LongField TotalBytes = new() { Minimum = 0 };
        public static readonly DateTimeField LastScanAt = new() { Required = false };
        public static readonly BoolField IsScanning = new();
        public static readonly BoolField WithFigures = new();
    }
}
