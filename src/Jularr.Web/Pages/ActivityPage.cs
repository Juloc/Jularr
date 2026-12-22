using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.Translation.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Service.Admin.Activity.V1;
using Jularr.Backend.Service.Admin.Translation.V1;
using Jularr.Backend.Service.Core;
using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>
/// Activity: what Jularr does now, in three groups. "Needs help" first (failed tasks, or tasks that wait for a person: Retry and Dismiss; hidden when empty), then "Running" (tasks with a live state or progress, the book being translated read-only,
/// and ONE row per download client with its running downloads and speed, linking to <see cref="DownloadViews.Overview"/>), then "Waiting" (queued tasks, with a link to the Schedule). It replaces the old Tasks page in meaning (same grouping).
/// The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>). A plain page: it shows the state at the moment it is opened.
/// </summary>
// four trips: the mapped account, the tasks, the download clients, the translation progress
[Page(Path, DownloadsPage.Permission), Budget(Trips = 4)]
public sealed class ActivityPage(BaseSessionBridge bridge, ReadActivityV1 readActivity, ReadDownloadClientsV1 readClients, ReadBookTranslationProgressV1 readTranslation) : Page
{
    public const string Path = "/activity";
    public const string SchedulePage = SystemViews.Schedule;
    private const string BookPage = "/Admin/Works/";
    private const int TaskSize = 100;

    private IReadOnlyList<ActivityItemV1> _tasks = [];
    private IReadOnlyList<DownloadClientV1> _clients = [];
    private BookTranslationProgressV1? _translation;

    private enum Group { Help, Running, Queued }

    // A failed task or one that waits for a person needs help; the rest runs or waits its turn (the grouping of the old Tasks page).
    private static Group GroupOf(ActivityItemV1 item) => item.OperationStatusTypeId == OperationStatusType.Failed || item.IsWaiting ? Group.Help
        : item.OperationStatusTypeId == OperationStatusType.Running ? Group.Running
        : Group.Queued;

    /// <summary>Whether the task needs help (failed, or waits for a person): the rows of "Needs help" here and on the admin dashboard.</summary>
    internal static bool NeedsHelp(ActivityItemV1 item) => GroupOf(item) == Group.Help;

    internal static bool IsRunning(ActivityItemV1 item) => GroupOf(item) == Group.Running;

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _tasks = (await readActivity.ExecuteAsync<PageResult<ActivityItemV1>>(new ReadActivityParametersV1(pageSize: TaskSize, tasksOnly: true), c.Ct)).Items;
        _clients = [.. await readClients.ExecuteAsync<BaseDataList<DownloadClientV1>>(new ReadDownloadClientsParametersV1(), c.Ct)];
        try { _translation = await readTranslation.ExecuteAsync<BookTranslationProgressV1>(cancellationToken: c.Ct); }
        catch (System.Security.SecurityException) { /* the Translation module is off: nothing is translated */ }
    }

    public override void Define(PageBody page)
    {
        page.Title("activity.title");
        var help = _tasks.Where(item => GroupOf(item) == Group.Help).Select(item => (IComponent)new Compose((ref Html h) => HelpRow(ref h, item))).ToArray();
        var running = new List<IComponent>();
        running.AddRange(_tasks.Where(item => GroupOf(item) == Group.Running).Select(item => (IComponent)new Compose((ref Html h) => RunningRow(ref h, item))));
        if (TranslationRow() is { } book) running.Add(book);
        running.AddRange(_clients.Where(client => client.ActiveCount > 0).Select(client => (IComponent)new Compose((ref Html h) => ClientRow(ref h, client))));
        var queued = _tasks.Where(item => GroupOf(item) == Group.Queued).Select(item => (IComponent)new Compose((ref Html h) => QueuedRow(ref h, item))).ToArray();

        if (help.Length == 0 && running.Count == 0 && queued.Length == 0) { page.Add(new EmptyState(Ic.Check, "activity.empty", "activity.empty_text")); return; }
        if (help.Length > 0) page.Add(new Card("activity.group.help", new RowList(help)) { Flush = true });
        if (running.Count > 0) page.Add(new Card("activity.group.running", new RowList(running)) { Flush = true });
        if (queued.Length > 0) page.Add(new Card("activity.group.queued", new LinkButton(SchedulePage, "activity.schedule", ButtonKind.Quiet), new RowList(queued)) { Flush = true });
        if (_tasks.Count == TaskSize) page.Add(new Muted("activity.limit"));
    }

    // ---- the rows ----

    private static string IconOf(ActivityItemV1 item) => item.OperationTypeId switch
    {
        OperationType.LibraryScan => Ic.Search,
        OperationType.Backup => Ic.Shield,
        OperationType.AcquisitionSearch => Ic.Search,
        OperationType.MediaImport => Ic.List,
        OperationType.TranscodeBenchmark => Ic.Cpu,
        _ => Ic.Activity,
    };

    // A scan or search names what it works on; a background job's title is its key and its readable name a text of its own (activity.job.*);
    // a job without such a text (a new job) shows its key instead of failing the page.
    internal static IComponent NameOf(ActivityItemV1 item) => item.OperationTypeId == OperationType.Job && item.Title.Length > 0
        ? new Compose((ref Html h) => { var key = "activity.job." + item.Title.ToLowerInvariant(); if (h.Texts.Has(key)) h.T(key); else h.Text(item.Title); })
        : item.Title.Length > 0 ? new Text(item.Title) : new T("activity.type." + item.OperationTypeId.ToString().ToLowerInvariant());

    private static IComponent KindOf(ActivityItemV1 item) => new T("activity.type." + item.OperationTypeId.ToString().ToLowerInvariant());

    internal static DateTimeOffset At(DateTime time) => new(DateTime.SpecifyKind(time, DateTimeKind.Utc));

    internal static void HelpRow(ref Html h, ActivityItemV1 item)
    {
        var reason = item.ReasonKey is { Length: > 0 } key && h.Texts.Has("activity.reason." + key) ? "activity.reason." + key : item.OperationStatusTypeId == OperationStatusType.Failed ? "activity.reason.failed" : "activity.reason.waiting";
        var line = new Compose((ref Html w) => { w.T(reason); w.Text(" · "); w.Ago(At(item.FinishedAt ?? item.CreatedAt)); });
        new ListRow(new Lead(Ic.Alert, "danger"), NameOf(item), line, new Compose((ref Html w) => Actions(ref w, item))) { Danger = item.OperationStatusTypeId == OperationStatusType.Failed }.Write(ref h);
    }

    // Retry runs a failed scan, backup, import or search again (a background job is run from the Schedule); Dismiss puts a failure aside once seen.
    private static void Actions(ref Html h, ActivityItemV1 item)
    {
        // one ⋮ per row, never loose buttons in a list row (the owner's rule for all apps, ENTSCHEIDUNGEN 21.12.)
        if (!item.CanRetry) return;
        var id = Number(item.Id);
        var entries = new List<MenuItem>();
        if (item.OperationTypeId != OperationType.Job) entries.Add(MenuItem.Post("activity.retry", ActivityRetryPage.Start + id, Ic.Refresh, false));
        entries.Add(MenuItem.Post("activity.dismiss", ActivityDismissPage.Start + id, Ic.X, false));
        new Menu("table.row_menu", [.. entries]).Write(ref h);
    }

    /// <param name="tag">False where the card already says that it runs.</param>
    internal static void RunningRow(ref Html h, ActivityItemV1 item, bool tag = true)
    {
        var meter = item.ProgressPercent is { } percent ? new Meter(Math.Clamp(percent, 0, 100), 100) : null;
        new ListRow(new Lead(IconOf(item), "accent"), NameOf(item), item.Title.Length > 0 ? KindOf(item) : null, RunningTag(tag)) { Extra = meter is null ? null : [meter] }.Write(ref h);
    }

    private static IComponent[] RunningTag(bool tag) => tag ? [new StateChip("activity.state.running")] : [];

    private static void QueuedRow(ref Html h, ActivityItemV1 item) =>
        new ListRow(new Lead(IconOf(item), null), NameOf(item), new Compose((ref Html w) => { KindOf(item).Write(ref w); w.Text(" · "); w.Ago(At(item.CreatedAt)); }), new StateChip("activity.state.queued")).Write(ref h);

    // The book the translation job works on now, read-only: its title leads to the book, the line says where in it the job is.
    private ListRow? TranslationRow()
    {
        if (_translation is not { Current: { } current } progress) return null;
        var book = progress.Books.FirstOrDefault(entry => entry.Title == current.Title && entry.Volume == current.Volume);
        var line = new Compose((ref Html w) => w.T("activity.translation.where", ("section", Number(current.Section)), ("language", current.Language)));
        return new ListRow(new Lead(Ic.Globe, "accent"), new Text(current.Title), line, new StateChip("activity.state.running")) { Href = book is null ? null : BookPage + Number(book.WorkId) };
    }

    // ONE row per download client with running downloads, never one per download: the whole row leads to Downloads.
    internal static void ClientRow(ref Html h, DownloadClientV1 client, bool tag = true)
    {
        var line = new Compose((ref Html w) => w.T("activity.client.line", ("count", Number(client.ActiveCount)), ("speed", Fmt.Rate(ref w, client.BytesPerSecond))));
        new ListRow(new Lead(Ic.Down, "accent"), new Compose((ref Html w) => w.Text(ClientName(ref w, client))), line, RunningTag(tag)) { Href = DownloadViews.Overview }.Write(ref h);
    }
}

/// <summary>The post door of Retry: the failed task runs again (a scan, backup, import or search is queued again), then back to <see cref="ActivityPage"/>.</summary>
[Page(Start + "{id}", DownloadsPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class ActivityRetryPage(BaseSessionBridge bridge, RetryActivityV1 retry) : Page
{
    public const string Start = "/activity/retry/";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("task_not_found", "No such task."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        await retry.ExecuteAsync<UpdateResult>(new ActivityOperationParametersV1(id), default, c.Ct);
        return PageResult.Redirect(ActivityPage.Path, "activity.hint.retried");
    }

    public override void Define(PageBody page) { }
}

/// <summary>The post door of Dismiss: a failure is put aside once seen, then back to <see cref="ActivityPage"/>.</summary>
[Page(Start + "{id}", DownloadsPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class ActivityDismissPage(BaseSessionBridge bridge, DismissActivityV1 dismiss) : Page
{
    public const string Start = "/activity/dismiss/";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("task_not_found", "No such task."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        await dismiss.ExecuteAsync<UpdateResult>(new ActivityOperationParametersV1(id), default, c.Ct);
        return PageResult.Redirect(ActivityPage.Path, "activity.hint.dismissed");
    }

    public override void Define(PageBody page) { }
}
