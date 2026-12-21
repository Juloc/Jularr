using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Request.V1;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Request.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Service.Admin.Request.V1;
using Jularr.Backend.Service.Core;
using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>
/// "My requests" (stage 2, read-only): the requests of the signed-in person, as tabs Open / Available / All (<c>?list=</c>) and one row per request: the cover (this host's own address only, else the first letter), the title, "kind · asked ... ago" and a tag with its state.
/// Every signed-in role may open it (<see cref="Permissions.Session"/>); the backend checks <c>profile.requests.read</c> itself for the mapped account, and a person with no mapped Jularr account gets the same "no account" answer as the work page.
/// The title leads to the work page only for a person that page allows (the base administrator). There is no progress figure in a request's data, so no meter. Data: <see cref="ReadRequestsV1"/> inside <see cref="BaseSessionBridge"/>.
/// </summary>
// the account, and one read per filter (Open is two: waiting for approval, and being fetched)
[Budget(Calls = 3, Trips = 8)]
[Page(Path, Permissions.Session)]
public sealed class RequestsPage(BaseSessionBridge bridge, ReadRequestsV1 read) : Page
{
    public const string Path = "/requests";
    public const int PageSize = 25;

    private string _list = "open";
    private int _number = 1;
    private bool _more, _canOpen;
    private IReadOnlyList<RequestDetailsV1> _items = [];

    /// <summary>The list a <c>?list=</c> value names: "open", "done" or "all"; anything else is "open".</summary>
    public static string ListOf(string? value) => value is "done" or "all" ? value : "open";

    /// <summary>The filters of the service a list reads: Open is waiting for approval plus being fetched, Available is what is there, All is everything.</summary>
    public static RequestListFilterType[] Filters(string? list) => ListOf(list) switch
    {
        "done" => [RequestListFilterType.Available],
        "all" => [RequestListFilterType.All],
        _ => [RequestListFilterType.Awaiting, RequestListFilterType.Active],
    };

    public override async ValueTask Load(PageContext c)
    {
        _list = ListOf(c.Query("list"));
        var number = c.QueryInt("page") ?? 1;
        _number = number is >= 1 and <= 10000 ? number : 1;
        _canOpen = c.Allows(WorkPage.Permission);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        // each filter is paged on its own, so a request shows on exactly one page; the rows of one page are put in order of their date
        var rows = new List<RequestDetailsV1>();
        try
        {
            foreach (var filter in Filters(_list))
            {
                var result = await read.ExecuteAsync<Jularr.Backend.Data.PageResult<RequestDetailsV1>>(new ReadRequestsParametersV1(_number, PageSize, filter), c.Ct);
                rows.AddRange(result.Items);
                _more |= result.Items.Count == PageSize;
            }
        }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); return; }
        _items = [.. rows.OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id)];
    }

    public override void Define(PageBody page)
    {
        page.Title("requests.title");
        page.Place(Path);
        page.Add(new Tabs("requests.tabs",
            new NavLink(Path + "?list=open", "requests.tab.open", _list == "open"),
            new NavLink(Path + "?list=done", "requests.tab.done", _list == "done"),
            new NavLink(Path + "?list=all", "requests.tab.all", _list == "all")));
        if (_items.Count == 0) { page.Add(new EmptyState(Ic.Inbox, "requests.empty", "requests.empty_text", "/discover", "requests.discover", Ic.Search)); return; }
        page.Add(new RowList(_items.Select(Row)));
        page.Add(new Pager(_more ? Path + "?list=" + _list + "&page=" + (_number + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : null));
    }

    private IComponent Row(RequestDetailsV1 request)
    {
        // a cover is shown only from this host's own address (the page's images are 'self' only)
        var cover = new Avatar(request.CanonicalTitle) { Square = true, Image = request.PosterUrl is { } url && url.StartsWith("/api/v1/covers/", StringComparison.Ordinal) ? url : null };
        var line = new Compose((ref Html h) =>
        {
            h.T(WorkPage.KindKey(request.MediaTypeId)); h.Text(" · "); h.T("requests.asked"); h.Text(" ");
            h.Ago(new DateTimeOffset(DateTime.SpecifyKind(request.CreatedAt, DateTimeKind.Utc)));
        });
        return new ListRow(cover, new Text(request.CanonicalTitle), line, Status(request.AcquisitionRequestStatusTypeId))
        {
            Href = _canOpen ? WorkPage.Path + request.WorkId.ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
        };
    }

    private static Badge Status(AcquisitionRequestStatusType status) => status switch
    {
        AcquisitionRequestStatusType.Open => Badge.Wait("requests.status.open"),
        AcquisitionRequestStatusType.Approved => Badge.Info("requests.status.approved"),
        AcquisitionRequestStatusType.Searching => Badge.Info("requests.status.searching"),
        AcquisitionRequestStatusType.Downloading => Badge.Info("requests.status.downloading"),
        AcquisitionRequestStatusType.Importing => Badge.Info("requests.status.importing"),
        AcquisitionRequestStatusType.Completed => Badge.Ok("requests.status.completed"),
        AcquisitionRequestStatusType.Failed => Badge.Fail("requests.status.failed"),
        AcquisitionRequestStatusType.Rejected => Badge.No("requests.status.rejected"),
        _ => Badge.No("requests.status.cancelled"),
    };
/// Requests: the queue of what people asked for, by state (Open first and the default, then Approved, Running, Done, Rejected, each with its count) as filter chips in a row of their own. Per request: its title (a link to the work page), the kind, the language asked for,
/// who asked and when; an open one has Approve and Reject on its row (Reject asks first, <see cref="RequestRejectPage"/>). 25 per page. The data comes from the backend's services (no SQL here), called as the account the base admin maps to
/// (<see cref="BaseSessionBridge"/>). The list has no cover, no season or volumes and no person id of the requester yet (the backend's row carries only the name), so the row shows the name as plain text.
/// </summary>
// three trips: the mapped account, the counts, the page of requests
[Page(Path, DownloadsPage.Permission), Budget(Trips = 3)]
public sealed class RequestsPage(BaseSessionBridge bridge, ReadRequestsV1 readRequests, ReadRequestsSummaryV1 readSummary) : Page
{
    public const string Path = "/requests";
    public const string WorkPage = "/works/";
    private const int PageSize = 25;

    // the filters in their order: the key in the address and in the texts, and the tab of the service
    private static readonly (string Key, RequestTabType Tab)[] States =
    [
        ("open", RequestTabType.Open), ("approved", RequestTabType.Approved), ("running", RequestTabType.InProgress), ("done", RequestTabType.Done), ("rejected", RequestTabType.Rejected),
    ];

    private IReadOnlyList<RequestDetailsV1> _items = [];
    private RequestsSummaryV1? _summary;
    private string _state = "open", _here = Path;
    private int _number = 1;
    private bool _off;

    /// <summary>The address of a filter and page: Open on page 1 is the bare address.</summary>
    public static string Address(string state, int page)
    {
        var query = string.Join('&', new[] { state == "open" ? null : "state=" + state, page > 1 ? "page=" + page : null }.OfType<string>());
        return query.Length == 0 ? Path : Path + "?" + query;
    }

    public override async ValueTask Load(PageContext c)
    {
        _state = States.Any(x => x.Key == c.Query("state")) ? c.Query("state")! : "open";
        _number = Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000);
        _here = c.Here;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            _summary = await readSummary.ExecuteAsync<RequestsSummaryV1>(new ReadRequestsSummaryParametersV1(), c.Ct);
            _items = (await readRequests.ExecuteAsync<PageResult<RequestDetailsV1>>(new ReadRequestsParametersV1(_number, PageSize, States.First(x => x.Key == _state).Tab), c.Ct)).Items;
        }
        catch (System.Security.SecurityException) { _off = true; /* the Requests module is off */ }
    }

    private int CountOf(string key) => _summary is not { } s ? 0 : key switch
    {
        "open" => s.OpenCount, "approved" => s.ApprovedCount, "running" => s.InProgressCount, "done" => s.DoneCount, _ => s.RejectedCount,
    };

    public override void Define(PageBody page)
    {
        page.Title("requests.title");
        if (_off) { page.Add(new EmptyState(Ic.Inbox, "requests.off", "requests.off_text")); return; }
        page.Add(new FilterChips("requests.filters", [.. States.Select(x => new CountChip(Address(x.Key, 1), "requests.filter." + x.Key, CountOf(x.Key), x.Key == _state))]));
        if (_items.Count == 0) { page.Add(new EmptyState(Ic.Inbox, "requests.empty." + _state, "requests.empty_text")); return; }
        var here = _here;
        var rows = _items.Select(item => (IComponent)new Compose((ref Html h) => Row(ref h, item, here))).ToArray();
        page.Add(new Card(null, new RowList(rows)) { Flush = true });
        page.Add(new Pager(_items.Count == PageSize ? Address(_state, _number + 1) : null));
    }

    // ---- a row ----

    private static void Row(ref Html h, RequestDetailsV1 item, string here)
    {
        var title = new Compose((ref Html w) => { w.Open(Tag.A); w.Set(Attr.Href, WorkPage + Number(item.WorkId)); w.Text(item.CanonicalTitle); w.Close(Tag.A); });
        var line = new Compose((ref Html w) =>
        {
            var kind = "requests.type." + item.MediaTypeId.ToString().ToLowerInvariant();
            if (w.Texts.Has(kind)) w.T(kind); else w.Text(item.MediaTypeId.ToString());
            w.Text(" · "); w.Text(item.RequestedLanguage);
            w.Text(" · "); w.T("requests.by", ("name", item.RequesterName));
            w.Text(" · "); w.Ago(new DateTimeOffset(DateTime.SpecifyKind(item.CreatedAt, DateTimeKind.Utc)));
        });
        IComponent end = item.AcquisitionRequestStatusTypeId == AcquisitionRequestStatusType.Open
            ? new Compose((ref Html w) => Actions(ref w, item, here))
            : new StateChip("requests.state." + item.AcquisitionRequestStatusTypeId.ToString().ToLowerInvariant(), ToneOf(item.AcquisitionRequestStatusTypeId));
        new ListRow(null, title, line, end).Write(ref h);
    }

    private static string ToneOf(AcquisitionRequestStatusType status) => status switch
    {
        AcquisitionRequestStatusType.Completed => "ok",
        AcquisitionRequestStatusType.Rejected or AcquisitionRequestStatusType.Failed or AcquisitionRequestStatusType.Cancelled => "fail",
        _ => "wait",
    };

    // Approve is a post with the token and the version the person saw (a request decided meanwhile is refused by the service); Reject leads to the question first.
    private static void Actions(ref Html h, RequestDetailsV1 item, string here)
    {
        var id = Number(item.Id);
        var version = Number(item.Version);
        new PostButton(RequestApprovePage.Start + id, "requests.approve") { Kind = ButtonKind.Primary, IconName = Ic.Check, Fields = [("version", version), ("next", here)] }.Write(ref h);
        new PostButton(RequestRejectPage.Start + id, "requests.reject") { Kind = ButtonKind.QuietDanger, IconName = Ic.X, ConfirmHref = RequestRejectPage.Address(item.Id, item.Version, here) }.Write(ref h);
    }

    /// <summary>The number of a form field as the services take it.</summary>
    internal static bool TryVersion(string? value, out long version) => long.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out version) && version > 0;
}

/// <summary>The post door of Approve: the open request is approved (the backend then records its target and signals the search), back to <see cref="RequestsPage"/>.</summary>
[Page(Start + "{id}", DownloadsPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class RequestApprovePage(BaseSessionBridge bridge, UpdateRequestV1 update) : Page
{
    public const string Start = "/requests/approve/";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("request_not_found", "No such request."));
        if (!RequestsPage.TryVersion(form.Get("version"), out var version)) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await update.ExecuteAsync<UpdateResult>(new UpdateRequestParametersV1(id), new UpdateRequestDataV1(AcquisitionRequestStatusType.Approved, version), c.Ct); }
        catch (DataValidationException) { return PageResult.Fail(Error.Invalid("request_changed", "The request was decided meanwhile.")); }
        return PageResult.Redirect(Back(form.Get("next"), RequestsPage.Path), "requests.hint.approved");
    }

    public override void Define(PageBody page) { }
}

/// <summary>The question before a request is rejected (the service takes no reason): a get shows it, a post rejects and goes back to <see cref="RequestsPage"/>.</summary>
[Page(Start + "{id}", DownloadsPage.Permission, MaxBody = 4096)]
public sealed class RequestRejectPage(BaseSessionBridge bridge, UpdateRequestV1 update) : Page
{
    public const string Start = "/requests/reject/";

    internal static string Address(long id, long version, string back) => Start + Number(id) + "?version=" + Number(version) + "&back=" + Uri.EscapeDataString(back);

    private long _id, _version;
    private string _back = RequestsPage.Path;

    public override ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("id"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _id) || _id <= 0) c.Fail(Error.NotFound("request_not_found", "No such request."));
        if (!RequestsPage.TryVersion(c.Query("version"), out _version)) c.Fail(Error.Invalid("invalid", "The address could not be read."));
        _back = Back(c.Query("back"), RequestsPage.Path);
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("request_not_found", "No such request."));
        if (!RequestsPage.TryVersion(form.Get("version"), out var version)) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await update.ExecuteAsync<UpdateResult>(new UpdateRequestParametersV1(id), new UpdateRequestDataV1(AcquisitionRequestStatusType.Rejected, version), c.Ct); }
        catch (DataValidationException) { return PageResult.Fail(Error.Invalid("request_changed", "The request was decided meanwhile.")); }
        return PageResult.Redirect(Back(form.Get("back"), RequestsPage.Path), "requests.hint.rejected");
    }

    public override void Define(PageBody page) =>
        page.Title("requests.reject.title").AddDialog(new ConfirmDialog("requests.reject.title", [new Muted("requests.reject.text")], "requests.reject", Start + Number(_id), _back, icon: Ic.X, problem: Form.Problem)
        {
            Fields = [new HiddenField("version", Number(_version)), new HiddenField("back", _back)]
        });
}
