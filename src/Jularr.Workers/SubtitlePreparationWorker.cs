using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Service.System.Media.V1;
using Jularr.Backend.Service.User.Playback.V1;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jularr.Workers
{
    // Prepares the subtitles of one waiting video at a time. It only answers what somebody opened or what just arrived, so it is no job of the Owner's schedule.
    internal sealed class SubtitlePreparationWorker(SubtitlePreparations preparations, IServiceScopeFactory scopes, TimeProvider time, ILogger<SubtitlePreparationWorker> logger)
        : BackgroundService
    {
        private static readonly TimeSpan Tick = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan PauseAfterFailure = TimeSpan.FromMinutes(5);

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var wait = Tick;
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(wait, time, stoppingToken);
                    wait = Tick;
                    if (preparations.IsDue)
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        await scope.ServiceProvider.GetRequiredService<PrepareSubtitlesV1>()
                            .ExecuteAsync<UpdateResult>(new SubtitlePreparationParametersV1(), default, stoppingToken);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    logger.LogDebug(exception, "Preparing subtitles is paused.");
                    wait = PauseAfterFailure;
                }
            }
        }
    }
}
