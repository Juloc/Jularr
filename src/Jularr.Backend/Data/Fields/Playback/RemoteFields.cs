using Jularr.Backend.Data.Enums.Field;
using NpgsqlTypes;

namespace Jularr.Backend.Data.Fields.Playback
{
    public static class RemoteFields
    {
        public static readonly StringField Type = new(NpgsqlDbType.Varchar) { MaximumLength = 16, AllowBlank = false };
        public static readonly StringField Key = new(NpgsqlDbType.Varchar) { MaximumLength = 16, Required = false };
        // What a phone types; it replaces the whole field of the TV and is never logged.
        public static readonly StringField Text = new(NpgsqlDbType.Varchar) { MaximumLength = 200, Required = false };
        public static readonly StringField InputValue = new(NpgsqlDbType.Text) { MaximumLength = 500 };
        public static readonly StringField Screen = new(NpgsqlDbType.Varchar) { MaximumLength = 8, AllowBlank = false };
        public static readonly StringField Title = new(NpgsqlDbType.Text) { MaximumLength = 500, Required = false };
        public static readonly StringField TrackName = new(NpgsqlDbType.Text) { MaximumLength = 200 };
        public static readonly StringField Language = new(NpgsqlDbType.Varchar) { MaximumLength = 2, Format = StringFormat.Language, Required = false };
        public static readonly DecimalField Speed = new() { Minimum = 0m, Maximum = 16m };
        public static readonly LongField Revision = new() { Minimum = 0 };
        public static readonly IntField WaitSeconds = new() { Minimum = 0, Maximum = 25 };
        public static readonly DateTimeField ReportedAt = new() { Required = false };
        public static readonly BoolField IsOpen = new();
        public static readonly BoolField IsAllowed = new();
        public static readonly BoolField HasPlayer = new();
        public static readonly BoolField IsPlaying = new();
        public static readonly BoolField IsSelected = new();
        public static readonly BoolField HasPrevious = new();
        public static readonly BoolField HasNext = new();
        public static readonly BoolField IsWaiting = new();
    }

    public static class RemoteStoredFields
    {
        public static readonly StringField State = new(NpgsqlDbType.Text);
    }
}
