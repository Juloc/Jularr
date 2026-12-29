using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Wanted.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Wanted.V1;
using Jularr.Backend.Service.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Pages;

/// <summary>
/// The manual search as it stands now: the sources of the title, what each has answered and the found releases. The page and the piece of it that is asked for again after every answer load the same thing. The first load begins the search
/// (<see cref="WantedSearchRuns"/>), which asks every source on its own; nothing waits for it.
/// </summary>
public sealed class ManualSearch(BaseSessionBridge bridge, ReadWantedItemV1 readItem, ReadWantedUnitPlaceV1 readPlace, ReadWantedSearchSourcesV1 readSources, WantedSearchRuns runs, TextCatalog catalog)
{
    public const string Region = "releases";
    private const int WaitingRows = 6;
    private const string StreamStart = "/api/live/wanted-search/";

    private WantedSearchState? _state;
    private ReleaseFilter _filter = null!;
    private TextSet _texts = null!;

    public WantedDetailsV1? Item { get; private set; }

    /// <summary>The part of the title that is searched for (an episode, a season, a volume), or null: the whole title.</summary>
    public WantedUnitPlaceV1? Place { get; private set; }

    /// <summary>The address of this search.</summary>
    public string Path { get; private set; } = "";

    public bool HasSources => _state is not null;

    /// <summary>What went wrong, or null.</summary>
    public async ValueTask<Error?> LoadAsync(PageContext c, bool again = false)
    {
        if (!ManualSearchPage.TryIds(c, out var id, out var unit)) return Error.NotFound("wanted_not_found", "No such title.");
        (Path, _filter, _texts) = (ManualSearchPage.AddressOf(id, unit), ReleaseFilter.Of(c), catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return Error.Forbidden("no_account");
        try
        {
            Item = await readItem.ExecuteAsync<WantedDetailsV1>(new WantedItemParametersV1(id), c.Ct);
            if (unit > 0) Place = await readPlace.ExecuteAsync<WantedUnitPlaceV1>(new WantedUnitParametersV1(id, unit), c.Ct);
            if ((Place is null ? new SearchWantedDataV1() : Place.Search) is not { } what) return Error.NotFound("wanted_not_found", "This part of the title is not searched by itself.");
            var sources = await readSources.ExecuteAsync<BaseDataList<WantedSearchSourceV1>>(new WantedItemParametersV1(id), what, c.Ct);
            if (sources.Count > 0) _state = runs.Start(id, what.ParentUnitNumber, what.UnitNumber, [.. sources], again);
        }
        catch (KeyNotFoundException) { return Error.NotFound("wanted_not_found", "No such title."); }
        return null;
    }

    /// <summary>The sources and the releases, asked for again whenever a source has answered.</summary>
    public IComponent Live() => new LiveRegion(Region, Path.Replace("/search/", "/releases/", StringComparison.Ordinal) + _filter.Query(), StreamStart + _state!.Id, Content()) { Readings = true, Waiting = _state.IsRunning };

    public IComponent Content()
    {
        var state = _state!;
        var rows = ReleaseRow.From(state.Releases, state.UsenetBytesPerSecond, Item!.CanonicalTitle);
        var shown = _filter.Apply(rows);
        var results = new ReleaseResults(shown, Path, WorkPage.Path + WorkActions.Id(Item.WorkId), _texts, judged: true);
        var bar = new FilterBar("release.bar", Path, _filter.Items(rows, _texts, judged: true))
        {
            SearchPlaceholderKey = "release.filter.words", SearchValue = _filter.Words, Keep = _filter.Source is { } only ? [(ReleaseFilter.SourceField, only)] : [],
        };
        return new El(Tag.Div, new Chips("manual.sources", [.. state.Sources.Select(Source)]), results.Table(bar, new Compose((ref Html h) => Standing(ref h, state, shown.Length)), waiting: state.IsRunning ? Math.Max(1, WaitingRows - shown.Length) : 0)).Class("stack");
    }

    // a source with how it stands: a ring while it is asked, then the number of its releases, or in red why there are none; a press shows only its releases, another one all
    private Chip Source(WantedSearchAnswer source)
    {
        var on = _filter.Source == source.Name;
        var href = Path + (_filter with { Source = on ? null : source.Name }).Query();
        if (source.IsAsked) return new Chip(href, null, on, source.Name) { Waiting = true };
        if (!source.HasFailed) return new Chip(href, null, on, source.Name, Ic.Check, Count: source.ReleaseCount);
        var why = source.ErrorKey switch
        {
            "acquisition_query_limit_reached" or "acquisition_limit_reached" or "acquisition_rate_limited" => "manual.failed.limit",
            "source_timeout" => "manual.failed.timeout",
            _ => "manual.failed.other",
        };
        return new Chip(href, null, on, MediaCards.Plain(_texts, why).Replace("{name}", source.Name, StringComparison.Ordinal), Ic.Alert, Tone: "danger");
    }

    private static void Standing(ref Html h, WantedSearchState state, int shown)
    {
        var sources = Fmt.Number(ref h, state.Sources.Count, 0);
        if (state.IsRunning) h.T("manual.searching", ("done", Fmt.Number(ref h, state.Sources.Count(source => !source.IsAsked), 0)), ("sources", sources));
        else if (shown < state.Releases.Count) h.T("manual.shown", ("shown", Fmt.Number(ref h, shown, 0)), ("count", Fmt.Number(ref h, state.Releases.Count, 0)));
        else h.T("manual.found", ("count", Fmt.Number(ref h, shown, 0)), ("sources", Fmt.Number(ref h, state.Sources.Count(source => !source.HasFailed), 0)));
        h.Gap();
        h.Text("·");
        h.Gap();
        h.Ago(state.StartedAt);
    }

    /// <summary>Opens the stream the page follows and lets the running searches speak on it.</summary>
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var hub = endpoints.ServiceProvider.GetRequiredService<LiveHub>();
        endpoints.ServiceProvider.GetRequiredService<WantedSearchRuns>().Changed += name => hub.PublishRegion(Topic(name), Region);
        endpoints.MapLiveStream(StreamStart + "{run}", DownloadsPage.Permission, call => Topic(call["run"]), [LiveValue.Check("run", WantedSearchRuns.IsName)]);
    }

    private static string Topic(string name) => "wanted-search:" + name;
}

/// <summary>
/// The manual search of one wanted title (<c>/admin/wanted/{id}/search/{unit}</c>, id = the wanted item, unit = the season, episode or volume, 0 for the whole title) as a window over the page it was asked from: the sources that serve the title with their state, the
/// filters and the releases as they arrive. A release goes to the queue or is started at once (<see cref="GrabWantedReleaseV1"/>, which looks it up again among the last searches of this title and refuses an id it does not know); one the
/// profile refuses is taken only by its own button, after a question. "Search again" asks the sources once more.
/// </summary>
[Budget(Calls = 4, Trips = 16)]
[Page(PathPattern, DownloadsPage.Permission, MaxBody = 16384)]
public sealed class ManualSearchPage(BaseSessionBridge bridge, ManualSearch search, GrabWantedReleaseV1 grab, IConfiguration configuration) : Page
{
    public const string PathPattern = "/admin/wanted/{id}/search/{unit}";
    private const string AgainAction = "again";

    /// <summary>The start of the address of a search; the id of the unit follows it (0: the whole title).</summary>
    public static string StartOf(long wantedItem) => "/admin/wanted/" + WorkActions.Id(wantedItem) + "/search/";

    public static string AddressOf(long wantedItem, long unit = 0) => StartOf(wantedItem) + WorkActions.Id(unit);

    internal static bool TryIds(PageContext c, out long wanted, out long unit) => WorkActions.TryIds(c, out wanted, out unit);

    public override async ValueTask Load(PageContext c)
    {
        if (c.Request.Method != "POST" && await search.LoadAsync(c) is { } error) c.Fail(error);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!TryIds(c, out var wanted, out _)) return PageResult.Fail(Error.NotFound("wanted_not_found", "No such title."));
        var action = form.Get(TableSelection<ReleaseRow>.ActionField);
        if (action == AgainAction) return await search.LoadAsync(c, again: true) is { } error ? PageResult.Fail(error) : PageResult.Render();
        if (action is not (ReleaseResults.QueueAction or ReleaseResults.StartAction or ReleaseResults.TakeAction)) return PageResult.Fail(Error.Invalid("invalid", "Unknown action."));
        if (c.Query("id") is not { } release || !ReleaseResults.IsId(release)) return PageResult.Fail(Error.Invalid("invalid", "No release chosen."));
        var next = RequestChecks.LocalOrNull(form.Get("next")) ?? AddressOf(wanted);
        // a preview reaches no download client
        if (PreviewMode.IsOn(configuration)) return PageResult.Redirect(next, "manual.hint.preview");
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            await grab.ExecuteAsync<GrabWantedReleaseResultV1>(new WantedItemParametersV1(wanted),
                new GrabWantedReleaseDataV1(release, overridesRejection: action == ReleaseResults.TakeAction, startsNow: action == ReleaseResults.StartAction), c.Ct);
        }
        catch (DataValidationException) { return PageResult.Redirect(next, "manual.hint.refused"); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("wanted_not_found", "No such title.")); }
        return PageResult.Redirect(next, action == ReleaseResults.StartAction ? "manual.hint.started" : "manual.hint.queued");
    }

    public override void Define(PageBody page)
    {
        page.Title("manual.title");
        if (search.Item is not { } item) return;
        var part = search.Place;
        var heading = part?.WorkUnitTypeId switch
        {
            null => "manual.heading",
            WorkUnitType.Season => "manual.heading_season",
            WorkUnitType.Episode => "manual.heading_episode",
            _ => "manual.heading_volume",
        };
        static string Number(decimal? number) => number?.ToString("0", CultureInfo.InvariantCulture) ?? "";
        (string, string)[] words = [("title", item.CanonicalTitle), ("season", Number(part?.ParentNumber ?? part?.Number)), ("unit", Number(part?.Number))];
        IComponent body = search.HasSources ? search.Live() : new EmptyState(Ic.Search, "manual.no_sources", "manual.no_sources_text", SourcesPage.Path, "search.open_sources", Ic.Right);
        IComponent[] again = search.HasSources ? [new PostButton(search.Path, "manual.again") { IconName = Ic.Refresh, Name = TableSelection<ReleaseRow>.ActionField, Value = AgainAction }] : [];
        page.AddDialog(new DialogCard(heading, WorkPage.Path + WorkActions.Id(item.WorkId), [body], again, [], 'w') { TitleValues = words });
    }
}

/// <summary>The sources and the releases of a running manual search, asked for again when a source has answered.</summary>
[Budget(Calls = 3, Trips = 12)]
[Part("/admin/wanted/{id}/releases/{unit}", DownloadsPage.Permission)]
public sealed class ManualSearchPart(ManualSearch search) : Part
{
    public override async ValueTask Load(PageContext c)
    {
        if (await search.LoadAsync(c) is { } error) c.Fail(error);
        else if (!search.HasSources) c.Fail(Error.NotFound("wanted_not_found", "No source serves this title."));
    }

    public override IComponent Define() => search.Content();
}
