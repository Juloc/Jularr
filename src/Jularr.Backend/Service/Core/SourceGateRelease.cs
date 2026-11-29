using Jularr.Integrations.Data.Browser;

namespace Jularr.Backend.Service.Core
{
    // Downloads that wait for the source's check continue by themselves. A source that refused the browser holds them until its wait is
    // over (1, 2, 5, 15, 30, then 60 minutes); then they are released together, and the first that is refused again holds the others
    // without a page of their own. A browser through the check releases them at once. Without the browser they are retried once per
    // interval, because a source may drop its check without anybody opening the browser.
    internal sealed class SourceGateRelease(ISourceBrowser browser, TimeProvider time)
    {
        internal static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);

        // A browser through the check releases again at most this often.
        internal static readonly TimeSpan Gap = TimeSpan.FromMinutes(1);

        private readonly object _lock = new();
        private readonly DateTimeOffset _started = time.GetUtcNow();
        private DateTimeOffset? _releasedAt;

        public bool IsDue() => NextAt() <= time.GetUtcNow();

        // When the waiting downloads are tried again.
        public DateTimeOffset NextAt()
        {
            var retry = browser.IsAvailable ? browser.RetryAt() : null;
            var through = browser.IsAvailable && retry is null && browser.Status is { IsRunning: true, LastOutcome: "read" };
            lock (_lock)
            {
                // The source's wait after its last refusal decides; a release after that wait without a new refusal falls back to the interval.
                if (retry is { } at) return _releasedAt is { } released && released >= at ? released + Interval : at;
                if (through) return _releasedAt is { } last ? last + Gap : time.GetUtcNow();

                // Without the browser the first retry also waits an interval, so a fresh check is not asked again at once.
                return (_releasedAt ?? _started) + Interval;
            }
        }

        // Only a release that moved downloads starts the interval.
        public void Released()
        {
            lock (_lock)
            {
                _releasedAt = time.GetUtcNow();
            }
        }
    }
}
