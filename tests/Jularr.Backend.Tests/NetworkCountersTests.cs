using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Tests
{
    // The arithmetic of the network line of the load history: the /proc/net/dev sum and the rate between two readings.
    [TestClass]
    public sealed class NetworkCountersTests
    {
        private const string Dev =
            """
            Inter-|   Receive                                                |  Transmit
             face |bytes    packets errs drop fifo frame compressed multicast|bytes    packets errs drop fifo colls carrier compressed
                lo: 9000000   100    0    0    0     0          0         0  9000000   100    0    0    0     0       0          0
              eth0: 1000      10     0    0    0     0          0         0  500       5     0    0    0     0       0          0
            docker0:200       2      0    0    0     0          0         0  100       1     0    0    0     0       0          0
            """;

        [TestMethod]
        public void ParseTotal_SumsReceivedAndSentOfEveryInterfaceButLoopback()
        {
            Assert.AreEqual(1800L, NetworkCounters.ParseTotal(Dev));
        }

        [TestMethod]
        public void ParseTotal_IsNullWithoutAnInterface()
        {
            Assert.IsNull(NetworkCounters.ParseTotal(""));
            Assert.IsNull(NetworkCounters.ParseTotal("Inter-| Receive | Transmit\n face |bytes\n    lo: 5 1 0 0 0 0 0 0 5 1 0 0 0 0 0 0"));
            Assert.IsNull(NetworkCounters.ParseTotal("eth0: x y"));
        }

        [TestMethod]
        public void Rate_IsBytesPerSecondBetweenTwoReadings()
        {
            Assert.AreEqual(100L, NetworkCounters.Rate(1000, 7000, TimeSpan.FromSeconds(60)));
            Assert.AreEqual(0L, NetworkCounters.Rate(5, 5, TimeSpan.FromSeconds(60)));
            Assert.AreEqual(2L, NetworkCounters.Rate(0, 5, TimeSpan.FromSeconds(2)));
        }

        [TestMethod]
        public void Rate_IsNullWhereItIsUnknown()
        {
            Assert.IsNull(NetworkCounters.Rate(null, 10, TimeSpan.FromSeconds(60)));
            Assert.IsNull(NetworkCounters.Rate(10, null, TimeSpan.FromSeconds(60)));
            Assert.IsNull(NetworkCounters.Rate(100, 50, TimeSpan.FromSeconds(60)));
            Assert.IsNull(NetworkCounters.Rate(10, 20, TimeSpan.Zero));
        }
    }
}
