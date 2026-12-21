using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class DownloadStatisticsMathTests
    {
        private static readonly DateTime Now = new(2026, 12, 20, 12, 7, 31, DateTimeKind.Utc);

        [TestMethod]
        public void Bucket_StartsAtTheFiveMinuteMark_AndKeepsUtc()
        {
            var start = DownloadStatisticsMath.BucketStart(Now);
            Assert.AreEqual(new DateTime(2026, 12, 20, 12, 5, 0, DateTimeKind.Utc), start);
            Assert.AreEqual(DateTimeKind.Utc, start.Kind);
            Assert.AreEqual(start, DownloadStatisticsMath.BucketStart(start), "A bucket start is its own start.");
            Assert.AreEqual(new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc), DownloadStatisticsMath.BucketStart(new DateTime(2026, 12, 20, 12, 4, 59, DateTimeKind.Utc)));
        }

        [TestMethod]
        public void Series_IsOneAveragePerBucketOfTheLastDay_AndZeroWhereNothingWasRecorded()
        {
            var current = DownloadStatisticsMath.BucketStart(Now);
            var series = DownloadStatisticsMath.Series(
            [
                (current, 300, 3),
                (current.AddMinutes(-5), 10, 4),
                (current.AddHours(-23).AddMinutes(-55), 70, 1),
                (current.AddHours(-24), 999, 1),
                (current.AddMinutes(5), 999, 1),
                (current.AddMinutes(-2), 999, 1),
                (current.AddMinutes(-10), 999, 0)
            ], Now);
            Assert.AreEqual(DownloadStatisticsMath.BucketsPerDay, series.Length);
            Assert.AreEqual(100, series[^1]);
            Assert.AreEqual(2, series[^2], "Integer average of 10 over 4 samples.");
            Assert.AreEqual(70, series[0], "The oldest bucket is 23 hours and 55 minutes back.");
            Assert.AreEqual(0, series[^3], "A bucket without a valid sample was idle.");
            Assert.AreEqual(172, series.Sum());
            Assert.AreEqual(current.AddHours(-24).AddMinutes(5), DownloadStatisticsMath.SeriesStart(Now));
        }

        [TestMethod]
        public void Retention_KeepsEightDaysOfBuckets()
        {
            Assert.AreEqual(new DateTime(2026, 12, 12, 12, 5, 0, DateTimeKind.Utc), DownloadStatisticsMath.RetentionCutoff(Now));
        }

        [TestMethod]
        public void SuccessPercent_IsTheShareThatDidNotFail_AndNullWhenNothingFinished()
        {
            Assert.IsNull(DownloadStatisticsMath.SuccessPercent(0, 0));
            Assert.AreEqual(100m, DownloadStatisticsMath.SuccessPercent(5, 0));
            Assert.AreEqual(0m, DownloadStatisticsMath.SuccessPercent(0, 3));
            Assert.AreEqual(66.7m, DownloadStatisticsMath.SuccessPercent(2, 1));
            Assert.AreEqual(33.3m, DownloadStatisticsMath.SuccessPercent(1, 2));
        }

        [TestMethod]
        public void Uptime_CountsFromTheStartOnlyWhileConnected()
        {
            Assert.AreEqual(90L, DownloadStatisticsMath.UptimeSeconds(true, Now.AddSeconds(-90), Now));
            Assert.IsNull(DownloadStatisticsMath.UptimeSeconds(false, Now.AddSeconds(-90), Now));
            Assert.IsNull(DownloadStatisticsMath.UptimeSeconds(true, null, Now));
            Assert.IsNull(DownloadStatisticsMath.UptimeSeconds(true, Now.AddSeconds(5), Now), "A start in the future says nothing.");
        }

        [TestMethod]
        public void CounterDelta_IsWhatMoved_ZeroForTheFirstLook_AndTheNewValueAfterARestart()
        {
            Assert.AreEqual(250L, DownloadStatisticsMath.CounterDelta(1000, 1250));
            Assert.AreEqual(0L, DownloadStatisticsMath.CounterDelta(1000, 1000));
            Assert.AreEqual(0L, DownloadStatisticsMath.CounterDelta(null, 987654), "No earlier value: no delta.");
            Assert.AreEqual(40L, DownloadStatisticsMath.CounterDelta(1000, 40), "A counter that went down is a restart: the new value moved.");
            Assert.AreEqual(0L, DownloadStatisticsMath.CounterDelta(1000, 0));
        }

        [TestMethod]
        public void TrafficSeries_IsOneValuePerBucketOfTheLastDay_AlignedWithTheSpeedSeries()
        {
            var current = DownloadStatisticsMath.BucketStart(Now);
            var series = DownloadStatisticsMath.TrafficSeries(
            [
                (current, 300),
                (current.AddMinutes(-5), 10),
                (current.AddHours(-23).AddMinutes(-55), 70),
                (current.AddHours(-24), 999),
                (current.AddMinutes(5), 999),
                (current.AddMinutes(-2), 999)
            ], Now);
            Assert.AreEqual(288, series.Length);
            Assert.AreEqual(300, series[^1]);
            Assert.AreEqual(10, series[^2]);
            Assert.AreEqual(70, series[0]);
            Assert.AreEqual(380, series.Sum(), "Rows outside the 24 hours or off the bucket marks are left out.");
            Assert.AreEqual(DownloadStatisticsMath.Series([(current, 300, 1)], Now).Length, series.Length);
        }
    }
}
