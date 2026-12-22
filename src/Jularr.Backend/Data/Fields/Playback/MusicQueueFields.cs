using Jularr.Backend.Data.Enums.Playback;

namespace Jularr.Backend.Data.Fields.Playback
{
    public static class MusicQueueFields
    {
        public const int MaximumSongs = 2000;

        public static readonly LongField ItemId = new() { Minimum = 1, Required = false };
        public static readonly LongField Version = new() { Minimum = 0 };
        public static readonly LongArrayField WorkUnitIds = new() { Minimum = 1, MaximumLength = MaximumSongs, Required = false };
        public static readonly LongArrayField Ids = new() { MaximumLength = MaximumSongs };
        public static readonly IntArrayField Orders = new() { Minimum = 0 };
        public static readonly BoolField Flag = new();
        public static readonly BoolField IsShuffled = new() { Required = false };
        public static readonly BoolField TakeOver = new() { Required = false };
        public static readonly EnumField RepeatModeId = new(typeof(RepeatMode)) { Required = false };
        public static readonly EnumField SourceId = new(typeof(MusicPlaySource)) { Required = false };
    }
}
