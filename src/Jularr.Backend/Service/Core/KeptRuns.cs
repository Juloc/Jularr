using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jularr.Backend.Service.Core
{
    // A search that asks several others at once and is kept in memory for a while: its name, when it began and the questions it still waits for.
    internal interface IKeptRun
    {
        string Name { get; }
        DateTimeOffset StartedAt { get; }
        bool IsRunning { get; }

        // The question ends without an answer; false when it has answered already.
        bool Fail(long question, DateTimeOffset now);
    }

    // The searches of the last minutes, by name. Every question of a new search is asked on its own, without a request waiting for it; changed names the search whenever a question ends without an answer.
    internal sealed class KeptRuns<TRun>(IServiceScopeFactory scopes, TimeProvider time, ILogger logger, TimeSpan lifetime, Action<string> changed) where TRun : class, IKeptRun
    {
        private const int MaximumRuns = 40;

        private readonly Dictionary<string, TRun> _runs = new(StringComparer.Ordinal);
        private readonly object _gate = new();

        public TRun? Find(string name)
        {
            lock (_gate) return _runs.TryGetValue(name, out var run) && time.GetUtcNow() - run.StartedAt <= lifetime ? run : null;
        }

        // The search of this name that ran last, or a new one when there is none, it is too old or a new one is wanted (one that still runs is never begun again).
        public TRun Start(string name, bool again, Func<DateTimeOffset, TRun> create, IReadOnlyList<long> questions, Func<IServiceProvider, TRun, long, Task> ask)
        {
            TRun run;
            lock (_gate)
            {
                var now = time.GetUtcNow();
                foreach (var old in _runs.Values.Where(known => now - known.StartedAt > lifetime).Concat(_runs.Values.OrderByDescending(known => known.StartedAt).Skip(MaximumRuns)).ToArray())
                {
                    _runs.Remove(old.Name);
                }

                if (_runs.TryGetValue(name, out var last) && (!again || last.IsRunning))
                {
                    return last;
                }

                run = create(now);
                _runs[name] = run;
            }

            Ask(run, questions, ask);
            return run;
        }

        // Puts these questions of a kept search, again for ones that failed. The questions belong to nobody's request: they go on when the page is closed.
        public void Ask(TRun run, IReadOnlyList<long> questions, Func<IServiceProvider, TRun, long, Task> ask)
        {
            using (ExecutionContext.IsFlowSuppressed() ? default : ExecutionContext.SuppressFlow())
            {
                foreach (var question in questions)
                {
                    _ = Task.Run(() => AskAsync(run, question, ask));
                }
            }
        }

        private async Task AskAsync(TRun run, long question, Func<IServiceProvider, TRun, long, Task> ask)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await ask(scope.ServiceProvider, run, question);
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "A question of the search {Search} got no answer.", run.Name);
            }

            // A question that ended without an answer has failed.
            if (run.Fail(question, time.GetUtcNow())) changed(run.Name);
        }
    }
}
