using NpgsqlTypes;

namespace Jularr.Backend.Data.Fields.Playback
{
    public static class MusicPlaylistFields
    {
        public const int MaximumSongs = 5000;

        public static readonly LongField Id = new() { Minimum = 1, Required = false };
        public static readonly StringField Name = new(NpgsqlDbType.Varchar) { MaximumLength = 100, AllowBlank = false, Trim = true };
        public static readonly LongField Version = new() { Minimum = 1 };
        public static readonly LongArrayField Ids = new() { MaximumLength = MaximumSongs };
        public static readonly IntArrayField Orders = new() { Minimum = 0 };
    }
}
