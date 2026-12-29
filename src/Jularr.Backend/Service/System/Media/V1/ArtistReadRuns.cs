using System.Globalization;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Service.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jularr.Backend.Service.System.Media.V1
{
    public enum ArtistReadStatus { Reading, Done, Failed }

    // The artists whose discography a page asked for in the last minutes. Reading one does not hold up the page: it goes on beside it (at MusicBrainz's own pace) and Changed names it when it ends.
    // Who may see the artist is decided by the services of the page, which run before.
    public sealed class ArtistReadRuns
    {
        private readonly KeptRuns<Run> _runs;

        public ArtistReadRuns(IServiceScopeFactory scopes, TimeProvider time, ILogger<ArtistReadRuns> logger)
        {
            _runs = new KeptRuns<Run>(scopes, time, logger, TimeSpan.FromMinutes(5), name => Changed?.Invoke(name));
        }

        public event Action<string>? Changed;

        public static bool IsName(string text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0;

        // Starts to read this artist, unless that runs or ran just now; again: a failed one is asked anew.
        public ArtistReadStatus Start(long personId, bool again = false)
        {
            var name = personId.ToString(CultureInfo.InvariantCulture);
            var failed = _runs.Find(name)?.Status == ArtistReadStatus.Failed;
            return _runs.Start(name, again && failed, now => new Run(name, now), [personId], AskAsync).Status;
        }

        private async Task AskAsync(IServiceProvider services, Run run, long id)
        {
            await services.GetRequiredService<ReadMusicArtistNowV1>().ExecuteAsync<UpdateResult>(new MusicArtistParametersV1(id), default, CancellationToken.None);
            run.End(ArtistReadStatus.Done);
            Changed?.Invoke(run.Name);
        }

        private sealed class Run(string name, DateTimeOffset startedAt) : IKeptRun
        {
            private volatile ArtistReadStatus _status = ArtistReadStatus.Reading;

            public string Name { get; } = name;
            public DateTimeOffset StartedAt { get; } = startedAt;
            public ArtistReadStatus Status => _status;
            public bool IsRunning => _status == ArtistReadStatus.Reading;

            public void End(ArtistReadStatus status) => _status = status;

            public bool Fail(long question, DateTimeOffset now)
            {
                if (_status != ArtistReadStatus.Reading) return false;
                _status = ArtistReadStatus.Failed;
                return true;
            }
        }
    }
}
