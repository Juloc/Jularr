using NpgsqlTypes;

namespace Jularr.Backend.Data.Fields.Library
{
    // What an audio file's own stream says, and whether a person set the file's quality.
    public static class AudioFileFields
    {
        public static readonly StringField Codec = new(NpgsqlDbType.Varchar) { MaximumLength = 16, Required = false };
        public static readonly IntField BitDepth = new() { Minimum = 1, Maximum = 64, Required = false };
        public static readonly IntField SampleRate = new() { Minimum = 1, Required = false };
        public static readonly IntField BitRate = new() { Minimum = 1, Required = false };
        public static readonly BoolField IsQualityChosen = new();
        public static readonly StringField ReleaseName = new(NpgsqlDbType.Varchar) { MaximumLength = 500, Required = false };
    }
}
