using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Admin.Wanted.V1;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Admin.Wanted.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// The work page: the head of the title's own page with the keys of an administrator (search, search by hand, monitor, the title's page), the row of tabs and the Content tab: one fold card per season (series) or one for the volumes or tracks,
/// each saying what is missing, loading or still to come, with a table of its units. One frame for every media type. Files, History and Metadata still lead to the old host's work page, Markers to its markers page. Data: <see cref="ReadWorkManagementV1"/> as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
// one management read is several statements (facts, units, files, tracks, and editions or platforms for books and games)
[Budget(Calls = 2, Trips = 10)]
[Page(Path + "{id}", Permission)]
public sealed class WorkPage(BaseSessionBridge bridge, ReadWorkManagementV1 read, ReadWantedItemV1 readWanted, TextCatalog catalog) : Page
{
    public const string Path = "/works/";

    /// <summary>Only the base administrator (no other role names it); the backend then checks its own right for the mapped account.</summary>
    public const string Permission = "works.read";

    private WorkManagementV1? _work;
    private long? _wantedId;
    private bool _paused;
    private long _open;
    private int _after;
    private TextSet _texts = TextSet.Empty;

    public override async ValueTask Load(PageContext c)
    {
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) { c.Fail(Error.NotFound("work_not_found", "No such title.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _work = await read.ExecuteAsync<WorkManagementV1>(new WorkParametersV1(id), c.Ct); }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("work_not_found", "No such title.")); return; }
        // the title's own switch needs its state (paused or not); the unit rows have theirs
        _wantedId = _work.WantedItemId;
        if (_wantedId is { } wanted) _paused = (await readWanted.ExecuteAsync<WantedDetailsV1>(new WantedItemParametersV1(wanted), c.Ct)).IsPaused;
        _open = long.TryParse(c.Query("open"), NumberStyles.None, CultureInfo.InvariantCulture, out var open) ? open : 0;
        _after = Math.Clamp(c.QueryInt(WorkUnits.AfterField) ?? 0, 0, 100_000);
    }

    public override void Define(PageBody page)
    {
        if (_work is not { } work) { page.Title("work.title"); return; }
        var id = work.Id.ToString(CultureInfo.InvariantCulture);
        page.TitleOf(work.CanonicalTitle);
        page.Add(Head(work));
        page.Add(new Tabs("work.tabs",
            new NavLink(Path + id, "work.tab.content", true),
            new NavLink(OldTab(id, "Files"), "work.tab.files"),
            new NavLink(OldTab(id, "History"), "work.tab.history"),
            new NavLink("/Admin/Works/" + id + "/Markers", "work.tab.markers"),
            new NavLink(OldTab(id, "Metadata"), "work.tab.metadata")));
        foreach (var group in new WorkUnits(work, _wantedId, _texts).Groups(_open, _after)) page.Add(group);
        if (work.Units.Count == 0) page.Add(new EmptyState(Ic.Inbox, "work.no_units", "work.no_units_text"));
    }

    /// <summary>The tab of the old host's work page (its query value is the tab's name).</summary>
    internal static string OldTab(string id, string tab) => "/Admin/Works/" + id + "?Tab=" + tab;

    // ---- the head: the one of the title's own page, with the keys of an administrator ----

    private MediaHero Head(WorkManagementV1 work)
    {
        var searchable = _wantedId is not null;
        var on = searchable && !_paused;
        var keys = new List<IComponent>(3);
        if (_wantedId is { } wanted) keys.Add(new LinkButton(ManualSearchPage.AddressOf(wanted), "work.search_manual", ButtonKind.Neutral) { IconName = Ic.User });
        // the other steps of a title; editing is still the old page's metadata tab
        var id = WorkActions.Id(work.Id);
        MenuItem[] more =
        [
            MenuItem.Link("work.view", TitlePage.AddressOf(work.Id), Ic.Right),
            MenuItem.Post("work.refresh", Path + id + "/refresh", Ic.Refresh),
            MenuItem.Link("work.edit", OldTab(id, "Metadata"), Ic.Edit),
            MenuItem.Link("work.rematch", Rematch.AddressOf(work.Id), Ic.Search, dialog: true),
            MenuItem.Link("work.remove", WorkRemovePage.AddressOf(work.Id), Ic.Trash, danger: true, dialog: true),
        ];
        // a game is monitored by its platforms
        if (searchable || work.MediaTypeId != MediaType.Game) keys.Add(new PostSwitch(WorkActions.MonitorStart(work.Id) + "0", on, "work.col.monitored") { Key = true });
        return new MediaHero(work.CanonicalTitle, work.Overview ?? "")
        {
            Look = MediaHeroLook.Wide, Image = MediaCards.Image(work.BackdropUrl), Sources = MediaCards.Sources(work.BackdropUrl, MediaCards.BannerWidth),
            Poster = MediaCards.Image(work.PosterUrl, MediaCards.PosterWidth), PosterSources = MediaCards.Sources(work.PosterUrl, MediaCards.PosterWidth), SquarePoster = work.MediaTypeId == MediaType.Music,
            Tags = [.. Tags(work)], PrimaryPost = searchable ? new PostButton(WorkActions.SearchStart(work.Id) + "0", work.MediaTypeId == MediaType.Series ? "work.search_monitored" : "work.search") { Kind = ButtonKind.Primary, IconName = Ic.Search } : null,
            Actions = [.. keys], MenuItems = more, MenuUnfolds = true,
        };
    }

    private IEnumerable<MediaTag> Tags(WorkManagementV1 work)
    {
        yield return new MediaTag(MediaCards.KindWord(_texts, work.MediaTypeId, work.MediaSubtypeId));
        if (work.ReleaseYear is { } year) yield return new MediaTag(year.ToString(CultureInfo.InvariantCulture));
        if (work.MediaTypeId == MediaType.Series)
        {
            yield return new MediaTag(MediaCards.Fill(_texts, "work.head.seasons" + (work.SeasonCount == 1 ? ".one" : ".other"), work.SeasonCount));
            yield return new MediaTag(MediaCards.Fill(_texts, "work.head.episodes" + (work.EpisodeCount == 1 ? ".one" : ".other"), work.EpisodeCount));
        }

        yield return new MediaTag(MediaCards.Fill(_texts, "work.head.on_disk", Size(work.OnDiskBytes)));
        if (work.MissingCount > 0) yield return new MediaTag(MediaCards.Fill(_texts, "work.sum.missing" + (work.MissingCount == 1 ? ".one" : ".other"), work.MissingCount), Dot: MediaDot.Danger);
    }

    private string Size(long bytes)
    {
        Span<char> buffer = stackalloc char[Format.BufferSize];
        return new string(buffer[..Format.Bytes(buffer, bytes, _texts.Format)]);
    }

    internal static string KindKey(MediaType type) => type switch
    {
        MediaType.Movie => "work.kind.movie", MediaType.Series => "work.kind.series", MediaType.Book => "work.kind.book", MediaType.Music => "work.kind.music", _ => "work.kind.game",
    };
}
