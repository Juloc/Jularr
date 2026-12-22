using System.Diagnostics;
using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Wanted.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Service.Admin.Wanted.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// The manual search of one wanted title (<c>/admin/wanted/{id}/search</c>, id = the wanted item): the sources that serve it are asked when the page loads (<see cref="SearchWantedV1"/>, as the old page did; each source has its own time limit in the
/// backend), the releases are shown with the same results part as the Search page (<see cref="ReleaseResults"/>: same columns, same quality filter). The button of a row and the floating dock are "Grab" and import (the page always has a title):
/// <see cref="GrabWantedReleaseV1"/>, which looks the release up again among the last searches of this title (an id it does not know is refused). Address: <c>source</c> (ask only that source), <c>quality</c> (of the found rows),
/// <c>parentUnitNumber</c> and <c>unitNumber</c> (a season, an episode or a volume, as the work page's icons send them). Releases the profile rejected are not offered (the backend takes them only on purpose).
/// </summary>
[Page(PathPattern, DownloadsPage.Permission, MaxBody = 16384)]
public sealed class ManualSearchPage(BaseSessionBridge bridge, ReadWantedItemV1 readItem, ReadWantedSearchSourcesV1 readSources, SearchWantedV1 search, GrabWantedReleaseV1 grab) : Page
{
    public const string PathPattern = "/admin/wanted/{id}/search";
    private const int MaxPick = 100;

    public static string AddressOf(long wantedItem) => "/admin/wanted/" + wantedItem.ToString(CultureInfo.InvariantCulture) + "/search";

    private WantedDetailsV1? _item;
    private IReadOnlyList<WantedSearchSourceV1> _sources = [];
    private IReadOnlyList<ReleaseRow> _rows = [];
    private string? _quality, _here;
    private long? _source;
    private int? _season, _unit;
    private double _seconds;

    private static string Number(long n) => n.ToString(CultureInfo.InvariantCulture);

    private static bool TryId(PageContext c, out long id) => long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;

    private static int? Unit(string? text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 0 ? n : null;

    public override async ValueTask Load(PageContext c)
    {
        if (!TryId(c, out var id)) { c.Fail(Error.NotFound("wanted_not_found", "No such title.")); return; }
        _here = c.Here;
        (_season, _unit) = (Unit(c.Query("parentUnitNumber")), Unit(c.Query("unitNumber")));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        var data = new SearchWantedDataV1(_season, _unit);
        try
        {
            _item = await readItem.ExecuteAsync<WantedDetailsV1>(new WantedItemParametersV1(id), c.Ct);
            _sources = [.. await readSources.ExecuteAsync<BaseDataList<WantedSearchSourceV1>>(new WantedItemParametersV1(id), data, c.Ct)];
        }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("wanted_not_found", "No such title.")); return; }
        if (_sources.Count == 0) return;
        _source = long.TryParse(c.Query("source"), NumberStyles.None, CultureInfo.InvariantCulture, out var s) && _sources.Any(x => x.Id == s) ? s : null;

        var clock = Stopwatch.StartNew();
        try
        {
            var found = await search.ExecuteAsync<BaseDataList<WantedReleaseCandidateV1>>(new WantedItemParametersV1(id), new SearchWantedDataV1(_season, _unit, null, _source), c.Ct);
            _rows = [.. found.Where(x => x.ReleaseDecisionTypeId != ReleaseDecisionType.Rejected).Select(x => ReleaseRow.From(x, _item.CanonicalTitle))];
        }
        catch (ServiceUnavailableException) { /* no source answered: the empty list says so */ }
        catch (DataValidationException) { /* a source that is gone */ }
        _seconds = clock.Elapsed.TotalSeconds;
        _quality = ReleaseResults.QualityOf(c.Query(ReleaseResults.QualityField), _rows);
    }

    // The row button and the dock post here: field "do" is "grab", the ids are release ids (the row's in the address, ticked ones in the form). The backend looks every release up again among the last searches of this title.
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!TryId(c, out var wanted)) return PageResult.Fail(Error.NotFound("wanted_not_found", "No such title."));
        if (form.Get(TableSelection<ReleaseRow>.ActionField) != ReleaseResults.GrabAction) return PageResult.Fail(Error.Invalid("invalid", "Unknown action."));
        var ids = form.GetAll("id").Append(c.Query("id") ?? "").Where(IsCandidateId).Distinct().Take(MaxPick).ToArray();
        if (ids.Length == 0) return PageResult.Fail(Error.Invalid("invalid", "No release chosen."));
        var path = AddressOf(wanted);
        var back = DownloadViews.Back(form.Get("next") is { Length: > 0 } sent ? sent : c.Here, path);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        int done = 0, failed = 0;
        foreach (var id in ids)
        {
            try
            {
                await grab.ExecuteAsync<GrabWantedReleaseResultV1>(new WantedItemParametersV1(wanted), new GrabWantedReleaseDataV1(id), c.Ct);
                done++;
            }
            catch (DataValidationException) { failed++; }
            catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("wanted_not_found", "No such title.")); }
        }

        return failed == 0 ? PageResult.Redirect(back, "manual.hint.sent", [("count", done)]) : PageResult.Redirect(back, "manual.hint.partial", [("done", done), ("failed", failed)]);
    }

    // what the backend hands out as a candidate id: letters, digits and a few signs, never long
    private static bool IsCandidateId(string text) => text.Length is > 0 and <= 128 && text.All(x => char.IsAsciiLetterOrDigit(x) || x is '-' or '_' or ':' or '.');

    public override void Define(PageBody page)
    {
        if (_item is not { } item) { page.Title("manual.title"); return; }
        var path = AddressOf(item.Id);
        page.TitleOf(item.CanonicalTitle).Sub("manual.sub").Back(RequestReviewPage.WorkPage + Number(item.WorkId));
        page.Action(new LinkButton(RequestReviewPage.WorkPage + Number(item.WorkId), "manual.open_work", ButtonKind.Quiet) { IconName = Ic.Right });
        if (_sources.Count == 0) { page.Add(new EmptyState(Ic.Search, "manual.no_sources", "manual.no_sources_text", SourcesPage.Path, "search.open_sources", Ic.Right)); return; }

        var (source, season, unit) = (_source, _season, _unit);
        string Address(long? chosenSource, string? quality)
        {
            var parts = new List<string>();
            if (season is { } p) parts.Add("parentUnitNumber=" + Number(p));
            if (unit is { } u) parts.Add("unitNumber=" + Number(u));
            if (chosenSource is { } s) parts.Add("source=" + Number(s));
            if (quality is not null) parts.Add("quality=" + Uri.EscapeDataString(quality));
            return parts.Count == 0 ? path : path + "?" + string.Join('&', parts);
        }

        var results = new ReleaseResults(_rows, path, _here ?? path, _quality);
        var sourceItems = new List<MenuItem> { MenuItem.Link("search.all", Address(null, null), current: source is null) };
        sourceItems.AddRange(_sources.Select(x => MenuItem.Link(null, Address(x.Id, null), current: x.Id == source, text: x.Name)));
        var menus = new List<IComponent> { new Menu("search.filter.source", [MenuItem.Heading("search.filter.source"), .. sourceItems]) { IconName = Ic.Cpu } };
        if (results.QualityMenu(q => Address(source, q)) is { } qualityMenu) menus.Add(qualityMenu);
        var chips = new List<ToolbarChip>();
        if (_sources.FirstOrDefault(x => x.Id == source) is { } chosen) chips.Add(new ToolbarChip("", Address(null, null), "search.chip.source", [("name", chosen.Name)]));
        if (results.QualityChip(q => Address(source, q)) is { } qualityChip) chips.Add(qualityChip);
        var bar = new Toolbar("manual.bar", path) { Search = false, Chips = [.. chips], Menu = new El(Tag.Span, [.. menus]) };

        var selection = results.Selection();
        var count = _sources.Count(x => source is null || x.Id == source);
        var table = results.Table(selection, bar, new Compose((ref Html h) =>
            h.T("search.summary", ("count", results.Count.ToString(CultureInfo.InvariantCulture)), ("sources", Number(count)), ("seconds", _seconds.ToString("0.0", CultureInfo.CurrentCulture)))));
        page.Add(new ActionBar(null, null) { Pill = true, SelectionForm = selection.FormId, SelectionActions = selection.PillActions() });
        page.Add(table);
    }
}
