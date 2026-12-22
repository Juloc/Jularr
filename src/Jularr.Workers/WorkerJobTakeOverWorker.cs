using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.System.Worker.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.System.Worker.V1;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jularr.Workers
{
    // Run now, pause and "pause while used" may be pressed in another process, which only saves them. This takes them over every few
    // seconds with one small query, and at once when the request was saved in this process.
    internal sealed class WorkerJobTakeOverWorker(TimeProvider time, WorkerJobs jobs, WorkerJobRunner runner, IServiceScopeFactory scopes, ILogger<WorkerJobTakeOverWorker> logger) : BackgroundService
    {
        private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);
        private bool _isFailing;

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, runner.Stopping);
            while (!stop.IsCancellationRequested)
            {
                await TakeOverAsync(stop.Token);
                using var limit = new CancellationTokenSource(Interval, time);
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, limit.Token);
                try
                {
                    await jobs.WaitForStoredRequestAsync(wait.Token);
                }
                catch (OperationCanceledException) when (wait.IsCancellationRequested)
                {
                }
            }
        }

        internal async Task TakeOverAsync(CancellationToken ct)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                jobs.TakeOver(await scope.ServiceProvider.GetRequiredService<TakeOverWorkerJobsV1>()
                    .ExecuteAsync<BaseDataList<WorkerJobTakeOverV1>>(new TakeOverWorkerJobsParametersV1(), default, ct));
                _isFailing = false;
            }
            catch (Exception exception) when (!ct.IsCancellationRequested)
            {
                // Once per outage, not every three seconds.
                if (!_isFailing) logger.LogWarning(exception, "The background jobs' requests could not be read.");
                _isFailing = true;
            }
            catch (Exception exception) when (ct.IsCancellationRequested)
            {
                logger.LogDebug(exception, "The read of the background jobs' requests ended with the stop.");
            }
        }
    }
}
