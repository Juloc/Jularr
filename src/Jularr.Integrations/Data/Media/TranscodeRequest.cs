namespace Jularr.Integrations.Data.Media
{
    // Copied video into fragmented MP4: StartSegment's real start, which lies on a keyframe of the file and not on the even grid.
    internal sealed record FragmentedOutput(decimal StartSeconds, bool IsHevc);

    internal sealed class TranscodeRequest
    {
        public TranscodeRequest(string inputPath, string outputDirectory, int startSegment, int segmentSeconds, int? videoStreamIndex, int? audioStreamIndex, bool copyVideo,
            bool copyAudio, IReadOnlyList<string> videoEncoderArguments, IReadOnlyList<string> hardwareAccelerationArguments)
        {
            InputPath = inputPath;
            OutputDirectory = outputDirectory;
            StartSegment = startSegment;
            SegmentSeconds = segmentSeconds;
            VideoStreamIndex = videoStreamIndex;
            AudioStreamIndex = audioStreamIndex;
            CopyVideo = copyVideo;
            CopyAudio = copyAudio;
            VideoEncoderArguments = videoEncoderArguments;
            HardwareAccelerationArguments = hardwareAccelerationArguments;
        }

        public string InputPath { get; }
        public string OutputDirectory { get; }
        public int StartSegment { get; }
        public int SegmentSeconds { get; }
        public int? VideoStreamIndex { get; }
        public int? AudioStreamIndex { get; }
        public bool CopyVideo { get; }
        public bool CopyAudio { get; }
        public IReadOnlyList<string> VideoEncoderArguments { get; }
        public IReadOnlyList<string> HardwareAccelerationArguments { get; }

        // The audio runs later (positive) or earlier (negative) than the picture by this many milliseconds; it is encoded, never copied.
        public int AudioOffsetMs { get; init; }

        // The audio plays this many times as fast as the file says (1 is the file's own); video time v plays the file's audio time (v - offset) * tempo. It is encoded, never copied.
        public decimal AudioTempo { get; init; } = 1m;

        // Converted audio's encoder and channels: stereo AAC unless surround sound is kept.
        public string AudioEncoder { get; init; } = "aac";
        public int AudioChannels { get; init; } = 2;

        // Converted audio's rate in kilobits a second.
        public int AudioKilobits { get; init; } = 192;

        // Converted video's largest height and rate in kilobits a second; none is no cap.
        public int? MaxHeight { get; init; }
        public int? VideoKilobits { get; init; }

        // The filter that applies the height cap, with {height} where it goes; without one only software encoding scales.
        public string? ScaleFilter { get; init; }

        // Writes fragmented MP4 pieces, one per keyframe (piece0.m4s onwards, with init.mp4), instead of MPEG-TS segments of the grid; the video must be copied.
        public FragmentedOutput? Fragmented { get; init; }
    }
}
