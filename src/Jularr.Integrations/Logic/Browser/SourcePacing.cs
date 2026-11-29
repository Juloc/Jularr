using System.Text.Json;

namespace Jularr.Integrations.Logic.Browser
{
    // How politely the browser asks a source: one page at a time with a pause between pages, and after a refusal a growing wait before the
    // source is asked again, so a source's check is not called up again and again. The mirrors of a source share one wait (annas-archive.gl,
    // .pk and .gd are one source); a refusal never makes the browser try the next mirror at once. The waits outlast a restart.
    internal sealed class SourcePacing
    {
        // The waits after one refusal after another; the last one repeats.
        internal static readonly TimeSpan[] Schedule =
        [
            TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(60)
        ];

        // A source that refused nothing this long starts its schedule anew.
        internal static readonly TimeSpan Forget = TimeSpan.FromHours(3);

        // Pages of one source are opened no closer than a person would click.
        internal static readonly TimeSpan Gap = TimeSpan.FromSeconds(10);
        private readonly TimeSpan _gap;

        private readonly TimeProvider _time;
        private readonly string? _file;
        private readonly Lock _lock = new();
        private readonly Dictionary<string, State> _sources = new(StringComparer.Ordinal);
        private readonly Dictionary<string, DateTimeOffset> _opened = new(StringComparer.Ordinal);

        public SourcePacing(TimeProvider time, string? file = null, TimeSpan? gap = null)
        {
            _time = time;
            _gap = gap ?? Gap;
            _file = file;
            Load();
        }

        // The mirrors of a source differ only in their last label.
        internal static string Key(Uri address)
        {
            var host = address.IdnHost.ToLowerInvariant();
            if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
            var dot = host.LastIndexOf('.');
            return address.HostNameType == UriHostNameType.Dns && dot > 0 ? host[..dot] : host;
        }

        // When the source may be asked again after it refused: in the future while it waits, in the past once the wait is over, null once it answered.
        // Without an address the latest of all sources counts.
        public DateTimeOffset? RetryAt(Uri? address = null)
        {
            lock (_lock)
            {
                if (address is not null) return _sources.GetValueOrDefault(Key(address))?.RetryAt;
                return _sources.Values.Select(state => state.RetryAt).Max();
            }
        }

        public bool IsWaiting(Uri address) => RetryAt(address) > _time.GetUtcNow();

        // The source refused the browser (its check stayed, or it answered 429): it waits the next step of the schedule, or longer when it said so.
        public TimeSpan Refused(Uri address, TimeSpan? retryAfter = null)
        {
            lock (_lock)
            {
                var now = _time.GetUtcNow();
                var key = Key(address);
                var previous = _sources.GetValueOrDefault(key);
                var refusals = previous is { RefusedAt: { } at } && now - at < Forget ? previous.Refusals + 1 : 1;
                var wait = Schedule[Math.Min(refusals, Schedule.Length) - 1];
                if (retryAfter is { } asked && asked > wait) wait = asked > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : asked;
                _sources[key] = new State(refusals, now, now + wait);
                Save();
                return wait;
            }
        }

        // The source answered: the browser is through its check and keeps that session. The count stays a while, so a source that lets
        // one page through and refuses the next still waits longer each time.
        public void Answered(Uri address)
        {
            lock (_lock)
            {
                var key = Key(address);
                if (_sources.GetValueOrDefault(key) is not { RetryAt: not null } state) return;
                _sources[key] = state with { RetryAt = null };
                Save();
            }
        }

        // A person operated the browser, or it begins as a new client: every source may be asked again, from the start of the schedule.
        public void Clear()
        {
            lock (_lock)
            {
                if (_sources.Count == 0) return;
                _sources.Clear();
                Save();
            }
        }

        // How long to wait before the next page of this source may open; the page counts as opened from then on.
        public TimeSpan Open(Uri address)
        {
            lock (_lock)
            {
                var now = _time.GetUtcNow();
                var key = Key(address);
                var at = _opened.TryGetValue(key, out var last) && last + _gap > now ? last + _gap : now;
                _opened[key] = at;
                return at - now;
            }
        }

        private void Load()
        {
            if (_file is null || !File.Exists(_file)) return;
            try
            {
                var saved = JsonSerializer.Deserialize<Dictionary<string, State>>(File.ReadAllText(_file));
                foreach (var (key, state) in saved ?? []) _sources[key] = state;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                // An unreadable file starts without waits; the next refusal writes it anew.
            }
        }

        private void Save()
        {
            if (_file is null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                File.WriteAllText(_file, JsonSerializer.Serialize(_sources));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The waits hold until the next restart.
            }
        }

        internal sealed record State(int Refusals, DateTimeOffset? RefusedAt, DateTimeOffset? RetryAt);
    }
}
