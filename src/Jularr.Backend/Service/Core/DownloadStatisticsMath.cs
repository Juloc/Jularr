namespace Jularr.Backend.Service.Core
{
    // The arithmetic of the Downloads overview graphs, apart from the database and the clock so it can be tested alone.
    internal static class DownloadStatisticsMath
    {
        public const int BucketMinutes = 5;

        // A day of 5-minute buckets.
        public const int BucketsPerDay = 24 * 60 / BucketMinutes;
        public const int RetentionDays = 8;
        public static readonly TimeSpan Bucket = TimeSpan.FromMinutes(BucketMinutes);

        // The start of the bucket a moment falls in.
        public static DateTime BucketStart(DateTime utc) => new(utc.Ticks - utc.Ticks % Bucket.Ticks, DateTimeKind.Utc);

        // Samples older than this are deleted.
        public static DateTime RetentionCutoff(DateTime utc) => BucketStart(utc).AddDays(-RetentionDays);

        // The first bucket of the last 24 hours that end with the bucket of the moment.
        public static DateTime SeriesStart(DateTime utc) => BucketStart(utc).AddMinutes(-BucketMinutes * (BucketsPerDay - 1));

        // One average per bucket, oldest first, the last one being the bucket of the moment; a bucket without samples was idle and is 0.
        public static long[] Series(IEnumerable<(DateTime BucketStart, long ByteSum, int SampleCount)> rows, DateTime utc)
        {
            var start = SeriesStart(utc);
            var series = new long[BucketsPerDay];
            foreach (var row in rows)
            {
                var offset = (row.BucketStart - start).Ticks;
                if (offset < 0 || offset % Bucket.Ticks != 0 || row.SampleCount <= 0) continue;
                var index = offset / Bucket.Ticks;
                if (index < BucketsPerDay) series[index] = row.ByteSum / row.SampleCount;
            }

            return series;
        }

        // What a tunnel's counters moved since the last look: no earlier value says nothing (0), a counter that went down means the tunnel restarted so the new value is all that moved.
        public static long CounterDelta(long? previous, long current) =>
            previous is not { } before ? 0 : current >= before ? current - before : Math.Max(current, 0);

        // The bytes per bucket of the last 24 hours as Series lays them out (oldest first, zeros for empty buckets); the rows are the bytes that moved in a bucket.
        public static long[] TrafficSeries(IEnumerable<(DateTime BucketStart, long Bytes)> rows, DateTime utc)
        {
            var start = SeriesStart(utc);
            var series = new long[BucketsPerDay];
            foreach (var row in rows)
            {
                var offset = (row.BucketStart - start).Ticks;
                if (offset < 0 || offset % Bucket.Ticks != 0) continue;
                var index = offset / Bucket.Ticks;
                if (index < BucketsPerDay) series[index] = row.Bytes;
            }

            return series;
        }

        // The share of the finished downloads that did not fail, in percent with one decimal; nothing finished says nothing.
        public static decimal? SuccessPercent(int completed, int failed) =>
            completed + failed == 0 ? null : Math.Round(100m * completed / (completed + failed), 1, MidpointRounding.AwayFromZero);

        // How long a connected tunnel has run; a tunnel in any other phase has no uptime.
        public static long? UptimeSeconds(bool isConnected, DateTime? startedAt, DateTime utc) =>
            isConnected && startedAt is { } started && utc >= started ? (long)(utc - started).TotalSeconds : null;
    }
}
