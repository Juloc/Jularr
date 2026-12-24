namespace Jularr.Integrations.Data.Media
{
    // What an audio file's tags say about it; the MusicBrainz release group as Picard and Lidarr write it.
    internal sealed class AudioTags
    {
        public AudioTags(string? title, int? disc, int? track, string? releaseGroupId, string? recordingId = null, long? durationMs = null)
        {
            RecordingId = recordingId;
            DurationMs = durationMs;
            Title = title;
            Disc = disc;
            Track = track;
            ReleaseGroupId = releaseGroupId;
        }

        public string? Title { get; }
        public int? Disc { get; }
        public int? Track { get; }
        public string? ReleaseGroupId { get; }

        // The MusicBrainz recording; taggers call its tag the "track id".
        public string? RecordingId { get; }
        public long? DurationMs { get; }

        // What the file's own audio stream is: "flac", "alac", "mp3", "aac", "opus", "vorbis", "pcm", "wavpack" or "other".
        public string? Codec { get; init; }
        public int? BitDepth { get; init; }
        public int? SampleRate { get; init; }

        // Kilobits per second, the average of a variable one.
        public int? BitRate { get; init; }
        public bool IsVariableBitRate { get; init; }
    }

    // A Chromaprint fingerprint and the length it was taken from.
    internal sealed class AudioFingerprint
    {
        public AudioFingerprint(int durationSeconds, string value)
        {
            DurationSeconds = durationSeconds;
            Value = value;
        }

        public int DurationSeconds { get; }
        public string Value { get; }
    }
}
