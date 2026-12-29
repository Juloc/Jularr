using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Admin.Wanted.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Admin.Wanted.V1;
using Jularr.Backend.Service.Core;
using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>
/// Wanted: the titles that are missing or could be better, in two views (Missing, the default, and Upgrade possible, <c>?view=upgrade</c>), each with its count, as filter chips. Per title one row: its name (a link to the work page,
/// which is the only page of a wanted title), the kind, the state in plain words (paused, available, on its way, still to find) and a state chip. Row actions: automatic search (queued, like on the work page) and manual search (the old host's
/// page until Search moves). The page's own action is "Search all": every target that is not paused is due now (<see cref="StartWantedSearchV1"/>). 25 per page. The data comes from the backend's services (no SQL here), called as the account
/// the base admin maps to (<see cref="BaseSessionBridge"/>). The old page's media-type bar, priority, pausing and folder import are not here.
/// </summary>
// four trips: the mapped account, the page with its counts (as the engine counts them)
[Page(Path, DownloadsPage.Permission), Budget(Trips = 4)]
public sealed class WantedPage(BaseSessionBridge bridge, ReadWantedPageV1 read) : Page
{
    public const string Path = "/admin/wanted";
    public const string SearchStart = "/admin/wanted/search/";
    public const string SearchAllPath = "/admin/wanted/search-all";
    private const int PageSize = 25;

    private WantedPageV1? _data;
    private bool _upgrade;
    private int _number = 1;
    private string _here = Path;
    private bool _off;

    /// <summary>The address of a view and page: Missing on page 1 is the bare address.</summary>
    public static string Address(bool upgrade, int page)
    {
        var query = string.Join('&', new[] { upgrade ? "view=upgrade" : null, page > 1 ? "page=" + page : null }.OfType<string>());
        return query.Length == 0 ? Path : Path + "?" + query;
    }

    public override async ValueTask Load(PageContext c)
    {
        _upgrade = c.Query("view") == "upgrade";
        _number = Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000);
        _here = c.Here;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _data = await read.ExecuteAsync<WantedPageV1>(new ReadWantedParametersV1(_number, PageSize, _upgrade ? WantedViewType.CutoffUnmet : WantedViewType.Missing), c.Ct); }
        catch (System.Security.SecurityException) { _off = true; /* the Requests module is off */ }
    }

    public override void Define(PageBody page)
    {
        page.Title("wanted.title");
        if (_off || _data is not { } data) { page.Add(new EmptyState(Ic.Search, "wanted.off", "wanted.off_text")); return; }
        page.Add(new FilterChips("wanted.views",
            new CountChip(Address(false, 1), "wanted.view.missing", data.Summary.MissingCount, !_upgrade),
            new CountChip(Address(true, 1), "wanted.view.upgrade", data.Summary.CutoffUnmetCount, _upgrade)));
        var items = data.Entries.Items;
        if (items.Count == 0) { page.Add(new EmptyState(Ic.Search, _upgrade ? "wanted.empty.upgrade" : "wanted.empty.missing", "wanted.empty_text")); return; }
        page.Add(new ActionBar(null, null, new PostButton(SearchAllPath, "wanted.search_all") { Kind = ButtonKind.Primary, IconName = Ic.Search, Mini = false, Fields = [("next", _here)] }));
        var here = _here;
        var rows = items.Select(item => (IComponent)new Compose((ref Html h) => Row(ref h, item, here))).ToArray();
        page.Add(new Card(null, new RowList(rows)) { Flush = true });
        page.Add(new Pager(items.Count == PageSize ? Address(_upgrade, _number + 1) : null));
    }

    // ---- a row ----

    private void Row(ref Html h, WantedDetailsV1 item, string here)
    {
        var name = item.PlatformName is { } platform ? item.CanonicalTitle + " · " + platform : item.CanonicalTitle;
        var id = Number(item.Id);
        var title = new Compose((ref Html w) => { w.Open(Tag.A); w.Set(Attr.Href, RequestReviewPage.WorkPage + Number(item.WorkId)); w.Text(name); w.Close(Tag.A); });
        var line = new Compose((ref Html w) =>
        {
            var kind = "review.type." + item.MediaTypeId.ToString().ToLowerInvariant();
            if (w.Texts.Has(kind)) w.T(kind); else w.Text(item.MediaTypeId.ToString());
            w.Text(" · "); w.T(Words(item, out _));
            if (item.ProgressPercent is { } percent && item.IsDownloading && !item.HasMedia && !item.IsPaused) w.Text(" " + percent.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%");
        });
        Words(item, out var state);
        var actions = new Compose((ref Html w) =>
        {
            new PostButton(SearchStart + id, "wanted.search") { IconName = Ic.Search, IconOnly = true, Fields = [("work", Number(item.WorkId)), ("next", here)] }.Write(ref w);
            new LinkButton(ManualSearchPage.AddressOf(item.Id), "wanted.search_manual", ButtonKind.Quiet) { IconName = Ic.User, IconOnly = true }.Write(ref w);
        });
        new ListRow(null, title, line, new StateChip(Words(item, out _), state), actions).Write(ref h);
    }

    // the state in plain words, as the old page said it: available, on its way, paused or still to find (in the upgrade view an available title is one that could be better); and the chip's state
    private string Words(WantedDetailsV1 item, out string state)
    {
        if (item.IsPaused) { state = "paused"; return "wanted.state.paused"; }
        if (item.HasMedia) { state = "ok"; return _upgrade ? item.IsLanguageOpen ? "wanted.state.language" : "wanted.state.quality" : "wanted.state.available"; }
        state = "wait";
        return item.IsDownloading ? "wanted.state.downloading" : "wanted.state.requested";
    }
}

/// <summary>The post door of the automatic search of one wanted title: it is queued as a search run (as the work page does it), then back to the view and page the person was on.</summary>
[Page(WantedPage.SearchStart + "{id}", DownloadsPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class WantedSearchPage(BaseSessionBridge bridge, QueueWorksSearchV1 queue) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("wanted_not_found", "No such title."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        if (!long.TryParse(form.Get("work"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var work) || work <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        var back = Back(form.Get("next"), WantedPage.Path);
        try { await queue.ExecuteAsync<SearchRunQueuedV1>(new WorksBulkParametersV1(), new QueueWorksSearchDataV1([work]), c.Ct); }
        catch (DataValidationException) { return PageResult.Redirect(back, "wanted.hint.nothing"); }
        return PageResult.Redirect(back, "wanted.hint.search");
    }

    public override void Define(PageBody page) { }
}

/// <summary>The post door of "Search all": every target that is not paused is due now (the service marks them and wakes the search), back to the view the person was on.</summary>
[Page(WantedPage.SearchAllPath, DownloadsPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class WantedSearchAllPage(BaseSessionBridge bridge, StartWantedSearchV1 start) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        // no chosen titles: every title of every media type and subtype is due (the service takes none to mean "only the ones already due")
        await start.ExecuteAsync<UpdateResult>(new StartWantedSearchParametersV1(), new StartWantedSearchDataV1([], [.. Enum.GetValues<MediaType>()], [.. Enum.GetValues<MediaSubtype>()]), c.Ct);
        return PageResult.Redirect(Back(form.Get("next"), WantedPage.Path), "wanted.hint.search");
    }

    public override void Define(PageBody page) { }
}
