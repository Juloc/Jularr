using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jularr.Backend.Service.System.Media.V1
{
    public sealed record ReleaseSongV1(int Disc, int Number, string Title, long? DurationMs);

    // The songs of records the library does not have, read from MusicBrainz beside the pages that show them and kept for an hour. The name of a run is the release group's id.
    public sealed class ReleaseSongRuns
    {
        private readonly KeptRuns<Run> _runs;

        public ReleaseSongRuns(IServiceScopeFactory scopes, TimeProvider time, ILogger<ReleaseSongRuns> logger)
        {
            _runs = new KeptRuns<Run>(scopes, time, logger, TimeSpan.FromHours(1), name => Changed?.Invoke(name));
        }

        public event Action<string>? Changed;

        public static bool IsName(string text) => Guid.TryParseExact(text, "D", out _);

        // Starts to read this record's songs, unless that runs or is kept; again: a failed one is asked anew. Songs is null until they are read. The caller has checked that the person may see the record.
        public (bool Failed, IReadOnlyList<ReleaseSongV1>? Songs) Start(string releaseGroupId, bool again = false)
        {
            var failed = _runs.Find(releaseGroupId) is { IsRunning: false, Songs: null };
            var run = _runs.Start(releaseGroupId, again && failed, now => new Run(releaseGroupId, now), [1], AskAsync);
            return (run is { IsRunning: false, Songs: null }, run.Songs);
        }

        private async Task AskAsync(IServiceProvider services, Run run, long question)
        {
            var album = await services.GetRequiredService<MusicMetadata>().ReadAsync(run.Name, CancellationToken.None);
            run.End([.. album.Tracks.GroupBy(track => track.Disc).SelectMany(disc => disc.Select((track, at) => new ReleaseSongV1(track.Disc, at + 1, track.Title, track.DurationMs)))]);
            Changed?.Invoke(run.Name);
        }

        private sealed class Run(string name, DateTimeOffset startedAt) : IKeptRun
        {
            private volatile bool _running = true;
            private volatile IReadOnlyList<ReleaseSongV1>? _songs;

            public string Name { get; } = name;
            public DateTimeOffset StartedAt { get; } = startedAt;
            public bool IsRunning => _running;
            public IReadOnlyList<ReleaseSongV1>? Songs => _songs;

            public void End(IReadOnlyList<ReleaseSongV1> songs)
            {
                _songs = songs;
                _running = false;
            }

            public bool Fail(long question, DateTimeOffset now)
            {
                if (!_running) return false;
                _running = false;
                return true;
            }
        }
    }
}
