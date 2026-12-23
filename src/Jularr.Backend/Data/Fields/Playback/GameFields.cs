using Jularr.Backend.Data.Enums.Field;
using Jularr.Backend.Data.Enums.Playback;
using NpgsqlTypes;

namespace Jularr.Backend.Data.Fields.Playback
{
    public static class GameFields
    {
        public static readonly EnumField GameSaveTypeId = new(typeof(GameSaveType));
        public static readonly ByteArrayField Data = new() { MinimumLength = 1, MaximumLength = 16 * 1024 * 1024 };
        public static readonly DateTimeField UpdatedAt = new();
        public static readonly StringField FileName = new(NpgsqlDbType.Varchar) { MaximumLength = 255, AllowBlank = false };
        public static readonly StringField Emulator = new(NpgsqlDbType.Varchar) { MaximumLength = 32, Required = false };
        public static readonly StringField System = new(NpgsqlDbType.Varchar) { MaximumLength = 32, AllowBlank = false };
        public static readonly StringArrayField Controls = new() { MaximumLength = 20, ItemMaximumLength = 32 };
        public static readonly LongField PlayedMs = new() { Minimum = 0 };
        public static readonly IntField PlayedSeconds = new() { Minimum = 1, Maximum = 300 };
        public static readonly IntArrayField EmulatedPlatforms = new() { Minimum = 1 };
        public static readonly BoolField IsEmulated = new();
        public static readonly BoolField NeedsBios = new();
        public static readonly LongField GameSaveId = new() { Minimum = 1 };
        public static readonly LongField EntryId = new() { Minimum = 1 };
        public static readonly LongField Revision = new() { Minimum = 0 };
        public static readonly StringField SaveName = new(NpgsqlDbType.Varchar) { MaximumLength = 80, Trim = true, Format = StringFormat.SingleLine };
        public static readonly ByteArrayField Picture = new() { MinimumLength = 1, MaximumLength = 512 * 1024 };
        public static readonly BoolField IsCurrent = new();
        public static readonly BoolField IsAutomatic = new();
        public static readonly BoolField IsSame = new();
        public static readonly StringField DumpName = new(NpgsqlDbType.Varchar) { MaximumLength = 500, Required = false };
        public static readonly StringArrayField NameTags = new() { MaximumLength = 40, ItemMaximumLength = 16 };
        public static readonly StringField Revised = new(NpgsqlDbType.Varchar) { MaximumLength = 100, Required = false };
        public static readonly BoolField HasPicture = new();
        public static readonly BoolField IsFinished = new();
        public static readonly IntField RecentLimit = new() { Minimum = 1, Maximum = 50 };
        public static readonly IntField SizeBytes = new() { Minimum = 1 };
        public static readonly DateTimeField CreatedAt = new();
        public static readonly IntField Limit = new() { Minimum = 1 };
    }
}
