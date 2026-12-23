using Jularr.Backend.Service.User.Playback.V1;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class SubtitlePreparationTests
    {
        [TestMethod]
        public void Queue_TakesTheNewestFirst_WithoutDuplicates_Bounded_AndWaitsForDelayedOnes()
        {
            var clock = new Clock();
            var queue = new SubtitlePreparations(clock);
            queue.Ask(File(1));
            queue.Ask(File(2));
            queue.Ask(File(1));
            queue.AddRecent([2, 3]);
            queue.Ask(File(4), TimeSpan.FromMinutes(2));
            CollectionAssert.AreEqual(new long[] { 1, 2, 3 }, Take(queue));

            clock.Now += TimeSpan.FromMinutes(2);
            CollectionAssert.AreEqual(new long[] { 4 }, Take(queue));

            for (var id = 1; id <= SubtitlePreparations.Capacity + 5; id++)
            {
                queue.Ask(File(id));
            }

            var taken = Take(queue);
            Assert.HasCount(SubtitlePreparations.Capacity, taken);
            Assert.AreEqual(SubtitlePreparations.Capacity + 5, taken[0]);
            Assert.AreEqual(6, taken[^1]);
        }

        [TestMethod]
        public void RecentFiles_AreNotQueuedAgain_AndAFailedOneOnlyAfterADay()
        {
            var clock = new Clock();
            var queue = new SubtitlePreparations(clock);
            queue.Prepared(1);
            queue.Failed(2);
            queue.AddRecent([1, 2]);
            Assert.IsEmpty(Take(queue));

            clock.Now += TimeSpan.FromDays(1);
            Assert.IsFalse(queue.IsFailed(2));
            queue.AddRecent([1, 2]);
            CollectionAssert.AreEqual(new long[] { 2 }, Take(queue));
        }

        private static SubtitlePreparation File(long id) => new(SubtitlePreparationKind.File, id);

        private static long[] Take(SubtitlePreparations queue)
        {
            var taken = new List<long>();
            while (queue.TryTake(out var item))
            {
                taken.Add(item.Id);
            }

            return [.. taken];
        }

        private sealed class Clock : TimeProvider
        {
            public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

            public override DateTimeOffset GetUtcNow() => Now;
        }
    }
}
