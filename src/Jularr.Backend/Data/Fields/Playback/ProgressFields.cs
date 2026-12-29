using Jularr.Backend.Data.Enums.Playback;

namespace Jularr.Backend.Data.Fields.Playback
{
    public static class ProgressFields
    {
        public static readonly EnumField Action = new(typeof(ProgressAction));
        public static readonly BoolField IsUpTo = new();
        public static readonly DateTimeField MarkedAt = new();
    }
}
