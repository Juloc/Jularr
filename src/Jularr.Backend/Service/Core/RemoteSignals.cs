namespace Jularr.Backend.Service.Core
{
    internal enum RemoteSignalKind
    {
        /// <summary>Something waits for the TV: a command or a launch.</summary>
        Commands,
        /// <summary>The TV reported a new state.</summary>
        State
    }

    /// <summary>
    /// Wakes the phone remote's waiting calls. The API runs in one process (one host per database), so a signal in memory is enough; the
    /// waiting call also looks into the database about once a second, so a missed wake only costs that. Also counts each phone's commands.
    /// </summary>
    internal sealed class RemoteSignals(TimeProvider time)
    {
        public const int WaitsPerSession = 2;
        public const int CommandsPerMinute = 600;
        public static readonly TimeSpan SafetyTick = TimeSpan.FromSeconds(1);

        private readonly Lock _gate = new();
        private readonly List<Waiter> _waiters = [];
        private readonly Dictionary<Guid, (long Minute, int Count)> _commands = [];

        /// <summary>Listen before the first look, so nothing gets lost in between. A session's third wait ends its oldest one.</summary>
        public Waiter Listen(Guid tvId, RemoteSignalKind kind, Guid sessionId)
        {
            var waiter = new Waiter(this, tvId, kind, sessionId);
            lock (_gate)
            {
                var own = _waiters.Where(item => item.SessionId == sessionId).ToList();
                foreach (var old in own.Take(own.Count - WaitsPerSession + 1))
                {
                    _waiters.Remove(old);
                    old.Release();
                }

                _waiters.Add(waiter);
            }

            return waiter;
        }

        public void Notify(Guid tvId, RemoteSignalKind kind)
        {
            lock (_gate)
            {
                foreach (var waiter in _waiters)
                {
                    if (waiter.TvId == tvId && waiter.Kind == kind) waiter.Wake();
                }
            }
        }

        public bool TryCountCommand(Guid sessionId)
        {
            var minute = time.GetUtcNow().ToUnixTimeSeconds() / 60;
            lock (_gate)
            {
                if (_commands.Count > 1_000)
                {
                    foreach (var key in _commands.Where(item => item.Value.Minute != minute).Select(item => item.Key).ToList()) _commands.Remove(key);
                }

                var count = _commands.TryGetValue(sessionId, out var used) && used.Minute == minute ? used.Count + 1 : 1;
                _commands[sessionId] = (minute, count);
                return count <= CommandsPerMinute;
            }
        }

        internal sealed class Waiter(RemoteSignals owner, Guid tvId, RemoteSignalKind kind, Guid sessionId) : IDisposable
        {
            private readonly WorkSignal _signal = new();
            private volatile bool _released;

            public Guid TvId => tvId;
            public RemoteSignalKind Kind => kind;
            public Guid SessionId => sessionId;

            /// <summary>A newer wait of the same session took its place; this one answers with what it has.</summary>
            public bool IsReleased => _released;

            public void Wake() => _signal.Notify();

            public void Release()
            {
                _released = true;
                _signal.Notify();
            }

            /// <summary>Returns on a signal or after the safety tick, never later than the time left.</summary>
            public Task WaitAsync(TimeSpan left, CancellationToken ct) => _signal.WaitAsync(left < SafetyTick ? left : SafetyTick, owner.Time, ct);

            public void Dispose()
            {
                lock (owner._gate) owner._waiters.Remove(this);
            }
        }

        private TimeProvider Time => time;
    }
}
