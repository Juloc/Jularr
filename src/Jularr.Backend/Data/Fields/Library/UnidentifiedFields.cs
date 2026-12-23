using Jularr.Backend.Data.Enums.Library;

namespace Jularr.Backend.Data.Fields.Library
{
    public static class UnidentifiedFields
    {
        public static readonly EnumField Kind = new(typeof(UnidentifiedKind)) { Required = false };
        public static readonly EnumField Level = new(typeof(UnidentifiedLevel)) { Required = false };
        // As many files as the audiobook scan reads of one folder.
        public static readonly LongArrayField StoredFileIds = new() { Minimum = 1, MaximumLength = 1000, IsSet = true };
        public static readonly LongArrayField WorkIds = new() { Minimum = 1, MaximumLength = 100000 };
        public static readonly StringField CoverUrl = new() { MaximumLength = 4000, Required = false };
        public static readonly StringField Creator = new() { MaximumLength = 4000, Required = false };
    }
}
