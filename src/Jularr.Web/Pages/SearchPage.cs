using System.Diagnostics;
using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// Search (<c>/admin/search</c>): one query across the sources (indexers) with interactive search on, the releases as the shared results part (<see cref="ReleaseResults"/>), a button "Grab" on each. The page is a plain GET: the search runs in Load only when a query is given
/// and the page answers when every source has answered (each has its own time limit in the backend; the page shows how long it took). Filters in the address: <c>source</c> (one source, asked only), <c>cat</c> (a main category, asked only), <c>quality</c> (of the found rows).
/// A release is named by its id in the backend's list of the last searches; the doors send only that id and the backend looks the release up again (an id it does not know is refused). The grab door recognises the wanted title again on the server:
/// with one it grabs and imports, without it only downloads. The same services as the old page, called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 16384)]
public sealed class SearchPage(BaseSessionBridge bridge, ReadIndexerSearchSourcesV1 readSources, SearchIndexersV1 search, RecognizeIndexerReleaseV1 recognize,
    GrabIndexerReleaseV1 grab, DownloadIndexerReleaseV1 download) : Page
{
    public const string Path = "/admin/search";
    private const int PerSource = 50, MaxRows = 150, MaxPick = 100;

    // the main Newznab categories a person can narrow to, with their text keys
    private static readonly int[] MainCategories = [1000, 2000, 3000, 4000, 5000, 6000, 7000, 8000];

    private IReadOnlyList<IndexerSearchSourceV1> _sources = [];
    private IReadOnlyList<ReleaseRow> _rows = [];
    private IndexerSearchResultV1? _result;
    private string _q = "", _here = Path;
    private long? _source;
    private int? _category;
    private string? _quality;
    private bool _off;
    private double _seconds;

    private static string Number(long n) => n.ToString(CultureInfo.InvariantCulture);

    private static string Address(string q, long? source, int? category, string? quality)
    {
        var parts = new List<string>();
        if (q.Length > 0) parts.Add("q=" + Uri.EscapeDataString(q));
        if (source is { } s) parts.Add("source=" + Number(s));
        if (category is { } c) parts.Add("cat=" + Number(c));
        if (quality is not null) parts.Add("quality=" + Uri.EscapeDataString(quality));
        return parts.Count == 0 ? Path : Path + "?" + string.Join('&', parts);
    }

    public override async ValueTask Load(PageContext c)
    {
        _q = (c.Query("q") ?? "").Trim();
        if (_q.Length > 200) _q = _q[..200];
        _here = c.Here;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _sources = [.. await readSources.ExecuteAsync<BaseDataList<IndexerSearchSourceV1>>(new IndexerSearchParametersV1(), c.Ct)]; }
        catch (System.Security.SecurityException) { _off = true; }
        if (_sources.Count == 0) return;
        _source = long.TryParse(c.Query("source"), NumberStyles.None, CultureInfo.InvariantCulture, out var s) && _sources.Any(x => x.Id == s) ? s : null;
        _category = int.TryParse(c.Query("cat"), NumberStyles.None, CultureInfo.InvariantCulture, out var cat) && MainCategories.Contains(cat) ? cat : null;
        if (_q.Length == 0) return;

        var clock = Stopwatch.StartNew();
        _result = await search.ExecuteAsync<IndexerSearchResultV1>(new IndexerSearchParametersV1(),
            new IndexerSearchDataV1(_q, IndexerSearchType.Search, _source is { } one ? [one] : [], _category is { } main ? [main] : [], PerSource, 0), c.Ct);
        _seconds = clock.Elapsed.TotalSeconds;
        var rows = new List<ReleaseRow>();
        foreach (var release in _result.Releases.Take(MaxRows))
        {
            // the button of the row says whether the release will be imported, so every name is recognised; a release the backend no longer knows has no title
            IndexerReleaseWorkV1? work = null;
            try { work = await recognize.ExecuteAsync<IndexerReleaseWorkV1>(new IndexerReleaseParametersV1(release.ReleaseId), new NoData(), c.Ct); }
            catch (DataValidationException) { /* downloads only */ }
            rows.Add(ReleaseRow.From(release, work));
        }

        _rows = rows;
        _quality = ReleaseResults.QualityOf(c.Query(ReleaseResults.QualityField), rows);
    }

    // The row button and the dock post here: field "do" is "grab", the ids are release ids (the row's in the address, ticked ones in the form). Whether a release is imported or only downloaded is decided here, from the name, not from the browser.
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (form.Get(TableSelection<ReleaseRow>.ActionField) != ReleaseResults.GrabAction) return PageResult.Fail(Error.Invalid("invalid", "Unknown action."));
        var ids = form.GetAll("id").Append(c.Query("id") ?? "").Where(IsReleaseId).Distinct().Take(MaxPick).ToArray();
        if (ids.Length == 0) return PageResult.Fail(Error.Invalid("invalid", "No release chosen."));
        var back = DownloadViews.Back(form.Get("next") is { Length: > 0 } sent ? sent : c.Here, Path);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        int done = 0, failed = 0;
        foreach (var id in ids)
        {
            var parameters = new IndexerReleaseParametersV1(id);
            try
            {
                var work = await recognize.ExecuteAsync<IndexerReleaseWorkV1>(parameters, new NoData(), c.Ct);
                if (work.WantedItemId is { } wanted) await grab.ExecuteAsync<UpdateResult>(parameters, new GrabIndexerReleaseDataV1(wanted), c.Ct);
                else await download.ExecuteAsync<UpdateResult>(parameters, new NoData(), c.Ct);
                done++;
            }
            catch (DataValidationException) { failed++; }
        }

        return failed == 0 ? PageResult.Redirect(back, "search.hint.sent", [("count", done)]) : PageResult.Redirect(back, "search.hint.partial", [("done", done), ("failed", failed)]);
    }

    // what the backend hands out: 32 lower-case hex characters
    private static bool IsReleaseId(string text) => text.Length == 32 && text.All(x => x is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    public override void Define(PageBody page)
    {
        page.Title("search.page_title");
        if (_off || _sources.Count == 0) { page.Add(new EmptyState(Ic.Search, "search.no_sources", "search.no_sources_text", DownloadsPage.OldPage, "search.open_sources", Ic.Right)); return; }

        var q = _q;
        var (source, category) = (_source, _category);
        string WithQuality(string? quality) => Address(q, source, category, quality);
        var results = _result is null ? null : new ReleaseResults(_rows, Path, _here, _quality);

        // the filters of the search itself (asked of the sources) and of the found rows (the shared part's quality)
        var sourceItems = new List<MenuItem> { MenuItem.Link("search.all", Address(q, null, category, null), current: source is null) };
        sourceItems.AddRange(_sources.Select(x => MenuItem.Link(null, Address(q, x.Id, category, null), current: x.Id == source, text: x.Name)));
        var offered = MainCategories.Where(x => _sources.Any(s => s.Categories.Any(k => k / 1000 * 1000 == x))).ToArray();
        var categoryItems = new List<MenuItem> { MenuItem.Link("search.all", Address(q, source, null, null), current: category is null) };
        categoryItems.AddRange(offered.Select(x => MenuItem.Link("search.category." + x.ToString(CultureInfo.InvariantCulture), Address(q, source, x, null), current: x == category)));
        var menus = new List<IComponent>
        {
            new Menu("search.filter.source", [MenuItem.Heading("search.filter.source"), .. sourceItems]) { IconName = Ic.Cpu },
            new Menu("search.filter.category", [MenuItem.Heading("search.filter.category"), .. categoryItems]) { IconName = Ic.Grid },
        };
        if (results?.QualityMenu(WithQuality) is { } qualityMenu) menus.Add(qualityMenu);
        var chips = new List<ToolbarChip>();
        if (_sources.FirstOrDefault(x => x.Id == source) is { } chosen) chips.Add(new ToolbarChip("", Address(q, null, category, null), "search.chip.source", [("name", chosen.Name)]));
        if (category is { } main) chips.Add(new ToolbarChip("", Address(q, source, null, null), "search.chip.category." + main.ToString(CultureInfo.InvariantCulture)));
        if (results?.QualityChip(WithQuality) is { } qualityChip) chips.Add(qualityChip);
        var keep = new List<(string, string)>();
        if (source is { } s) keep.Add(("source", Number(s)));
        if (category is { } k) keep.Add(("cat", Number(k)));
        var bar = new Toolbar("search.bar", Path) { SearchPlaceholderKey = "search.query_placeholder", SearchValue = q, Keep = keep, Chips = [.. chips], Menu = new El(Tag.Span, [.. menus]) };

        if (results is null)
        {
            page.Add(bar);
            page.Add(new EmptyState(Ic.Search, "search.start", "search.start_text"));
            return;
        }

        var selection = results.Selection();
        var failed = _result!.Indexers.Count(x => x.ErrorKey is not null);
        var table = results.Table(selection, bar, new Compose((ref Html h) =>
        {
            h.T("search.summary", ("count", results.Count.ToString(CultureInfo.InvariantCulture)), ("sources", _result.Indexers.Count.ToString(CultureInfo.InvariantCulture)), ("seconds", _seconds.ToString("0.0", CultureInfo.CurrentCulture)));
            if (failed > 0) { h.Text(" · "); h.T("search.failed_sources", ("count", failed.ToString(CultureInfo.InvariantCulture))); }
        }));
        page.Add(new ActionBar(null, null) { Pill = true, SelectionForm = selection.FormId, SelectionActions = selection.PillActions() });
        page.Add(table);
    }
}
