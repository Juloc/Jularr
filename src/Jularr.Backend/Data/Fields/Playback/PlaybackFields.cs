using Jularr.Backend.Data.Enums.Playback;
using NpgsqlTypes;

namespace Jularr.Backend.Data.Fields.Playback
{
    public static class PlaybackFields
    {
        public static readonly GuidField PlaybackSessionId = new();
        public static readonly EnumField PlaybackModeTypeId = new(typeof(PlaybackModeType));
        public static readonly EnumField ProgressPositionTypeId = new(typeof(ProgressPositionType));
        public static readonly LongField PositionMs = new() { Minimum = 0, Maximum = 864_000_000 };
        public static readonly LongField DurationMs = new() { Minimum = 1, Maximum = 864_000_000, Required = false };
        // How much of a waveform one request may ask for.
        public static readonly LongField WaveformLengthMs = new() { Minimum = 1, Maximum = 120_000 };
        // A part of an audiobook, and how many it has.
        public static readonly IntField PartNumber = new() { Minimum = 1, Maximum = 1_000_000, Required = false };
        public static readonly IntField SegmentIndex = new() { Minimum = 0, Maximum = 1_000_000 };
        public static readonly BoolField IsEnded = new();
        public static readonly BoolField IsCompleted = new();
        public static readonly BoolField IsStarted = new();
        // By the reporting device's own clock: when something was watched and when the report is sent.
        public static readonly DateTimeField WatchedAt = new();
        public static readonly DateTimeField SentAt = new();
        public static readonly StringArrayField Formats = new() { ItemMaximumLength = 32 };
        public static readonly StringField StreamUrl = new(NpgsqlDbType.Text) { MaximumLength = 256, Required = false };
        // The signed, time-limited address a cast device plays from (it cannot sign in).
        public static readonly StringField CastToken = new(NpgsqlDbType.Varchar) { MaximumLength = 1024, AllowBlank = false };
        public static readonly StringField CastUrl = new(NpgsqlDbType.Text) { MaximumLength = 1200 };
        public static readonly StringField TrackKey = new(NpgsqlDbType.Varchar) { MaximumLength = 24, AllowBlank = false };
        public static readonly BoolField IsSupported = new();
        // A subtitle in a styled format (ASS/SSA) that the browser draws itself; the asking client wants it as it is, not as WebVTT.
        public static readonly BoolField IsStyled = new();
        // A font a file carries: its number in the file and its name.
        public static readonly IntField FontKey = new() { Minimum = 0, Maximum = 100_000 };
        public static readonly StringField FontName = new(NpgsqlDbType.Varchar) { MaximumLength = 255, AllowBlank = false };
        public static readonly LongField FontSizeBytes = new() { Minimum = 0 };
        // A subtitle translated by the local model: none, queued, running, done or failed, and how many cues are translated of all.
        public static readonly StringField TranslationState = new(NpgsqlDbType.Varchar) { MaximumLength = 16 };
        public static readonly IntField TranslationCues = new() { Minimum = 0, Maximum = 100_000 };
        public static readonly BoolField Styled = new();
        public static readonly BoolField IsSelected = new();
        public static readonly BoolField IsSecond = new();
        public static readonly BoolField IsPicture = new();
        public static readonly BoolField IsNew = new();
        public static readonly BoolField IsReduced = new();
        // The most sound channels the device's output takes; without one stereo.
        public static readonly IntField MaxAudioChannels = new() { Minimum = 2, Maximum = 8, Required = false };
        // The audio runs later (positive) or earlier (negative) than the picture by this many milliseconds.
        public static readonly IntField AudioOffsetMs = new() { Minimum = -10_000, Maximum = 10_000 };
        // The audio plays this many times as fast as the file says: it runs a little faster or slower than the picture, such as a PAL track (25 fps) on a 23.976 fps video.
        public static readonly DecimalField AudioTempo = new() { Minimum = 0.90m, Maximum = 1.10m, Scale = 6 };
        // A subtitle shows later (positive) or earlier (negative) by this many milliseconds, and at this many times its own speed; see the sync endpoint.
        public static readonly IntField SubtitleOffsetMs = new() { Minimum = -600_000, Maximum = 600_000 };
        public static readonly DecimalField SubtitleTempo = new() { Minimum = 0.90m, Maximum = 1.10m, Scale = 6 };
        // The Info pane: what a conversion does with the video and the audio.
        public static readonly BoolField CopyVideo = new() { Required = false };
        public static readonly BoolField CopyAudio = new() { Required = false };
        public static readonly IntField TargetHeight = new() { Minimum = 1, Maximum = 100_000, Required = false };
        public static readonly IntField Kilobits = new() { Minimum = 1, Maximum = 10_000_000, Required = false };
        public static readonly StringField Encoder = new(NpgsqlDbType.Varchar) { MaximumLength = 64, Required = false };
    }
}
