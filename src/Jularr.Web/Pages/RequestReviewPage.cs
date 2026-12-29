using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Request.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Service.Admin.Request.V1;
using Jularr.Backend.Service.Core;
using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>
/// Requests: the queue of what people asked for, filtered in base's <see cref="FilterBar"/> by a search (the title) and by state (Open, Approved, Running, Done, Rejected, several at once, each with its count; the counts follow the search).
/// With no state in the address the open requests are listed and Open stands as the chosen filter; <c>state=all</c> (kept by every link and by the form) says that nothing is chosen, so taking the filter off lists everything. Per request: its title (a link to the work page), the kind, the language asked for,
/// who asked and when; an open one has Approve and Reject on its row (Reject asks first, <see cref="RequestRejectPage"/>), a decided one its state chip under the name, a stuck or failed one its cause at the start of the second line. 25 per page. The data comes from the backend's services (no SQL here), called as the account the base admin maps to
/// (<see cref="BaseSessionBridge"/>). The list has no cover, no season or volumes and no person id of the requester yet (the backend's row carries only the name), so the row shows the name as plain text.
/// </summary>
// three trips: the mapped account, the counts, the page of requests
[Page(Path, DownloadsPage.Permission), Budget(Trips = 3)]
public sealed class RequestReviewPage(BaseSessionBridge bridge, ReadRequestsV1 readRequests, ReadRequestsSummaryV1 readSummary) : Page
{
    public const string Path = "/admin/requests";
    public const string WorkPage = "/works/";
    private const int PageSize = 25;

    // the filters in their order: the key in the address and in the texts, and the tab of the service
    private static readonly (string Key, RequestTabType Tab)[] States =
    [
        ("open", RequestTabType.Open), ("approved", RequestTabType.Approved), ("running", RequestTabType.InProgress), ("done", RequestTabType.Done), ("rejected", RequestTabType.Rejected),
    ];

    private IReadOnlyList<RequestDetailsV1> _items = [];
    private RequestsSummaryV1? _summary;
    private string[] _states = [];
    private string _q = "", _here = Path;
    private int _number = 1;
    private bool _off, _filtered;

    // says in the address that no state is chosen, unless states stand beside it
    private const string All = "all";

    /// <summary>The address of the states, search and page: Open alone on page 1 is the bare address, no state at all is <c>state=all</c>.</summary>
    public static string Address(string[] states, string q, int page)
    {
        string[] chosen = states.Length == 0 ? [All] : states is ["open"] ? [] : states;
        return ListFilters.Address(Path, [.. chosen.Select(x => ("state", (string?)x)), ("q", q), ("page", page > 1 ? Number(page) : null)]);
    }

    public override async ValueTask Load(PageContext c)
    {
        _states = ListFilters.Chosen(c, "state", States.Select(x => x.Key));
        _filtered = c.QueryAll("state").Length > 0;
        if (_states.Length == 0 && !c.QueryAll("state").Contains(All)) _states = ["open"];
        _q = (c.Query("q") ?? "").Trim();
        if (_q.Length > 100) _q = _q[..100];
        _number = Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000);
        _here = c.Here;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            var search = _q.Length == 0 ? null : _q;
            _summary = await readSummary.ExecuteAsync<RequestsSummaryV1>(new ReadRequestsSummaryParametersV1(search: search), c.Ct);
            _items = (await readRequests.ExecuteAsync<PageResult<RequestDetailsV1>>(new ReadRequestsParametersV1(_number, PageSize,
                requestTabTypeIds: [.. States.Where(x => _states.Contains(x.Key)).Select(x => x.Tab)], search: search), c.Ct)).Items;
        }
        catch (System.Security.SecurityException) { _off = true; /* the Requests module is off */ }
    }

    private int CountOf(string key) => _summary is not { } s ? 0 : key switch
    {
        "open" => s.OpenCount, "approved" => s.ApprovedCount, "running" => s.InProgressCount, "done" => s.DoneCount, _ => s.RejectedCount,
    };

    public override void Define(PageBody page)
    {
        page.Title("review.title");
        if (_off) { page.Add(new EmptyState(Ic.Inbox, "review.off", "review.off_text")); return; }
        page.Add(new Compose((ref Html h) =>
        {
            var rows = new CheckRow[States.Length];
            for (var i = 0; i < States.Length; i++)
                rows[i] = new CheckRow(States[i].Key, null, _states.Contains(States[i].Key), h.Plain("review.filter." + States[i].Key) + " (" + Number(CountOf(States[i].Key)) + ")");
            new FilterBar("review.filters", Path, [FilterItem.Multi("state", "review.filter_state", rows)]) { SearchPlaceholderKey = "review.search", SearchValue = _q, Keep = [("state", All)] }.Write(ref h);
        }));
        if (_items.Count == 0)
        {
            // the plain view says that nothing is open; a chosen filter or a search that matches nothing says so with the way back
            var plain = _q.Length == 0 && _states is ["open"] && !_filtered;
            if (plain) page.Add(new EmptyState(Ic.Inbox, "review.empty.open", "review.empty_text"));
            else if (_q.Length == 0 && _states.Length == 0) page.Add(new EmptyState(Ic.Inbox, "review.empty.all", "review.empty_text"));
            else page.Add(ListFilters.NoMatches(Address([], "", 1)));
            return;
        }

        var here = _here;
        var rows = _items.Select(item => (IComponent)new Compose((ref Html h) => Row(ref h, item, here))).ToArray();
        page.Add(new Card(null, new RowList(rows)) { Flush = true });
        page.Add(new Pager(_items.Count == PageSize ? Address(_states, _q, _number + 1) : null));
    }

    // ---- a row ----

    private static void Row(ref Html h, RequestDetailsV1 item, string here)
    {
        var title = new Compose((ref Html w) => { w.Open(Tag.A); w.Set(Attr.Href, WorkPage + Number(item.WorkId)); w.Text(item.CanonicalTitle); w.Close(Tag.A); });
        var line = new Compose((ref Html w) =>
        {
            Cause(ref w, item);
            var kind = "review.type." + item.MediaTypeId.ToString().ToLowerInvariant();
            if (w.Texts.Has(kind)) w.T(kind); else w.Text(item.MediaTypeId.ToString());
            if (MediaCards.AskedParts(w.Texts, item.UnitKeys) is { } parts) { w.Text(" · "); w.Text(parts); }
            w.Text(" · "); w.Text(item.RequestedLanguage);
            w.Text(" · "); w.T("review.by", ("name", item.RequesterName));
            w.Text(" · "); w.Ago(new DateTimeOffset(DateTime.SpecifyKind(item.CreatedAt, DateTimeKind.Utc)));
        });
        if (item.AcquisitionRequestStatusTypeId != AcquisitionRequestStatusType.Open)
        {
            var chip = new StateChip("review.state." + item.AcquisitionRequestStatusTypeId.ToString().ToLowerInvariant(), ToneOf(item.AcquisitionRequestStatusTypeId));
            new ListRow(null, title, line) { Extra = [chip] }.Write(ref h);
            return;
        }

        // Approve is a post with the token and the version the person saw (a request decided meanwhile is refused by the service); Reject leads to the question first.
        var approve = new Compose((ref Html w) => PostButton.Write(ref w, RequestApprovePage.Start + Number(item.Id), "review.approve", ButtonKind.Quiet, null, false, ("version", Number(item.Version)), ("next", here)));
        var reject = new LinkButton(RequestRejectPage.Address(item.Id, item.Version, here), "review.reject", ButtonKind.QuietDanger) { IconName = Ic.X, IconOnly = true, Mini = true, Dialog = true };
        new ListRow(null, title, line, approve, reject).Write(ref h);
    }

    // The words of the stored outcome (the download list's), else that none is stored; a key without words is never shown raw.
    // A request on its way that finds nothing says "Last: ..." (nothing ends such a request as failed, so this is where a stuck one shows); without a stored outcome it says nothing.
    private static void Cause(ref Html h, RequestDetailsV1 item)
    {
        var failed = item.AcquisitionRequestStatusTypeId == AcquisitionRequestStatusType.Failed;
        var key = item.OutcomeKey is { Length: > 0 } outcome ? "downloads.reason." + outcome : null;
        if (key is not null && !h.Texts.Has(key)) key = null;
        if (key is null && !failed) return;
        if (failed) h.T(key ?? "review.failed_no_reason");
        else { h.T("review.last"); h.Text(" "); h.T(key!); }
        h.Text(" · ");
    }

    private static string ToneOf(AcquisitionRequestStatusType status) => status switch
    {
        AcquisitionRequestStatusType.Completed => "ok",
        AcquisitionRequestStatusType.Failed => "fail",
        // rejected and withdrawn are decisions, not failures: the quiet tone
        AcquisitionRequestStatusType.Rejected or AcquisitionRequestStatusType.Cancelled => "paused",
        _ => "wait",
    };

    /// <summary>The number of a form field as the services take it.</summary>
    internal static bool TryVersion(string? value, out long version) => long.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out version) && version > 0;
}

/// <summary>The post door of Approve: the open request is approved (the backend then records its target and signals the search), back to <see cref="RequestReviewPage"/>.</summary>
[Page(Start + "{id}", DownloadsPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class RequestApprovePage(BaseSessionBridge bridge, UpdateRequestV1 update) : Page
{
    public const string Start = "/admin/requests/approve/";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("request_not_found", "No such request."));
        if (!RequestReviewPage.TryVersion(form.Get("version"), out var version)) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await update.ExecuteAsync<UpdateResult>(new UpdateRequestParametersV1(id), new UpdateRequestDataV1(AcquisitionRequestStatusType.Approved, version), c.Ct); }
        catch (DataValidationException) { return PageResult.Fail(Error.Invalid("request_changed", "The request was decided meanwhile.")); }
        return PageResult.Redirect(Back(form.Get("next"), RequestReviewPage.Path), "review.hint.approved");
    }

    public override void Define(PageBody page) { }
}

/// <summary>The question before a request is rejected (the service takes no reason): a get shows it, a post rejects and goes back to <see cref="RequestReviewPage"/>.</summary>
[Page(Start + "{id}", DownloadsPage.Permission, MaxBody = 4096)]
public sealed class RequestRejectPage(BaseSessionBridge bridge, UpdateRequestV1 update) : Page
{
    public const string Start = "/admin/requests/reject/";

    internal static string Address(long id, long version, string back) => Start + Number(id) + "?version=" + Number(version) + "&back=" + Uri.EscapeDataString(back);

    private long _id, _version;
    private string _back = RequestReviewPage.Path;

    public override ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("id"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _id) || _id <= 0) c.Fail(Error.NotFound("request_not_found", "No such request."));
        if (!RequestReviewPage.TryVersion(c.Query("version"), out _version)) c.Fail(Error.Invalid("invalid", "The address could not be read."));
        _back = Back(c.Query("back"), RequestReviewPage.Path);
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("request_not_found", "No such request."));
        if (!RequestReviewPage.TryVersion(form.Get("version"), out var version)) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await update.ExecuteAsync<UpdateResult>(new UpdateRequestParametersV1(id), new UpdateRequestDataV1(AcquisitionRequestStatusType.Rejected, version), c.Ct); }
        catch (DataValidationException) { return PageResult.Fail(Error.Invalid("request_changed", "The request was decided meanwhile.")); }
        return PageResult.Redirect(Back(form.Get("back"), RequestReviewPage.Path), "review.hint.rejected");
    }

    public override void Define(PageBody page) =>
        page.Title("review.reject.title").AddDialog(new ConfirmDialog("review.reject.title", [new Muted("review.reject.text")], "review.reject", Start + Number(_id), _back, icon: Ic.X, problem: Form.Problem)
        {
            Fields = [new HiddenField("version", Number(_version)), new HiddenField("back", _back)]
        });
}
