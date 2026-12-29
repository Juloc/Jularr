using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// Works, slice 1: every title of the library as one list that scrolls on. base's <see cref="FilterBar"/> with the search and one dropdown of media types, several at once, each with its count (only types that hold titles or are chosen; the counts follow the search), and per title its cover (this host's own
/// address only) or a letter, its name (a link to <see cref="WorkPage"/>), kind and year, a state chip and "View" (the user's details page). No paging: the list extends itself through <see cref="WorksMorePart"/> when its end comes near
/// (the <see cref="Pager"/> of base, with the real link "Load more" for a page without script). Data: <see cref="ReadWorksV1"/> and <see cref="ReadWorksSummaryV1"/> as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// A new title is found at the catalogs and added in a window over the list (<see cref="AddTitlePage"/>). Later: bulk actions in the dock, the sort menu.
/// </summary>
// the mapped account, one count per type (Anime, Manga and Light novels count apart from their parent types), the first rows
[Page(Path, WorkPage.Permission), Budget(Calls = 12, Trips = 12)]
public sealed class WorksPage(BaseSessionBridge bridge, ReadWorksV1 read, ReadWorksSummaryV1 readSummary) : Page
{
    public const string Path = "/works";

    private (string Key, int Count)[] _counts = [];
    private IReadOnlyList<WorkListItemV1> _items = [];
    private string[] _types = [];
    private string _q = "";
    private int _number = 1;

    public override async ValueTask Load(PageContext c)
    {
        _types = WorksList.Chosen(c);
        _q = (c.Query("q") ?? "").Trim();
        _number = Math.Clamp(c.QueryInt("page") ?? 1, 1, 100000);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        var counts = new List<(string, int)>();
        foreach (var kind in WorksList.Kinds)
            counts.Add((kind.Key, (await readSummary.ExecuteAsync<WorksSummaryV1>(new ReadWorksParametersV1(1, 1, kind.Types, kind.Subtypes, query: _q.Length == 0 ? null : _q), c.Ct)).TotalCount));
        _counts = [.. counts];
        _items = await WorksList.ReadAsync(read, _types, _q, _number, c.Ct);
    }

    public override void Define(PageBody page)
    {
        page.Title("works.title");
        page.Action(new LinkButton(AddTitlePage.Path, "works.add", ButtonKind.Primary) { IconName = Ic.Plus, Dialog = true });
        // the types that hold titles, and a chosen one even when the search leaves it empty
        var offered = _counts.Where(x => x.Count > 0 || _types.Contains(x.Key)).ToArray();
        page.Add(new Compose((ref Html h) =>
        {
            var rows = new CheckRow[offered.Length];
            for (var i = 0; i < offered.Length; i++)
                rows[i] = new CheckRow(offered[i].Key, null, _types.Contains(offered[i].Key), h.Plain("works.filter." + offered[i].Key) + " (" + offered[i].Count.ToString(CultureInfo.InvariantCulture) + ")");
            new FilterBar("works.bar", Path, [FilterItem.Multi("type", "works.type", rows)]) { SearchPlaceholderKey = "works.search", SearchValue = _q }.Write(ref h);
        }));
        if (_items.Count == 0)
        {
            page.Add(_types.Length > 0 || _q.Length > 0 ? ListFilters.NoMatches(Path) : new EmptyState(Ic.Book, "works.empty", "works.empty_text", AddTitlePage.Path, "works.add") { Dialog = true });
            return;
        }

        var more = _items.Count == WorksList.PageSize;
        page.Add(new Card(null, new RowList(_items.Select(WorksList.Row)), new Pager(more ? WorksList.Address(Path, _types, _q, _number + 1) : null) { Part = more ? WorksList.Address(WorksMorePart.Route, _types, _q, _number + 1) : null }) { Flush = true });
    }
}

/// <summary>The next titles of <see cref="WorksPage"/>, as one list with the titles and the next pager (the part the pager asks for when the end of the list comes near).</summary>
[Part(Route, WorkPage.Permission), Budget(Calls = 3, Trips = 3)]
public sealed class WorksMorePart(BaseSessionBridge bridge, ReadWorksV1 read) : Part
{
    public const string Route = "/works-more";

    private IReadOnlyList<WorkListItemV1> _items = [];
    private string[] _types = [];
    private string _q = "";
    private int _number = 2;

    public override async ValueTask Load(PageContext c)
    {
        _types = WorksList.Chosen(c);
        _q = (c.Query("q") ?? "").Trim();
        _number = Math.Clamp(c.QueryInt("page") ?? 2, 2, 100000);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _items = await WorksList.ReadAsync(read, _types, _q, _number, c.Ct);
    }

    public override IComponent Define()
    {
        var more = _items.Count == WorksList.PageSize;
        return new RowList([.. _items.Select(WorksList.Row), new Pager(more ? WorksList.Address(WorksPage.Path, _types, _q, _number + 1) : null) { Part = more ? WorksList.Address(Route, _types, _q, _number + 1) : null }]);
    }
}

/// <summary>What the page and its part share: the media types as the filter knows them, the address of a view, one read of the titles and one row.</summary>
internal static class WorksList
{
    public const int PageSize = 40;

    /// <summary>The kinds in the order of the filter: the key in the address and the texts, and what the service filters by (a type lists its titles without a subtype, a subtype lists its own across types).</summary>
    public static readonly (string Key, MediaType[] Types, MediaSubtype[] Subtypes)[] Kinds =
    [
        ("movie", [MediaType.Movie], []), ("series", [MediaType.Series], []), ("anime", [], [MediaSubtype.Anime]), ("book", [MediaType.Book], []),
        ("manga", [], [MediaSubtype.Manga]), ("lightnovel", [], [MediaSubtype.LightNovel]), ("music", [MediaType.Music], []), ("game", [MediaType.Game], []),
    ];

    /// <summary>The kinds chosen in the address (<c>type=movie&amp;type=anime</c>); none lists every title.</summary>
    public static string[] Chosen(PageContext c) => ListFilters.Chosen(c, "type", Kinds.Select(x => x.Key));

    /// <summary>The address of a view: without a filter, a search and on page 1 it is the bare address.</summary>
    public static string Address(string path, string[] types, string q, int page) =>
        ListFilters.Address(path, [.. types.Select(type => ("type", (string?)type)), ("q", q), ("page", page > 1 ? page.ToString(CultureInfo.InvariantCulture) : null)]);

    // several kinds are a union: each kind is types without a subtype or one subtype, and the service takes both lists with OR
    public static async Task<IReadOnlyList<WorkListItemV1>> ReadAsync(ReadWorksV1 read, string[] types, string q, int page, CancellationToken ct)
    {
        var chosen = Kinds.Where(x => types.Contains(x.Key)).ToArray();
        var parameters = new ReadWorksParametersV1(page, PageSize, [.. chosen.SelectMany(x => x.Types)], [.. chosen.SelectMany(x => x.Subtypes)], query: q.Length == 0 ? null : q);
        return (await read.ExecuteAsync<PageResult<WorkListItemV1>>(parameters, ct)).Items;
    }

    // the kind of a title: its subtype when it has one, else its type
    private static string KindKey(WorkListItemV1 item) => item.MediaSubtypeId is { } subtype ? subtype.ToString().ToLowerInvariant() : item.MediaTypeId.ToString().ToLowerInvariant();

    private static (string Key, string Tone) State(WorkListStatus status) => status switch
    {
        WorkListStatus.Available => ("works.state.on_disk", "ok"),
        WorkListStatus.Missing => ("works.state.missing", "fail"),
        WorkListStatus.Downloading => ("works.state.downloading", "wait"),
        _ => ("works.state.not_monitored", "paused"),
    };

    public static IComponent Row(WorkListItemV1 item) => new Compose((ref Html h) =>
    {
        var id = item.Id.ToString(CultureInfo.InvariantCulture);
        // a cover is shown only from this host's own address (the page's images are 'self' only); the picture loads when it comes into view
        var cover = new Avatar(item.CanonicalTitle) { Square = true, Image = item.PosterUrl is { } url && url.StartsWith("/api/v1/covers/", StringComparison.Ordinal) ? url : null };
        var title = new Compose((ref Html w) => { w.Open(Tag.A); w.Set(Attr.Href, WorkPage.Path + id); w.Text(item.CanonicalTitle); w.Close(Tag.A); });
        var line = new Compose((ref Html w) => { w.T("works.kind." + KindKey(item)); if (item.ReleaseYear is { } year) w.Text(" · " + year.ToString(CultureInfo.InvariantCulture)); });
        var (state, tone) = State(item.WorkListStatusId);
        // the state stands under the name and "View" is an icon (its name is its label), so a phone row keeps the width for the title (it broke letter by letter)
        new ListRow(cover, title, line, new LinkButton(TitlePage.Path + id, "works.view", ButtonKind.Quiet) { IconName = Ic.Eye, IconOnly = true, Mini = true }) { Extra = [new StateChip(state, tone)] }.Write(ref h);
    });
}
