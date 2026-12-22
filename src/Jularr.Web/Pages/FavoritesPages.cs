using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Collection.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Collection.V1;
using Jularr.Backend.Service.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The shared part of the favourites pages: the person's watchlist as one mixed grid (<see cref="FavoritesPage"/>, <c>/favorites</c>) or of one medium (<see cref="FavoritesKindPage"/>, <c>/favorites/{kind}</c>, the kind is the lower-case name of the
/// <see cref="MediaType"/>; an unknown one is 404). 48 to a page (<c>?page=</c>, an endless list by the base pager), sorted by <c>?sort=</c> (recent, title, year, progress; recent by default), filtered by <c>?progress=</c> (notstarted, inprogress, finished) and the search <c>?q=</c> (a part of a title),
/// as tiles or a list (<c>?view=list</c>, <c>?size=</c>). The row under the bar holds the person's collections: <c>?list=&lt;id&gt;</c> shows one (an unknown or foreign one is 404; a smart one is read-only).
/// The heart of a card is the door <see cref="FavoriteHeartPage"/>. The data is <see cref="ReadWatchlistV1"/> as the person's own account (<see cref="BaseSessionBridge"/>); with the module Library off the page says so.
/// </summary>
public abstract class FavoritesPageBase(BaseSessionBridge bridge, ReadWatchlistV1 read, ReadCollectionsV1 readCollections, ReadCollectionWorksV1 readCollectionWorks) : Page
{
    public const string Path = "/favorites";
    public const int PageSize = 48;

    private static readonly (string Slug, LibrarySortType Sort, string Key)[] Sorts =
    [
        ("recent", LibrarySortType.RecentlyAdded, "favorites.sort.recent"), ("title", LibrarySortType.Title, "favorites.sort.title"),
        ("year", LibrarySortType.Year, "favorites.sort.year"), ("progress", LibrarySortType.Progress, "favorites.sort.progress"),
    ];

    private static readonly (string Slug, ProgressStateType State, string Key)[] Progresses =
    [
        ("notstarted", ProgressStateType.NotStarted, "favorites.progress.notstarted"), ("inprogress", ProgressStateType.InProgress, "favorites.progress.inprogress"),
        ("finished", ProgressStateType.Finished, "favorites.progress.finished"),
    ];

    private MediaType? _kind;
    private int _number = 1;
    private int? _step;
    private bool _off, _more, _list;
    private string _sort = "recent", _progress = "", _q = "", _here = Path;
    private IReadOnlyList<LibraryItemV1> _items = [];
    private IReadOnlyList<CollectionV1>? _collections;     // null: the module Collections is off
    private CollectionV1? _collection;

    /// <summary>The kind as it stands in the address: the lower-case name of the medium.</summary>
    public static string Slug(MediaType type) => type.ToString().ToLowerInvariant();

    /// <summary>The medium of an address part; false for anything that is not one of the five.</summary>
    public static bool TryKind(string? slug, out MediaType type)
    {
        foreach (var candidate in Enum.GetValues<MediaType>()) if (string.Equals(Slug(candidate), slug, StringComparison.Ordinal)) { type = candidate; return true; }
        type = default;
        return false;
    }

    /// <summary>The address of the list: the kind's path and only what differs from the defaults.</summary>
    public static string Address(MediaType? kind, string sort = "recent", string progress = "", bool list = false, int? size = null, int page = 1, string q = "", long? collection = null)
    {
        var path = kind is { } type ? Path + "/" + Slug(type) : Path;
        var query = new List<string>();
        if (collection is { } id) query.Add("list=" + id.ToString(CultureInfo.InvariantCulture));
        if (q.Length > 0) query.Add("q=" + Uri.EscapeDataString(q));
        if (sort != "recent") query.Add("sort=" + sort);
        if (progress.Length > 0) query.Add("progress=" + progress);
        if (list) query.Add("view=list");
        if (size is { } step) query.Add("size=" + step.ToString(CultureInfo.InvariantCulture));
        if (page > 1) query.Add("page=" + page.ToString(CultureInfo.InvariantCulture));
        return query.Count == 0 ? path : path + "?" + string.Join('&', query);
    }

    public override async ValueTask Load(PageContext c)
    {
        if (c.Route("kind") is { } slug)
        {
            if (!TryKind(slug, out var type)) { c.Fail(Error.NotFound("favorites_kind_not_found", "No such kind.")); return; }
            _kind = type;
        }
        _here = c.Here;
        var number = c.QueryInt("page") ?? 1;
        _number = number is >= 1 and <= 10000 ? number : 1;
        _sort = Sorts.FirstOrDefault(x => x.Slug == c.Query("sort")).Slug ?? "recent";
        _progress = Progresses.FirstOrDefault(x => x.Slug == c.Query("progress")).Slug ?? "";
        _list = c.Query("view") == "list";
        _q = (c.Query("q") ?? "").Trim() is { Length: > 0 and <= 200 } q && !q.Any(char.IsControl) ? q : "";
        _step = MediaView.ReadSize(c.Query("size"));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            try { _collections = [.. await readCollections.ExecuteAsync<BaseDataList<CollectionV1>>(new CollectionsParametersV1(), c.Ct)]; }
            catch (SecurityException) { _collections = null; }
            if (c.Query("list") is { } wanted)
            {
                _collection = long.TryParse(wanted, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? _collections?.FirstOrDefault(x => x.Id == id) : null;
                if (_collection is null) { c.Fail(Error.NotFound("collection_not_found", "No such collection.")); return; }
            }
            var sort = Sorts.First(x => x.Slug == _sort).Sort;
            ProgressStateType? state = _progress.Length == 0 ? null : Progresses.First(x => x.Slug == _progress).State;
            MediaType[]? types = _kind is { } type ? [type] : null;
            var query = _q.Length > 0 ? _q : null;
            var result = _collection is { } shown
                ? await readCollectionWorks.ExecuteAsync<PageResult<LibraryItemV1>>(new CollectionWorksParametersV1(shown.Id, _number, PageSize, types, null, null, null, state, sort, query), c.Ct)
                : await read.ExecuteAsync<PageResult<LibraryItemV1>>(new ReadWatchlistParametersV1(_number, PageSize, types, null, null, null, state, sort, query), c.Ct);
            _items = result.Items;
            _more = result.Items.Count == PageSize;
        }
        catch (SecurityException) { _off = true; }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    public override void Define(PageBody page)
    {
        page.Title("favorites.title");
        page.WithoutHead().Add(new El(Tag.H1, new T("favorites.title")).Class("sr-only"));
        if (_off) { page.Add(new EmptyState("heart", "favorites.off", "favorites.off_text")); return; }
        var kind = _kind;
        long? list = _collection?.Id;
        string To(MediaType? k) => Address(k, _sort, _progress, _list, _step, q: _q, collection: list);
        page.TopBarSlot(new Compose((ref Html h) =>
        {
            var current = h.Plain(kind is { } shown ? DownloadViews.CategoryKey(shown) : "favorites.all");
            var items = new List<MenuItem> { MenuItem.Link("favorites.all", To(null), current: kind is null) };
            foreach (var other in Enum.GetValues<MediaType>()) items.Add(MenuItem.Link(DownloadViews.CategoryKey(other), To(other), current: kind == other));
            new MediaSwitch(current, [.. items]).Write(ref h);
        }));

        var action = Address(kind);
        var keep = new List<(string, string)>();
        if (list is { } held) keep.Add(("list", held.ToString(CultureInfo.InvariantCulture)));
        if (_sort != "recent") keep.Add(("sort", _sort));
        if (_progress.Length > 0) keep.Add(("progress", _progress));
        if (_list) keep.Add(("view", "list"));
        if (_step is { } kept) keep.Add(("size", kept.ToString(CultureInfo.InvariantCulture)));
        const string sheet = "favorites-filter";
        // the collections carry names of the person: base's tabs take only text keys, so they are chips under the bar
        page.Add(new MediaListBar(action, "favorites.lists", _collections is null ? [new NavLink(Address(kind), "favorites.all", true)] : [])
        {
            Keep = keep,
            FilterHref = FilterSheet.Opener(sheet),
            FilterCount = _progress.Length > 0 ? 1 : 0,
            SortFields = [.. Sorts.Select(x => new MediaSortField(x.Key, Address(kind, x.Slug, _progress, _list, _step, q: _q, collection: list), x.Slug == _sort))],
            View = new MediaView(_list ? MediaViewMode.List : MediaViewMode.Tiles, _step, Address(kind, _sort, _progress, false, _step, q: _q, collection: list), Address(kind, _sort, _progress, true, _step, q: _q, collection: list)),
            Query = _q,
        });
        var filterKeep = new List<(string, string)>();
        if (list is { } filtered) filterKeep.Add(("list", filtered.ToString(CultureInfo.InvariantCulture)));
        if (_sort != "recent") filterKeep.Add(("sort", _sort));
        if (_list) filterKeep.Add(("view", "list"));
        if (_step is { } step) filterKeep.Add(("size", step.ToString(CultureInfo.InvariantCulture)));
        if (_q.Length > 0) filterKeep.Add(("q", _q));
        page.Add(new FilterSheet(sheet, "favorites.filter.title", action,
            new FilterGroup("progress", "favorites.filter.progress", [.. Progresses.Select(x => new FilterOption(x.Slug, x.Key, x.Slug == _progress))], AnyKey: "favorites.filter.any"))
        {
            Keep = filterKeep,
            ResetHref = Address(kind, _sort, "", _list, _step, q: _q, collection: list),
        });
        if (_collections is { } collections)
            page.Add(new Chips("favorites.lists", [new Chip(Address(kind, _sort, _progress, _list, _step, q: _q), "favorites.all", list is null),
                .. collections.Select(x => new Chip(Address(kind, _sort, _progress, _list, _step, q: _q, collection: x.Id), null, x.Id == list, Text: x.Name))]));

        if (_items.Count == 0)
        {
            page.Add(_progress.Length > 0 || _q.Length > 0
                ? new EmptyState("heart", "favorites.no_match", "favorites.no_match_text", Address(kind, _sort, "", _list, _step, collection: list), "favorites.filter.reset", Ic.Refresh)
                : list is not null
                ? new EmptyState(Ic.Folder, "favorites.collection.empty", "favorites.collection.empty_text", Address(kind), "favorites.collection.to_all", "heart")
                : new EmptyState("heart", "favorites.empty", "favorites.empty_text", "/discover", "favorites.discover", Ic.Search));
            return;
        }
        page.Add(new Grid(_items, kind is null, _list, _step, _here));
        page.Add(new Pager(_more ? Address(kind, _sort, _progress, _list, _step, _number + 1, _q, list) : null));
    }

    // the cards need the texts, which exist only while writing
    private sealed class Grid(IReadOnlyList<LibraryItemV1> items, bool mixed, bool list, int? size, string here) : IComponent
    {
        public void Write(ref Html h)
        {
            var texts = h.Texts;     // a lambda cannot hold the ref parameter
            MediaHeart Heart(LibraryItemV1 x) => new(FavoriteHeartPage.Door(x.Id), x.IsWatchlisted, ("back", here));
            if (list)
            {
                new MediaItemList([.. items.Select(x => MediaCards.Item(x, texts, mixed, MediaCards.DetailsHref(x.Id), null, Heart(x)))]).Write(ref h);
                return;
            }
            new MediaRow([.. items.Select(x => MediaCards.Card(x, texts, mixed, MediaCards.DetailsHref(x.Id), null, Heart(x)))]) { Wrap = true, Size = size }.Write(ref h);
        }
    }
}

/// <summary>The favourites of every medium in one mixed grid.</summary>
[Page(Path, Permissions.Session), Budget(Trips = 5)]
public sealed class FavoritesPage(BaseSessionBridge bridge, ReadWatchlistV1 read, ReadCollectionsV1 collections, ReadCollectionWorksV1 works) : FavoritesPageBase(bridge, read, collections, works);

/// <summary>The favourites of one medium (<c>/favorites/movie</c>, <c>series</c>, <c>book</c>, <c>music</c>, <c>game</c>).</summary>
[Page(Path + "/{kind}", Permissions.Session), Budget(Trips = 5)]
public sealed class FavoritesKindPage(BaseSessionBridge bridge, ReadWatchlistV1 read, ReadCollectionsV1 collections, ReadCollectionWorksV1 works) : FavoritesPageBase(bridge, read, collections, works);

/// <summary>
/// The post door of the heart: puts a title into the person's favourites or takes it out (<c>liked</c> of the form, else of the query, which is how the undo of the toast posts), then back to the page it came from (<c>back</c>, a path of this server, else
/// <see cref="FavoritesPageBase.Path"/>) with "Removed from favourites" and an undo, or "Added to favourites".
/// </summary>
[Page(Start + "{id}", Permissions.Session, MaxBody = 1024, PostOnly = true), Budget(Trips = 4)]
public sealed class FavoriteHeartPage(BaseSessionBridge bridge, UpdateWatchlistV1 update) : Page
{
    public const string Start = FavoritesPageBase.Path + "/heart/";

    // a hint's link stays under 400 characters in all (the cookie), so a long address is dropped for the list
    private const int MaxBack = 200;

    public static string Door(long id) => Start + id.ToString(CultureInfo.InvariantCulture);

    /// <summary>Where the person goes back to: a path of this server, else the favourites.</summary>
    public static string Back(string? back) => RequestChecks.LocalOrNull(back) is { Length: <= MaxBack } local ? local : FavoritesPageBase.Path;

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("work_not_found", "No such title."));
        // the undo of the toast posts no fields (a field not sent is empty): then both come from the address
        string Sent(string name) => form.Get(name) is { Length: > 0 } value ? value : c.Query(name) ?? "";
        var liked = Sent(MediaHeart.Field) == "true";
        var back = Back(Sent("back"));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await update.ExecuteAsync<UpdateResult>(new WorkParametersV1(id), new UpdateWatchlistDataV1(liked), c.Ct); }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden("module_off", "The library is off.")); }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }
        if (liked) return PageResult.Redirect(back, "favorites.added");
        return PageResult.Redirect(back, "favorites.removed", null, new HintAction(Door(id) + "?liked=true&back=" + Uri.EscapeDataString(back), "favorites.undo", Post: true));
    }

    public override void Define(PageBody page) { }
}
