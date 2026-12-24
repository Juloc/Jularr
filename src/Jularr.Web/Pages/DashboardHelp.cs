using System.Globalization;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.System.V1;
using Jularr.Backend.Data.Admin.Worker.V1;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Instance;
using Jularr.Backend.Data.Enums.Worker;

namespace Jularr.Web.Pages;

/// <summary>When a failed job tries again, in words: a text key and, for a time, its number. <paramref name="Soon"/>: it needs nobody, it runs again by itself within minutes.</summary>
public sealed record JobRetry(string Key, int Count = 0, bool Soon = false)
{
    // a try that waits longer than this is worth a "Run again"
    private static readonly TimeSpan SoonWithin = TimeSpan.FromMinutes(10);

    // the kept time of a job that a worker runs is never much older: past it nothing runs this job, and the page claims no new try
    private static readonly TimeSpan Late = TimeSpan.FromMinutes(5);

    /// <param name="workerHere">Whether the workers run in this process; if not, the job is known only from what the last pass kept in the database.</param>
    /// <returns>Null when no new try is known: nothing may then say that one comes.</returns>
    public static JobRetry? Of(WorkerJobV1 job, bool workerHere, DateTime now)
    {
        if (job.IsPaused) return new("dashboard.retry.paused");
        if (workerHere && job.WorkerJobStateTypeId == WorkerJobStateType.Running) return new("dashboard.retry.now", Soon: true);
        if (workerHere && job.WorkerJobStateTypeId == WorkerJobStateType.WaitingForUse) return new("dashboard.retry.unused");
        if (job.NextRunAt is not { } next || next < now - Late && !workerHere) return null;
        var left = next - now;
        if (left < TimeSpan.FromSeconds(90)) return new("dashboard.retry.soon", Soon: true);
        return left < TimeSpan.FromMinutes(90) ? new("dashboard.retry.minutes", (int)Math.Round(left.TotalMinutes), left <= SoonWithin) : new("dashboard.retry.hours", (int)Math.Round(left.TotalHours));
    }
}

/// <summary>Where a service that does not answer is set up, the word of the button that leads there and the word for its kind.</summary>
public sealed record ServiceHelp(string Href, string ActionKey, string KindKey)
{
    // the old host's pages, as the list of the download settings has them, until they are on base
    private const string NewsServers = "/Admin/Downloads/Servers", DownloadPrograms = "/Admin/Downloads/Clients";

    /// <summary>Without these Jularr cannot keep or fetch files; they are what fails the health check (the workers' own rule), so they are what needs help.</summary>
    public static bool NeedsHelp(HealthServiceV1 service) => service is { HealthStateTypeId: HealthStateType.Unavailable, HealthServiceTypeId: HealthServiceType.Database or HealthServiceType.Storage or HealthServiceType.DownloadClient };

    public static ServiceHelp Of(HealthServiceV1 service, IReadOnlyList<DownloadClientV1> clients)
    {
        // the keys of the health check: "mount:5", "connection:7", "mediaserver:plex", "provider:tmdb", "database"
        var id = long.TryParse(service.Key.AsSpan(service.Key.IndexOf(':') + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;
        return service.HealthServiceTypeId switch
        {
            HealthServiceType.Storage => new(id > 0 ? StorageEditPage.Address(id) : StoragePage.Path, "dashboard.check_storage", "dashboard.service.storage"),
            HealthServiceType.Indexer => new(id > 0 ? SourceEditPage.Address(id) : SourcesPage.Path, "dashboard.check_connection", "dashboard.service.indexer"),
            // an external download program (SABnzbd) has a page of its own; every other one is a news server of Jularr's own downloads
            HealthServiceType.DownloadClient when clients.Any(client => client.AcquisitionConnectionId == id && client.DownloadClientKindId is DownloadClientKind.Sabnzbd or DownloadClientKind.Qbittorrent)
                => new(DownloadPrograms, "dashboard.check_connection", "dashboard.service.client"),
            HealthServiceType.DownloadClient => new(NewsServers, "dashboard.check_connection", "dashboard.service.newsserver"),
            HealthServiceType.MediaServer => new(MediaServersPage.Path, "dashboard.check_connection", "dashboard.service.mediaserver"),
            HealthServiceType.Provider => new(ProvidersPage.Path, "dashboard.check_connection", "dashboard.service.provider"),
            _ => new(ServerPage.Path, "dashboard.look_at_server", "dashboard.service.database"),
        };
    }

    /// <summary>The cause in words when it is known; null for "does not answer", which the title says.</summary>
    public static string? CauseKey(HealthServiceV1 service) => service switch
    {
        { HealthServiceTypeId: HealthServiceType.Storage, ErrorKey: { } code } when code != "storage_unavailable" => "storage.problem." + StoragePage.Problem(code),
        { ErrorKey: "acquisition_authentication_failed" } => "dashboard.service.refused",
        _ => null,
    };
}
