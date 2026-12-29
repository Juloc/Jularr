using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.Instance.V1;
using Jularr.Backend.Data.Admin.System.V1;
using Jularr.Backend.Data.Admin.Worker.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Instance;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Data.Enums.Worker;
using Jularr.Backend.Service.Admin.Activity.V1;
using Jularr.Backend.Service.Admin.Instance.V1;
using Jularr.Backend.Service.Admin.System.V1;
using Jularr.Backend.Service.Admin.Worker.V1;
using Jularr.Backend.Service.Core;
using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>
/// The dashboard of the base admin (<c>/admin</c>, the first place of the menu; the owner approved the sketch on 2026-12-21), in the look the owner chose on 2026-12-22: one tile for each area this installation uses (downloads, storage, requests, services; each opens its page), then "Needs help" (failed tasks or tasks that wait for a person, one row per
/// cause with the one action that helps, or with the time of the next try (<see cref="JobRetry"/>); one row per service that does not answer, leading to where it is set up (<see cref="ServiceHelp"/>); and storage that is more than 90 % used; absent when empty) beside "Running", then the load of the last 24 hours
/// (<see cref="PerformancePage.HistoryChart"/>). An area whose module is off has no tile. The data is what the old dashboard read (<see cref="ReadDashboardV1"/>, <see cref="ReadHealthV1"/>, the download clients, <see cref="ReadActivityV1"/>,
/// <see cref="ReadResourceSamplesV1"/>), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>). A snapshot of the moment the page is opened: live figures would need the stream the old page used (<c>data-live</c>) and a base part that refreshes tiles.
/// "Streams now" (<see cref="ReadStreamsNowV1"/>: playing now, and how many of them transcode) is a tile only with the module Playback, and opens Activity; the load chart has network traffic as its third line.
/// </summary>
// nine trips: the mapped account, the modules, the dashboard, the health, the tasks, the jobs (only with a failed one), the download clients, the streams, the load history;
// "run all again" starts each job with a trip of its own (at most the hundred tasks read, in fact a handful)
[Page(Path, DownloadsPage.Permission, MaxBody = 1024), Budget(Trips = 60, Calls = 60)]
public sealed class AdminDashboardPage(BaseSessionBridge bridge, ReadInstanceModulesV1 readModules, ReadDashboardV1 readDashboard, ReadHealthV1 readHealth, ReadActivityV1 readActivity,
    ReadDownloadClientsV1 readClients, ReadStreamsNowV1 readStreams, ReadResourceSamplesV1 readResources, ReadWorkerJobsV1 readJobs, RunWorkerJobV1 runJob, RetryActivityV1 retry, DismissActivityV1 dismiss, WorkerJobs workers) : Page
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
    private IReadOnlyList<ActivityItemV1> _running = [];
    private IReadOnlyDictionary<string, WorkerJobV1> _jobs = new Dictionary<string, WorkerJobV1>();
    private readonly DateTime _now = DateTime.UtcNow;

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        var on = (await readModules.ExecuteAsync<BaseDataList<InstanceModuleDetailsV1>>(new ReadInstanceModulesParametersV1(), c.Ct)).Where(m => m.IsEnabled).Select(m => m.Key).ToHashSet(StringComparer.Ordinal);
        _requestsOn = on.Contains("Requests");
        _dashboard = await readDashboard.ExecuteAsync<DashboardV1>(new ReadDashboardParametersV1(), c.Ct);
        _health = await readHealth.ExecuteAsync<HealthV1>(new ReadHealthParametersV1(), c.Ct);
        var tasks = (await readActivity.ExecuteAsync<PageResult<ActivityItemV1>>(new ReadActivityParametersV1(pageSize: 100, tasksOnly: true), c.Ct)).Items;
        _help = [.. tasks.Where(ActivityPage.NeedsHelp)];
        if (_help.Any(item => item.OperationTypeId == OperationType.Job)) _jobs = await JobsAsync(c.Ct);
        _running = [.. tasks.Where(ActivityPage.IsRunning).Take(6)];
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

        var tiles = new Compose((ref Html h) => Tiles(ref h, dashboard, health));
        var help = Help([.. dashboard.Storage.Where(IsFull)]);
        page.Add(tiles);
        // a wide screen: what needs help and what runs now side by side; a phone: one below the other
        if (help is not null) page.Add(new PanelRow((3, help), (2, Running()))); else page.Add(Running());
        if (_resources is { Samples.Count: > 0 } resources) page.Add(new Card(null, new Compose((ref Html h) => PerformancePage.HistoryChart(ref h, resources))));
    }

    // ---- what needs help: the cause in words and the one action that helps, in the row ----

    private IComponent? Help(DashboardStorageV1[] full)
    {
        if (_help.Count == 0 && full.Length == 0) return null;
        var storage = full.Select(mount => (IComponent)new ListRow(new Lead(Ic.Disk, "d"), new Compose((ref Html h) => h.T("dashboard.nearly_full", ("name", mount.Name))), new Compose((ref Html h) => h.T("dashboard.full", ("percent", Number((long)Percent(mount))))),
            new LinkButton(StoragePage.Path, "dashboard.look_at_storage", ButtonKind.Tonal) { Mini = true }));
        // one row per cause: what went wrong once is said once, with one button for all it hit
        var causes = _help.GroupBy(item => (Key: CauseKey(item), Way: WayOf(item))).SelectMany(group => group.Key.Way == Way.Services ? ServiceRows([.. group]) : [CauseRow([.. group], group.Key.Way)]);
        IComponent? all = _help.Count(item => WayOf(item) == Way.RunAgain) > 1 ? new PostButton(Path, "dashboard.run_all") { IconName = Ic.Refresh, Kind = ButtonKind.Tonal, Fields = [("do", "run_all")] } : null;
        return new Card("activity.group.help", new RowList([.. causes, .. storage])) { Flush = true, Action = all };
    }

    private async Task<IReadOnlyDictionary<string, WorkerJobV1>> JobsAsync(CancellationToken ct) =>
        (await readJobs.ExecuteAsync<BaseDataList<WorkerJobV1>>(new ReadWorkerJobsParametersV1(), ct)).ToDictionary(job => job.Key, StringComparer.Ordinal);

    private Card Running()
    {
        var rows = (_clients ?? []).Where(client => client.ActiveCount > 0).Select(client => (IComponent)new Compose((ref Html h) => ActivityPage.ClientRow(ref h, client, tag: false))).ToList();
        rows.AddRange(_running.Select(item => (IComponent)new Compose((ref Html h) => ActivityPage.RunningRow(ref h, item, tag: false))));
        return new Card("activity.group.running", rows.Count > 0 ? new RowList([.. rows]) : new Muted("dashboard.nothing_runs")) { Flush = rows.Count > 0 };
    }

    /// <summary>What helps against a failure: nothing, it tries again by itself in a moment (the row leads to the job in the schedule); run it again; check the service that does not answer;
    /// look at the job in the schedule (paused, a queue that works on by itself, or no worker in this process that could be told to run it); look at the task.</summary>
    private enum Way { Soon, RunAgain, Services, Schedule, Activity }

    private WorkerJobV1? JobOf(ActivityItemV1 item) => item.OperationTypeId == OperationType.Job ? _jobs.GetValueOrDefault(item.Title) : null;

    private JobRetry? RetryOf(ActivityItemV1 item) => JobOf(item) is { } job ? JobRetry.Of(job, workers.IsLoaded, _now) : null;

    private Way WayOf(ActivityItemV1 item)
    {
        if (item.ReasonKey == "health_degraded") return Way.Services;
        if (item.OperationTypeId != OperationType.Job) return item.CanRetry ? Way.RunAgain : Way.Activity;
        if (RetryOf(item) is { Soon: true }) return Way.Soon;
        return workers.IsLoaded && JobOf(item) is { IsPaused: false, CanRunNow: true } ? Way.RunAgain : Way.Schedule;
    }

    private static string CauseKey(ActivityItemV1 item) => "activity.reason." + (item.ReasonKey is { Length: > 0 } key ? key : item.IsWaiting ? "waiting" : "failed");

    // a cause without words of its own is not known: then the title names the task and "failed" stands under it
    private static bool IsKnown(ref Html h, ActivityItemV1 item) => item.ReasonKey is { Length: > 0 } && h.Texts.Has(CauseKey(item));

    private static string UnknownKey(ActivityItemV1 item) => item.IsWaiting ? "activity.reason.waiting" : "activity.reason.failed";

    private static void Since(ref Html h, ActivityItemV1[] items) => h.Ago(ActivityPage.At(items.Max(item => item.FinishedAt ?? item.CreatedAt)));

    private ListRow CauseRow(ActivityItemV1[] items, Way way)
    {
        // a row that needs nobody is one link to its job; in every other one each job's name is
        var whole = way == Way.Soon && items.Length == 1;
        var retry = items.Select(item => (Next: JobOf(item)?.NextRunAt ?? DateTime.MaxValue, Retry: RetryOf(item))).Where(x => x.Retry is not null).OrderBy(x => x.Next).Select(x => x.Retry).FirstOrDefault();
        void Names(ref Html w)
        {
            for (var i = 0; i < items.Length; i++)
            {
                if (i > 0) w.Text(", ");
                var linked = !whole && JobOf(items[i]) is not null;
                if (linked) { w.Open(Tag.A); w.Set(Attr.Href, SchedulePage.Address(items[i].Title)); }
                ActivityPage.NameOf(items[i]).Write(ref w);
                if (linked) w.Close(Tag.A);
            }
        }
        var title = new Compose((ref Html w) => { if (IsKnown(ref w, items[0])) w.T(CauseKey(items[0])); else Names(ref w); });
        var line = new Compose((ref Html w) =>
        {
            if (IsKnown(ref w, items[0])) Names(ref w); else w.T(UnknownKey(items[0]));
            w.Text(" · "); Since(ref w, items);
            if (retry is not null) { w.Text(" · "); w.T(retry.Key, ("count", Number(retry.Count))); }
        });
        return new ListRow(new Lead(Ic.Alert, way == Way.Soon ? "warn" : "d"), title, line, [.. Actions(items, way)]) { Href = whole ? SchedulePage.Address(items[0].Title) : null };
    }

    // One row per service that does not answer: its name, what it is, and the page where it is set up. When every service answers again the failure is only history: then the server page.
    private IEnumerable<IComponent> ServiceRows(ActivityItemV1[] items)
    {
        var down = _health!.Services.Where(ServiceHelp.NeedsHelp).ToArray();
        if (down.Length == 0)
            yield return new ListRow(new Lead(Ic.Alert, "d"), new T("dashboard.service.was_down"), new Compose((ref Html w) => Since(ref w, items)), [new LinkButton(ServerPage.Path, "dashboard.look_at_server", ButtonKind.Tonal) { Mini = true }, .. Dismiss(items)]);
        foreach (var service in down)
        {
            var help = ServiceHelp.Of(service, _clients ?? []);
            var line = new Compose((ref Html w) =>
            {
                w.T(help.KindKey);
                if (ServiceHelp.CauseKey(service) is { } cause) { w.Text(" · " + w.Plain(cause).TrimEnd('.')); }
                w.Text(" · "); Since(ref w, items);
            });
            // the failure is one for all of them: it is put aside here only when there is one row for it
            yield return new ListRow(new Lead(Ic.Alert, "d"), new Compose((ref Html w) => w.T("dashboard.service.down", ("name", service.Name ?? service.Key))), line,
                [new LinkButton(help.Href, help.ActionKey, ButtonKind.Tonal) { Mini = true }, .. down.Length == 1 ? Dismiss(items) : []]);
        }
    }

    private static string Ids(ActivityItemV1[] items) => string.Join(',', items.Select(item => Number(item.Id)));

    // the small x that puts the failure aside
    private static IComponent[] Dismiss(ActivityItemV1[] items) =>
        items.All(item => item.CanRetry) ? [new PostButton(Path, "activity.dismiss") { IconName = Ic.X, IconOnly = true, Fields = [("do", "dismiss"), ("ids", Ids(items))] }] : [];

    // The one action that helps, and the x.
    private static IComponent[] Actions(ActivityItemV1[] items, Way way) => way switch
    {
        Way.Soon => [],
        Way.RunAgain => [new PostButton(Path, "dashboard.run_again") { IconName = Ic.Refresh, Kind = ButtonKind.Tonal, Fields = [("do", "run"), ("ids", Ids(items))] }, .. Dismiss(items)],
        Way.Schedule => [new LinkButton(SchedulePage.Address(items[0].Title), "dashboard.look_at_job", ButtonKind.Tonal) { Mini = true }, .. Dismiss(items)],
        _ => [new LinkButton(ActivityPage.Path, "dashboard.look_at_task", ButtonKind.Tonal) { Mini = true }, .. Dismiss(items)],
    };

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var action = form.Get("do");
        if (action is not ("run" or "run_all" or "dismiss")) return PageResult.Fail(Error.Invalid("invalid", "Unknown action."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var open = (await readActivity.ExecuteAsync<PageResult<ActivityItemV1>>(new ReadActivityParametersV1(pageSize: 100, tasksOnly: true), c.Ct)).Items.Where(ActivityPage.NeedsHelp).Where(item => item.CanRetry).ToArray();
        // only ids that need help now: anything else in the form is ignored
        var ids = (form.Get("ids") ?? "").Split(',').ToHashSet(StringComparer.Ordinal);
        var chosen = action == "run_all" ? open : [.. open.Where(item => ids.Contains(Number(item.Id)))];
        if (action == "dismiss")
        {
            foreach (var item in chosen) await dismiss.ExecuteAsync<UpdateResult>(new ActivityOperationParametersV1(item.Id), default, c.Ct);
            return chosen.Length == 0 ? PageResult.Fail(Error.NotFound("task_not_found", "No such task.")) : PageResult.Redirect(Path, "activity.hint.dismissed");
        }

        _jobs = await JobsAsync(c.Ct);
        var again = chosen.Where(item => WayOf(item) == Way.RunAgain).ToArray();
        // never "it runs" when nothing was started
        if (again.Length == 0) return PageResult.Fail(Error.Invalid("invalid", "None of these tasks can run now."));
        foreach (var item in again)
        {
            if (item.OperationTypeId == OperationType.Job) await runJob.ExecuteAsync<UpdateResult>(new JobParametersV1(item.Title), default, c.Ct);
            else await retry.ExecuteAsync<UpdateResult>(new ActivityOperationParametersV1(item.Id), default, c.Ct);
        }

        return PageResult.Redirect(Path, "activity.hint.retried");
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
            boxes.Add(new NumberBox(Ic.Down, active, "dashboard.downloads", DownloadViews.Overview) { ShowIcon = true, Sub = sub });
        }

        if (_streams is { } streams)
        {
            var sub = streams.Streams > 0 ? Number(streams.Transcodes) + " " + h.Plain("dashboard.transcoding") : h.Plain("dashboard.quiet");
            boxes.Add(new NumberBox(Ic.Activity, (int)streams.Streams, "dashboard.streams", ActivityPage.Path) { ShowIcon = true, Sub = sub });
        }

        var known = dashboard.Storage.Where(mount => mount is { TotalBytes: > 0, FreeBytes: not null }).ToArray();
        if (known.Length > 0)
        {
            var total = known.Sum(mount => mount.TotalBytes!.Value);
            var free = known.Sum(mount => mount.FreeBytes!.Value);
            boxes.Add(new NumberBox(Ic.Disk, Fmt.Bytes(ref h, free), "dashboard.storage", StoragePage.Path) { ShowIcon = true, Sub = h.Plain("dashboard.of") + " " + Fmt.Bytes(ref h, total) });
        }

        if (_requestsOn) boxes.Add(new NumberBox(Ic.Inbox, (int)dashboard.OpenRequests, "dashboard.requests", RequestReviewPage.Path) { ShowIcon = true });
        if (health.Services.Count > 0)
        {
            var reachable = health.Services.Count(service => service.HealthStateTypeId == HealthStateType.Available);
            var down = health.Services.Where(service => service.HealthStateTypeId == HealthStateType.Unavailable).ToArray();
            // a service that is down leads to where it is set up
            boxes.Add(new NumberBox(Ic.Link, reachable + " / " + health.Services.Count, "dashboard.services", down.Length == 0 ? ServerPage.Path : ServiceHelp.Of(down[0], _clients ?? []).Href) { ShowIcon = true, Sub = down.Length == 0 ? null : h.Plain("dashboard.down") + ": " + string.Join(", ", down.Select(service => service.Name ?? service.Key)) });
        }

        if (boxes.Count > 0) new NumberStrip("dashboard.tiles", [.. boxes]) { Many = true, Raised = true }.Write(ref h);
    }
}
