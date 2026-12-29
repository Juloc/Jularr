namespace Jularr.Backend.Logic.Playback
{
    internal sealed record KeyframeSegment(TimeSpan Start, TimeSpan Duration);

    // The segments of a playlist whose video is copied: it can only be cut at keyframes.
    internal sealed record KeyframeSegments(IReadOnlyList<KeyframeSegment> Segments, TimeSpan Longest, TimeSpan FirstKeyframe)
    {
        private static readonly TimeSpan Shortest = TimeSpan.FromSeconds(6);
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);
        private static readonly TimeSpan LatestFirstKeyframe = TimeSpan.FromSeconds(0.5);

        // A segment ends at the first keyframe at least six seconds after its start. Null when the keyframes do not allow such a playlist.
        public static KeyframeSegments? Build(IReadOnlyList<TimeSpan> keyframes, TimeSpan duration)
        {
            var times = keyframes.Where(time => time < duration).Order().ToList();
            if (times.Count == 0 || times[0] > LatestFirstKeyframe)
            {
                return null;
            }

            var segments = new List<KeyframeSegment>();
            var start = TimeSpan.Zero;
            foreach (var time in times)
            {
                if (time - start >= Shortest)
                {
                    segments.Add(new KeyframeSegment(start, time - start));
                    start = time;
                }
            }

            segments.Add(new KeyframeSegment(start, duration - start));
            var longest = segments.Max(segment => segment.Duration);
            return longest > Limit ? null : new KeyframeSegments(segments, longest, times[0]);
        }

        // The last segment that starts at or before this time.
        public int IndexAt(TimeSpan time)
        {
            var index = Segments.Count - 1;
            while (index > 0 && Segments[index].Start > time)
            {
                index--;
            }

            return index;
        }
    }
}
