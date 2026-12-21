using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Admin.Browser.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Service.Admin.Browser.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// Sources, third tab "Browser" (<c>/admin/sources/browser</c>): the remote Chrome that some sources need. A state card on top (installed, running, version, space) with Start, Stop, Repair and Update as post buttons (<see cref="BrowserActionPage"/>, only those the
/// browser offers now); below, the sources that use the browser, each with a switch and a Test, in ONE form with one save (the test posts the same form and shows its result on the row, the switches stay as typed); the browser's event log folded at the bottom, read-only.
/// The data comes from <see cref="ReadBrowserStatusV1"/> and the acquisition services as the mapped account. Not here: the requests table and the free action form of the old page, installing the browser, the manual view.
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 2048), Budget(Trips = 5)]
public sealed class BrowserPage(BaseSessionBridge bridge, ReadBrowserStatusV1 status, ReadAcquisitionConnectionsV1 read, UpdateAcquisitionConnectionV1 update, TestAcquisitionConnectionV1 test) : Page
{
    public const string Path = SourceViews.Browser;
    private const string FormId = "browser-sources";

    private BrowserStatusV1? _status;
    private IReadOnlyList<AcquisitionConnectionDetailsV1> _sources = [];
    // the result of the Test that was just pressed (this page object lives for one request)
    private (long Id, bool Ok, string? Key)? _tested;

    private async Task<IReadOnlyList<AcquisitionConnectionDetailsV1>> ReadSourcesAsync(CancellationToken ct) =>
        [.. (await read.ExecuteAsync<PageResult<AcquisitionConnectionDetailsV1>>(new ReadAcquisitionConnectionsParametersV1(1, 100, AcquisitionConnectionRole.Search), ct)).Items
            .Where(x => x.AcquisitionConnectionTypeId == AcquisitionConnectionType.AnnasArchive)];

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            _status = await status.ExecuteAsync<BrowserStatusV1>(new BrowserParametersV1(), c.Ct);
            _sources = await ReadSourcesAsync(c.Ct);
        }
        catch (SecurityException) { /* the Acquisition module or the right is off: the page says so */ }
    }

    // One save for the switches; a Test (the button's own name and value) checks one source and shows the form again, nothing saved.
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        IReadOnlyList<AcquisitionConnectionDetailsV1> sources;
        try { sources = await ReadSourcesAsync(c.Ct); }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden()); }

        if (form.Get("test") is { Length: > 0 } testId)
        {
            if (!long.TryParse(testId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || sources.All(x => x.Id != id)) return PageResult.Fail(Error.NotFound("source_not_found", "No such source."));
            var result = await test.ExecuteAsync<AcquisitionConnectionTestV1>(new AcquisitionConnectionParametersV1(id), default(NoData), c.Ct);
            _tested = (id, result.IsAvailable, result.ErrorKey);
            return PageResult.Again(new Error(ErrorKind.Invalid, "tested", "The source was tested."));
        }

        foreach (var item in sources)
        {
            var on = form.Get("use-" + item.Id.ToString(CultureInfo.InvariantCulture)) == "1";
            if (on == item.IsEnabled) continue;
            await update.ExecuteAsync<UpdateResult>(new AcquisitionConnectionParametersV1(item.Id), new SaveAcquisitionConnectionDataV1(item.Name, item.AcquisitionConnectionTypeId, item.BaseUrl, null,
                on, item.Priority, item.Categories, item.DownloadCategory, item.RemotePath, item.LocalPath, item.Username, item.MaxConnections, null,
                item.MediaTypeIds, item.SearchesAutomatically, item.QueryLimit, item.GrabLimit, item.Host, item.Port, item.UseSsl, item.DownloadStorageMountId,
                item.RemovesCompleted, item.IncompleteRemotePath, item.IncompleteLocalPath, item.RemovesFailed, item.ReadsFeed, item.SearchesInteractively, item.SearchIntervalHours), c.Ct);
        }

        return PageResult.Redirect(Path, "browser.hint.saved");
    }

    // a browser that Jularr installed itself (no remote address, not a Chrome of the host): the only one Repair and Update may touch
    private static bool Managed(BrowserStatusV1 s) => string.IsNullOrWhiteSpace(s.RemoteAddress) && (s.Path is null || s.Path.Contains("/managed/current/", StringComparison.Ordinal));

    public override void Define(PageBody page)
    {
        page.Title("browser.title");
        page.Add(SourceViews.Tabs(Path));
        if (_status is not { } s) { page.Add(new Muted("browser.unavailable")); return; }

        var actions = new List<IComponent>();
        if (s.IsRunning) actions.Add(new PostButton(BrowserActionPage.Address("stop"), "browser.stop") { Mini = false, IconName = Ic.Pause });
        else if (s.IsAvailable) actions.Add(new PostButton(BrowserActionPage.Address("start"), "browser.start") { Mini = false, Kind = ButtonKind.Primary });
        if (Managed(s) && s.InstallationState is "installed" or "failed")
        {
            actions.Add(new PostButton(BrowserActionPage.Address("repair"), "browser.repair") { Mini = false, IconName = Ic.Refresh });
            actions.Add(new PostButton(BrowserActionPage.Address("update"), "browser.update") { Mini = false, IconName = Ic.Down });
        }

        var chip = s.IsRunning ? new StateChip("browser.running", "ok") : new StateChip(s.IsAvailable ? "browser.stopped" : "browser.not_installed", "paused");
        var facts = new List<(string, IComponent)>
        {
            ("browser.f.state", chip),
            ("browser.f.installed", Words(s.IsAvailable ? "browser.yes" : "browser.no")),
            ("browser.f.running", Words(s.IsRunning ? "browser.yes" : "browser.no")),
        };
        if ((s.InstalledVersion ?? s.Version) is { Length: > 0 } version) facts.Add(("browser.f.version", new Compose((ref Html h) => h.Text(version))));
        if (s.ManagedSizeBytes > 0) facts.Add(("browser.f.space", new Compose((ref Html h) => h.Text(Fmt.Bytes(ref h, s.ManagedSizeBytes)))));
        if (s.InstallationError is { Length: > 0 } installError) facts.Add(("browser.f.error", new Compose((ref Html h) => h.Text(installError))));
        var card = new List<IComponent> { new Facts([.. facts]) };
        if (actions.Count > 0) card.Add(new Compose((ref Html h) => { foreach (var a in actions) a.Write(ref h); }));
        page.Add(new Card("browser.state", [.. card]));

        page.Add(new Card("browser.sources", SourcesPart()));

        var lines = s.Events.Items.OrderByDescending(x => x.At).Select(x => new LogLine(
            x.Kind.Contains("fail", StringComparison.OrdinalIgnoreCase) || x.Kind.Contains("error", StringComparison.OrdinalIgnoreCase) || x.Kind.Contains("refus", StringComparison.OrdinalIgnoreCase) ? "warn" : "info",
            x.Message, x.At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))).ToArray();
        page.Add(new FoldCard("browser.events", lines.Length == 0 ? new Muted("browser.events_none") : new LogView("browser.events", lines)));
    }

    private static Compose Words(string key) => new((ref Html h) => h.T(key));

    private IComponent SourcesPart()
    {
        if (_sources.Count == 0) return new Muted("browser.no_sources");
        var rows = _sources.Select(item =>
        {
            var name = item.BaseUrl is { Length: > 0 } address && Uri.TryCreate(address, UriKind.Absolute, out var uri) ? uri.Host : item.Name;
            var end = new List<IComponent>();
            if (_tested is { } t && t.Id == item.Id)
                end.Add(t.Ok ? new StateChip("browser.test_ok", "ok") : StateChip.OfText(t.Key ?? "-", "fail"));
            end.Add(new FormSwitch("use-" + item.Id.ToString(CultureInfo.InvariantCulture), "browser.use", Form, item.IsEnabled));
            end.Add(new Button("browser.test", ButtonKind.Quiet) { Name = "test", Value = item.Id.ToString(CultureInfo.InvariantCulture) });
            return (IComponent)new ListRow(new Lead(Ic.Globe, null), new Compose((ref Html h) => h.Text(item.Name)), new Compose((ref Html h) => h.Text(name)), [.. end]);
        }).ToArray();
        return new Form(Path, new RowList(rows), new ActionBar(null, null, new Button("common.save", ButtonKind.Primary)) { Pill = true, ShowOnChangeOf = FormId }) { Id = FormId };
    }
}

/// <summary>
/// The post door of the state card (<c>/admin/sources/browser/{action}</c>, post only): Start, Stop, Repair or Update, the fixed names of the old page's action; any other name is refused and nothing is run. Back to <see cref="BrowserPage"/> with a hint.
/// Repair and Update only work for a browser Jularr installed itself: the service refuses the others and the hint says so.
/// </summary>
[Page(Start + "{action}", DownloadsPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class BrowserActionPage(BaseSessionBridge bridge, RunBrowserActionV1 run) : Page
{
    public const string Start = BrowserPage.Path + "/";

    internal static string Address(string action) => Start + action;

    private static readonly string[] Actions = ["start", "stop", "repair", "update"];

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var action = c.Route("action");
        if (action is null || Array.IndexOf(Actions, action) < 0) return PageResult.Fail(Error.NotFound("action_not_found", "No such action."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await run.ExecuteAsync<BrowserStatusV1>(new BrowserParametersV1(), new RunBrowserActionDataV1(action), c.Ct); }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden()); }
        catch (DataValidationException) { return PageResult.Redirect(BrowserPage.Path, "browser.hint.not_allowed"); }
        return PageResult.Redirect(BrowserPage.Path, "browser.hint." + action);
    }

    public override void Define(PageBody page) { }
}
