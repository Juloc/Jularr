using System.Globalization;
using Base.Core;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Worker.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Worker;
using Jularr.Backend.Service.Admin.Worker.V1;
using Jularr.Backend.Service.Core;
using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>
/// Schedule: every background job with a plain name and a line of what it does, how often it runs (the interval links to the page where it is set), when it ran last and runs next, and its state (the chief's choice of 2026-12-20 in
/// docs/plans/admin-pages.md). Per job ONE pause control on the row and "Run now"; "Pause all" (or "Resume all") is the page's action. The history of finished tasks is not here (Activity and Logs have it).
/// Everything posts to this page (<c>do</c> = pause, resume, run, pause_all, resume_all, and <c>key</c> for a job) and goes back to it. The data and the changes come from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
// two trips to show the page; "pause all" changes each job with a trip of its own (about forty)
[Page(Path, DownloadsPage.Permission, MaxBody = 1024), Budget(Trips = 50)]
public sealed class SchedulePage(BaseSessionBridge bridge, ReadWorkerJobsV1 read, PauseWorkerJobV1 pause, RunWorkerJobV1 run) : Page
{
    public const string Path = SystemViews.Schedule;

    /// <summary>The address of one job's row.</summary>
    internal static string Address(string key) => Path + "#" + Anchor(key);

    private static string Anchor(string key) => "job-" + key.ToLowerInvariant();

    private IReadOnlyList<WorkerJobV1> _jobs = [];

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _jobs = await ReadAsync(c.Ct);
    }

    private async Task<IReadOnlyList<WorkerJobV1>> ReadAsync(CancellationToken ct) => [.. await read.ExecuteAsync<BaseDataList<WorkerJobV1>>(new ReadWorkerJobsParametersV1(), ct)];

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var action = form.Get("do");
        if (action is not ("pause" or "resume" or "run" or "pause_all" or "resume_all")) return PageResult.Fail(Error.Invalid("invalid", "Unknown action."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var jobs = await ReadAsync(c.Ct);

        if (action is "pause_all" or "resume_all")
        {
            var paused = action == "pause_all";
            foreach (var job in jobs.Where(job => job.IsPaused != paused)) await pause.ExecuteAsync<UpdateResult>(new JobParametersV1(job.Key), new PauseWorkerJobDataV1(paused), c.Ct);
            return PageResult.Redirect(Path, paused ? "schedule.hint.paused_all" : "schedule.hint.resumed_all");
        }

        // a key that is no job is refused before anything changes
        var chosen = jobs.FirstOrDefault(job => job.Key == form.Get("key"));
        if (chosen is null) return PageResult.Fail(Error.NotFound("job_not_found", "No such job."));
        if (action == "run")
        {
            if (!chosen.CanRunNow || chosen.IsPaused || chosen.WorkerJobStateTypeId == WorkerJobStateType.Running) return PageResult.Fail(Error.Invalid("invalid", "This job cannot run now."));
            await run.ExecuteAsync<UpdateResult>(new JobParametersV1(chosen.Key), default, c.Ct);
            return PageResult.Redirect(Path, "schedule.hint.run");
        }

        var pausing = action == "pause";
        await pause.ExecuteAsync<UpdateResult>(new JobParametersV1(chosen.Key), new PauseWorkerJobDataV1(pausing), c.Ct);
        return PageResult.Redirect(Path, pausing ? "schedule.hint.paused" : "schedule.hint.resumed");
    }

    public override void Define(PageBody page)
    {
        page.Title("schedule.title");
        page.Add(SystemViews.MaintenanceTabs(Path));
        if (_jobs.Count > 0)
        {
            var allPaused = _jobs.All(job => job.IsPaused);
            page.Action(new PostButton(Path, allPaused ? "schedule.resume_all" : "schedule.pause_all")
            {
                Kind = allPaused ? ButtonKind.Primary : ButtonKind.Quiet, Mini = false, IconName = allPaused ? Ic.Right : Ic.Pause, Fields = [("do", allPaused ? "resume_all" : "pause_all")],
            });
        }

        page.Add(new Card(null, new RowList(_jobs.Select(job => (IComponent)Row(job)))) { Flush = true });
    }

    private ListRow Row(WorkerJobV1 job)
    {
        // a job that is part of another (the provider sync of one server) shares that job's interval
        var interval = job.ParentKey is { } parent ? _jobs.FirstOrDefault(other => other.Key == parent)?.IntervalSeconds : job.IntervalSeconds;
        var facts = new Compose((ref Html h) =>
        {
            Cadence(ref h, interval, job.ParentKey ?? job.Key);
            h.Text(" · ");
            h.T("schedule.last"); h.Text(" ");
            if (job.LastFinishedAt is { } last) h.Ago(Stamp(last)); else h.Text("–");
            h.Text(" · ");
            h.T("schedule.next"); h.Text(" ");
            if (job.NextRunAt is { } next) h.Ago(Stamp(next)); else h.Text("–");
            if (job.LastErrorKey is { } error) { h.Text(" · "); h.T(ErrorWords.Key(h.Texts, error) ?? "logs.error.unknown"); }
        });
        // the row's place in the address (Address): the dashboard leads to one job
        var name = new El(Tag.Span, new T("activity.job." + job.Key.ToLowerInvariant())).Set(Attr.Id, Anchor(job.Key));
        var about = new T("schedule.about." + job.Key.ToLowerInvariant());

        // pause is ONE control per row (resume when paused); base has no switch for a row of a list yet, so it is a text button
        var pausing = new PostButton(Path, job.IsPaused ? "schedule.resume" : "schedule.pause") { IconName = job.IsPaused ? Ic.Right : Ic.Pause, Fields = [("do", job.IsPaused ? "resume" : "pause"), ("key", job.Key)] };
        // a job that never ran has no state to tell: the line says "last –"
        List<IComponent> end = job.WorkerJobStateTypeId == WorkerJobStateType.Pending ? [pausing] : [StateOf(job), pausing];
        if (job.CanRunNow && !job.IsPaused && job.WorkerJobStateTypeId != WorkerJobStateType.Running)
        {
            end.Add(new PostButton(Path, "schedule.run") { IconName = Ic.Refresh, Fields = [("do", "run"), ("key", job.Key)] });
        }

        return new ListRow(new Lead(Ic.Clock, job.WorkerJobStateTypeId == WorkerJobStateType.Failed ? "d" : null), name, about, new El(Tag.Div, [.. end]).Class("row-end")) { Danger = job.WorkerJobStateTypeId == WorkerJobStateType.Failed, Extra = [facts] };
    }

    private static StateChip StateOf(WorkerJobV1 job) => job.WorkerJobStateTypeId switch
    {
        WorkerJobStateType.Idle => new("schedule.state.idle", "ok"),
        WorkerJobStateType.Running => new("schedule.state.running"),
        WorkerJobStateType.WaitingForUse => new("schedule.state.waiting"),
        WorkerJobStateType.Paused => new("schedule.state.paused", "paused"),
        WorkerJobStateType.Failed => new("schedule.state.failed", "fail"),
        _ => new("schedule.state.off", "paused"),
    };

    // How often the job looks: on demand (none), off (0) or every so often; where an Owner's setting decides, the words link to the page that sets it.
    private static void Cadence(ref Html h, int? seconds, string key)
    {
        var href = SetAt(key);
        if (href is not null) { h.Open(Tag.A); h.Set(Attr.Href, href); }
        switch (seconds)
        {
            case null: h.T("schedule.continuous"); break;
            case 0: h.T("schedule.off"); break;
            case >= 3600: h.T("schedule.every_hours", ("count", Number(seconds.Value / 3600))); break;
            case >= 60: h.T("schedule.every_minutes", ("count", Number(seconds.Value / 60))); break;
            default: h.T("schedule.every_seconds", ("count", Number(seconds.Value))); break;
        }

        if (href is not null) h.Close(Tag.A);
    }

    // Where the interval of a job is set: the backup's on Backup (a page of base's Maintenance row), the media server and wanted search intervals on the old host's Instance page
    // (the old host's Instance page, which still has them; the new one does not) until they move to Media servers and Wanted; every other job has a fixed interval and no link.
    private static string? SetAt(string key) => key switch
    {
        "backup" => SystemViews.Backup,
        "providerSync" or "wantedSearch" => "/Admin/Instance",
        _ => null,
    };

    // the backend's times are UTC
    private static DateTimeOffset Stamp(DateTime at) => new(DateTime.SpecifyKind(at, DateTimeKind.Utc));
}
