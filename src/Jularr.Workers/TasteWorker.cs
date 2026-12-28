using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Worker;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.System.Media.V1;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Workers
{
    // Only in a preview, in place of the CatalogWorker: the one job of its group that asks no other machine and changes nothing but a profile's own rows of Discover.
    internal sealed class TasteWorker(TimeProvider time, WorkerJobs jobs, WorkerJobRunner runner) : PeriodicWorker(time, jobs, runner, WorkerGroupType.Catalog)
    {
        protected override Task RunOnceAsync(CancellationToken ct) => RunAsync(Runner, ct);

        internal static Task RunAsync(WorkerJobRunner runner, CancellationToken ct) => runner.RunAsync("discoverTaste", (services, token) =>
            services.GetRequiredService<RefreshDiscoverTasteV1>().ExecuteAsync<UpdateResult>(new RefreshDiscoverTasteParametersV1(), default, token), ct);
    }
}
