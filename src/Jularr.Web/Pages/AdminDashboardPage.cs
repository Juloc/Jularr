using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.Instance.V1;
using Jularr.Backend.Data.Admin.System.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Instance;
using Jularr.Backend.Service.Admin.Activity.V1;
using Jularr.Backend.Service.Admin.Instance.V1;
using Jularr.Backend.Service.Admin.System.V1;
using Jularr.Backend.Service.Core;
using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>
/// The dashboard of the base admin (<c>/admin</c>, the first place of the menu; the owner approved the sketch on 2026-12-21), in the order of the sketch: "Needs help" first (failed tasks or tasks that wait for a person, the rows of <see cref="ActivityPage"/>
/// with its Retry door, and storage that is more than 90 % used; hidden when empty), then one tile for each area this installation uses (downloads, storage, requests, services; each opens its page), then the load of the last 24 hours
/// (<see cref="PerformancePage.HistoryChart"/>). An area whose module is off has no tile. The data is what the old dashboard read (<see cref="ReadDashboardV1"/>, <see cref="ReadHealthV1"/>, the download clients, <see cref="ReadActivityV1"/>,
/// <see cref="ReadResourceSamplesV1"/>), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>). A snapshot of the moment the page is opened: live figures would need the stream the old page used (<c>data-live</c>) and a base part that refreshes tiles.
/// "Streams now" (<see cref="ReadStreamsNowV1"/>: playing now, and how many of them transcode) is a tile only with the module Playback, and opens Activity; the load chart has network traffic as its third line.
/// </summary>
// eight trips: the mapped account, the modules, the dashboard, the health, the tasks, the download clients, the streams, the load history
[Page(Path, DownloadsPage.Permission), Budget(Trips = 8, Calls = 8)]
public sealed class AdminDashboardPage(BaseSessionBridge bridge, ReadInstanceModulesV1 readModules, ReadDashboardV1 readDashboard, ReadHealthV1 readHealth, ReadActivityV1 readActivity,
    ReadDownloadClientsV1 readClients, ReadStreamsNowV1 readStreams, ReadResourceSamplesV1 readResources) : Page
{
    public const string Path = "/admin";

    /// <summary>A storage connection that is more than this share used needs help.</summary>
    internal const int FullPercent = 90;

    private DashboardV1? _dashboard;
    private HealthV1? _health;
    private IReadOnlyList<ActivityItemV1> _help = [];
    private IReadOnlyList<DownloadClientV1>? _clients;
    private StreamsNowV1? _streams;
    private ResourceHistoryV1? _resources;
    private bool _requestsOn;

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        var on = (await readModules.ExecuteAsync<BaseDataList<InstanceModuleDetailsV1>>(new ReadInstanceModulesParametersV1(), c.Ct)).Where(m => m.IsEnabled).Select(m => m.Key).ToHashSet(StringComparer.Ordinal);
        _requestsOn = on.Contains("Requests");
        _dashboard = await readDashboard.ExecuteAsync<DashboardV1>(new ReadDashboardParametersV1(), c.Ct);
        _health = await readHealth.ExecuteAsync<HealthV1>(new ReadHealthParametersV1(), c.Ct);
        _help = [.. (await readActivity.ExecuteAsync<PageResult<ActivityItemV1>>(new ReadActivityParametersV1(pageSize: 100, tasksOnly: true), c.Ct)).Items.Where(ActivityPage.NeedsHelp)];
        if (on.Contains("Acquisition")) _clients = [.. await readClients.ExecuteAsync<BaseDataList<DownloadClientV1>>(new ReadDownloadClientsParametersV1(), c.Ct)];
        if (on.Contains("Playback")) _streams = await readStreams.ExecuteAsync<StreamsNowV1>(new ReadStreamsNowParametersV1(), c.Ct);
        if (on.Contains("Diagnostics"))
        {
            try { _resources = await readResources.ExecuteAsync<ResourceHistoryV1>(new ReadPerformanceParametersV1(), c.Ct); }
            catch (SecurityException) { /* the backend refuses without the module: no chart */ }
        }
    }

    public override void Define(PageBody page)
    {
        page.Title("dashboard.title");
        if (_dashboard is not { } dashboard || _health is not { } health) return;

        var full = dashboard.Storage.Where(IsFull).ToArray();
        if (_help.Count > 0 || full.Length > 0)
        {
            var rows = _help.Select(item => (IComponent)new Compose((ref Html h) => ActivityPage.HelpRow(ref h, item))).ToList();
            rows.AddRange(full.Select(mount => (IComponent)new ListRow(new Lead(Ic.Disk, "danger"), new Text(mount.Name),
                new Compose((ref Html h) => h.T("dashboard.full", ("percent", Number((long)Percent(mount))))), new Text("")) { Href = StoragePage.Path, Danger = true }));
            page.Add(new Card("activity.group.help", new RowList([.. rows])) { Flush = true });
        }

        page.Add(new Compose((ref Html h) => Tiles(ref h, dashboard, health)));
        if (_resources is { Samples.Count: > 0 } resources) page.Add(new Card(null, new Compose((ref Html h) => PerformancePage.HistoryChart(ref h, resources))));
    }

    private static double Percent(DashboardStorageV1 mount) => mount is { TotalBytes: > 0 and var total, FreeBytes: { } free } ? Math.Round((total - free) * 100.0 / total) : 0;

    private static bool IsFull(DashboardStorageV1 mount) => mount is { TotalBytes: > 0, FreeBytes: not null } && Percent(mount) > FullPercent;

    private void Tiles(ref Html h, DashboardV1 dashboard, HealthV1 health)
    {
        var boxes = new List<NumberBox>();
        if (_clients is { } clients)
        {
            var active = clients.Sum(client => client.ActiveCount);
            var speed = clients.Sum(client => client.BytesPerSecond);
            var left = clients.Sum(client => client.RemainingBytes);
            var sub = active > 0 && speed > 0 ? Fmt.Rate(ref h, speed) + " · " + h.Plain("dashboard.left") + " " + Fmt.Duration(ref h, TimeSpan.FromSeconds(left / (double)speed)) : h.Plain("dashboard.idle");
            boxes.Add(new NumberBox(Ic.Down, active, "dashboard.downloads", DownloadViews.Overview) { Sub = sub });
        }

        if (_streams is { } streams)
        {
            var sub = streams.Streams > 0 ? Number(streams.Transcodes) + " " + h.Plain("dashboard.transcoding") : h.Plain("dashboard.quiet");
            boxes.Add(new NumberBox(Ic.Activity, (int)streams.Streams, "dashboard.streams", ActivityPage.Path) { Sub = sub });
        }

        var known = dashboard.Storage.Where(mount => mount is { TotalBytes: > 0, FreeBytes: not null }).ToArray();
        if (known.Length > 0)
        {
            var total = known.Sum(mount => mount.TotalBytes!.Value);
            var free = known.Sum(mount => mount.FreeBytes!.Value);
            boxes.Add(new NumberBox(Ic.Disk, Fmt.Bytes(ref h, free), "dashboard.storage", StoragePage.Path) { Sub = h.Plain("dashboard.of") + " " + Fmt.Bytes(ref h, total) });
        }

        if (_requestsOn) boxes.Add(new NumberBox(Ic.Inbox, (int)dashboard.OpenRequests, "dashboard.requests", RequestReviewPage.Path));
        if (health.Services.Count > 0)
        {
            var reachable = health.Services.Count(service => service.HealthStateTypeId == HealthStateType.Available);
            var down = health.Services.FirstOrDefault(service => service.HealthStateTypeId == HealthStateType.Unavailable);
            boxes.Add(new NumberBox(Ic.Link, reachable + " / " + health.Services.Count, "dashboard.services", ServerPage.Path) { Sub = down is null ? null : h.Plain("dashboard.down") + ": " + (down.Name ?? down.Key) });
        }

        if (boxes.Count > 0) new NumberStrip("dashboard.tiles", [.. boxes]) { Many = true }.Write(ref h);
    }
}
