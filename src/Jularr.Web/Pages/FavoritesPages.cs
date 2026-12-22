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
/// <see cref="MediaType"/>; an unknown one is 404). 48 to a page (<c>?page=</c>, a link to the next ones), sorted by <c>?sort=</c> (recent, title, year, progress; recent by default), filtered by <c>?progress=</c> (notstarted, inprogress, finished) and the search <c>?q=</c> (a part of a title),
/// as tiles or a list (<c>?view=list</c>, <c>?size=</c>). The row under the bar holds the person's collections: <c>?list=&lt;id&gt;</c> shows one (an unknown or foreign one is 404; a smart one is read-only), <c>?list=new</c> creates one and <c>&amp;rename=1</c> renames it; the page posts these forms to itself. <c>?sel=1</c> puts check boxes on the cards: the ticked titles (at most 200 ids of the form) go into a collection or are taken out of the favourites, inside a collection out of that collection.
/// The heart of a card is the door <see cref="FavoriteHeartPage"/>. The data is <see cref="ReadWatchlistV1"/> as the person's own account (<see cref="BaseSessionBridge"/>); with the module Library off the page says so.
/// </summary>
public abstract class FavoritesPageBase(BaseSessionBridge bridge, ReadWatchlistV1 read, ReadCollectionsV1 readCollections, ReadCollectionWorksV1 readCollectionWorks, CreateCollectionV1 create, UpdateCollectionV1 update,
    AddCollectionWorkV1 addWork, RemoveCollectionWorkV1 removeWork, UpdateWatchlistV1 watchlist) : Page
{
    public const string Path = "/favorites";
    public const int PageSize = 48;
    public const int MaxSelected = 200;

    // the service refuses an offset above PageRequest.MaximumOffset
    private const int LastPage = (int)(PageRequest.MaximumOffset / PageSize);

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
    private bool _creating, _renaming, _selecting;
    private long[]? _choosing;     // the ticked titles while the person picks the collection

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
    public static string Address(MediaType? kind, string sort = "recent", string progress = "", bool list = false, int? size = null, int page = 1, string q = "", long? collection = null, bool select = false)
    {
        var path = kind is { } type ? Path + "/" + Slug(type) : Path;
        var query = new List<string>();
        if (collection is { } id) query.Add("list=" + id.ToString(CultureInfo.InvariantCulture));
        if (q.Length > 0) query.Add("q=" + Uri.EscapeDataString(q));
        if (sort != "recent") query.Add("sort=" + sort);
        if (progress.Length > 0) query.Add("progress=" + progress);
        if (list) query.Add("view=list");
        if (size is { } step) query.Add("size=" + step.ToString(CultureInfo.InvariantCulture));
        if (select) query.Add("sel=1");
        if (page > 1) query.Add("page=" + page.ToString(CultureInfo.InvariantCulture));
        return query.Count == 0 ? path : path + "?" + string.Join('&', query);
    }

    public override async ValueTask Load(PageContext c)
    {
        if (await Read(c) is { } failed) c.Fail(failed);
    }

    // the data of a visit, and what a post checks before it writes anything
    private async Task<Error?> Read(PageContext c)
    {
        if (c.Route("kind") is { } slug)
        {
            if (!TryKind(slug, out var type)) return Error.NotFound("favorites_kind_not_found", "No such kind.");
            _kind = type;
        }
        _here = c.Here;
        var number = c.QueryInt("page") ?? 1;
        _number = Math.Clamp(number, 1, LastPage);
        _sort = Sorts.FirstOrDefault(x => x.Slug == c.Query("sort")).Slug ?? "recent";
        _progress = Progresses.FirstOrDefault(x => x.Slug == c.Query("progress")).Slug ?? "";
        _list = c.Query("view") == "list";
        _q = (c.Query("q") ?? "").Trim() is { Length: > 0 and <= 200 } q && !q.Any(char.IsControl) ? q : "";
        _step = MediaView.ReadSize(c.Query("size"));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return Error.Forbidden("no_account");
        try
        {
            try { _collections = [.. await readCollections.ExecuteAsync<BaseDataList<CollectionV1>>(new CollectionsParametersV1(), c.Ct)]; }
            catch (SecurityException) { _collections = null; }
            if (c.Query("list") is { } wanted)
            {
                _creating = wanted == "new" && _collections is not null;
                if (_creating) return null;
                _collection = long.TryParse(wanted, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? _collections?.FirstOrDefault(x => x.Id == id) : null;
                if (_collection is null) return Error.NotFound("collection_not_found", "No such collection.");
                _renaming = !_collection.IsSmart && c.Query("rename") == "1";
            }
            _selecting = _collection is not { IsSmart: true } && c.Query("sel") == "1";
            var sort = Sorts.First(x => x.Slug == _sort).Sort;
            ProgressStateType? state = _progress.Length == 0 ? null : Progresses.First(x => x.Slug == _progress).State;
            MediaType[]? types = _kind is { } type ? [type] : null;
            var query = _q.Length > 0 ? _q : null;
            var result = _collection is { } shown
                ? await readCollectionWorks.ExecuteAsync<PageResult<LibraryItemV1>>(new CollectionWorksParametersV1(shown.Id, _number, PageSize, types, null, null, null, state, sort, query), c.Ct)
                : await read.ExecuteAsync<PageResult<LibraryItemV1>>(new ReadWatchlistParametersV1(_number, PageSize, types, null, null, null, state, sort, query), c.Ct);
            _items = result.Items;
            _more = result.Items.Count == PageSize && _number < LastPage;
        }
        catch (SecurityException) { _off = true; }
        catch (UnauthorizedAccessException) { return Error.Forbidden("no_account"); }
        return null;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (await Read(c) is { } failed) return PageResult.Fail(failed);
        if (_off) return PageResult.Fail(Error.Forbidden("module_off", "The library is off."));
        long[] ids = [];
        if (form.Get("do") is "set" or "add" or "remove")
        {
            if (_collection is { IsSmart: true }) return PageResult.Fail(Error.Forbidden("read_only", "A smart collection is read-only."));
            var sent = form.GetAll("id");
            if (sent.Count > MaxSelected) return PageResult.Again(new Error(ErrorKind.Invalid, "too_many", "Too many titles.", TextKey: "favorites.err.too_many"));
            ids = [.. sent.Select(x => long.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0).Distinct()];
            if (ids.Any(x => x <= 0)) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        }
        // where a step on the ticked titles goes back to
        var back = Address(_kind, _sort, _progress, _list, _step, q: _q, collection: _collection?.Id);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            switch (form.Get("do"))
            {
                case "set" or "add" or "remove" when ids.Length == 0:
                    return PageResult.Redirect(back);
                case "set" when _collections is not null:
                    _choosing = ids;
                    return PageResult.Render();
                case "add":
                    var target = _collections?.FirstOrDefault(x => !x.IsSmart && x.Id.ToString(CultureInfo.InvariantCulture) == form.Get("collection"));
                    if (target is null) return PageResult.Fail(Error.NotFound("collection_not_found", "No such collection."));
                    foreach (var id in ids) await addWork.ExecuteAsync<UpdateResult>(new CollectionWorkParametersV1(target.Id, id), default(NoData), c.Ct);
                    return PageResult.Redirect(back, "favorites.collection.added");
                case "remove":
                    foreach (var id in ids)
                    {
                        if (_collection is { } from) await removeWork.ExecuteAsync<UpdateResult>(new CollectionWorkParametersV1(from.Id, id), default(NoData), c.Ct);
                        else await watchlist.ExecuteAsync<UpdateResult>(new WorkParametersV1(id), new UpdateWatchlistDataV1(false), c.Ct);
                    }
                    return PageResult.Redirect(back, _collection is null ? "favorites.removed" : "favorites.collection.removed");
                case "create" when _creating:
                    var made = await create.ExecuteAsync<CreateCollectionResultV1>(new CollectionsParametersV1(), new CreateCollectionDataV1(form.Get("name"), false), c.Ct);
                    return PageResult.Redirect(Address(_kind, collection: made.Id), "favorites.collection.created");
                // never a smart one: a rename without its filters would empty them
                case "rename" when _collection is { IsSmart: false } named:
                    if (!long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0) break;
                    await update.ExecuteAsync<UpdateResult>(new CollectionParametersV1(named.Id), new UpdateCollectionDataV1(form.Get("name"), version), c.Ct);
                    return PageResult.Redirect(Address(_kind, collection: named.Id), "favorites.collection.renamed");
            }
        }
        catch (DataValidationException e)
        {
            if (string.Equals(e.Field, "Name", StringComparison.OrdinalIgnoreCase))
                return PageResult.ShowAgain(new Error(ErrorKind.Invalid, e.Code, "The name was not accepted.", new Dictionary<string, string> { ["name"] = e.Code }));
            return PageResult.Again(new Error(ErrorKind.Invalid, e.Code, "The collection was not saved.", TextKey: e.Code == "outdated_version" ? "favorites.err.outdated_version" : "err.failed"));
        }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden("module_off", "Collections are off.")); }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("not_found", "No such title or collection.")); }
        return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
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

        if (_collections is { } collections)
            page.Add(new Chips("favorites.lists", [new Chip(Address(kind, _sort, _progress, _list, _step, q: _q), "favorites.all", list is null),
                .. collections.Select(x => new Chip(Address(kind, _sort, _progress, _list, _step, q: _q, collection: x.Id), null, x.Id == list, Text: x.Name)),
                new Chip(Address(kind) + "?list=new", "favorites.collection.new", _creating, IconName: Ic.Plus, Add: true)]));
        if (_creating) { page.Add(NameForm("create", Address(kind) + "?list=new", "favorites.collection.create", "", Address(kind))); return; }
        var own = _collection is { IsSmart: false } mine ? mine : null;
        if (own is not null && _renaming) { page.Add(NameForm("rename", Address(kind, collection: own.Id) + "&rename=1", "favorites.collection.save", own.Name, Address(kind, collection: own.Id), ("version", own.Version.ToString(CultureInfo.InvariantCulture)))); return; }
        var here = Address(kind, _sort, _progress, _list, _step, q: _q, collection: list);
        var selection = Address(kind, _sort, _progress, _list, _step, q: _q, collection: list, select: true);
        CollectionV1[] targets = [.. (_collections ?? []).Where(x => !x.IsSmart)];
        if (_choosing is { } chosen)
        {
            page.Add(new Base.Ui.Form(selection, [.. chosen.Select(x => (IComponent)new HiddenField("id", x.ToString(CultureInfo.InvariantCulture))),
                new FormSelect("collection", "favorites.collection.pick", Form, [.. targets.Select(x => new Choice(x.Id.ToString(CultureInfo.InvariantCulture), "", Text: x.Name))]),
                new Button("favorites.collection.add", ButtonKind.Primary) { Name = "do", Value = "add" }, new LinkButton(selection, "common.cancel", ButtonKind.Quiet)]));
            return;
        }

        // the page's actions stand in the top bar, never loose in the content; while selecting the pill counts the ticked cards
        var actions = new List<IComponent>();
        if (_selecting) actions.Add(new LinkButton(here, "favorites.select.done", ButtonKind.Quiet));
        else
        {
            if (_items.Count > 0 && _collection is not { IsSmart: true }) actions.Add(new LinkButton(selection, "favorites.select", ButtonKind.Quiet) { IconName = Ic.Check });
            if (own is not null) actions.AddRange([
                new LinkButton(Address(kind, collection: own.Id) + "&rename=1", "favorites.collection.rename", ButtonKind.Quiet) { IconName = Ic.Edit },
                new LinkButton(FavoriteCollectionDeletePage.Door(own.Id), "favorites.collection.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash }]);
        }
        if (actions.Count > 0)
            page.Add(new ActionBar(null, null, [.. actions])
            {
                Pill = true, SelectionForm = _selecting ? "fav-sel" : null,
                SelectionActions = _selecting ? [.. Steps(targets.Length > 0, "fav-sel")] : null,
            });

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
        if (_items.Count == 0)
        {
            page.Add(_progress.Length > 0 || _q.Length > 0
                ? new EmptyState("heart", "favorites.no_match", "favorites.no_match_text", Address(kind, _sort, "", _list, _step, collection: list), "favorites.filter.reset", Ic.Refresh)
                : list is not null
                ? new EmptyState(Ic.Folder, "favorites.collection.empty", "favorites.collection.empty_text", Address(kind), "favorites.collection.to_all", "heart")
                : new EmptyState("heart", "favorites.empty", "favorites.empty_text", "/discover", "favorites.discover", Ic.Search));
            return;
        }
        if (_selecting)
            // without a script there is no selection bar: then the form has the buttons itself
            page.Add(new Base.Ui.Form(selection, new Grid(_items, kind is null, false, _step, _here, true), new El(Tag.Noscript, [.. Steps(targets.Length > 0, null)])) { Id = "fav-sel", Layout = "" });
        else page.Add(new Grid(_items, kind is null, _list, _step, _here));
        page.Add(new Pager(_more ? Address(kind, _sort, _progress, _list, _step, _number + 1, _q, list, _selecting) : null));
    }

    // the steps on the ticked titles
    private static IEnumerable<IComponent> Steps(bool toCollection, string? form)
    {
        if (toCollection) yield return new Button("favorites.select.to_collection", ButtonKind.Tonal) { IconName = Ic.Folder, FormId = form, Name = "do", Value = "set" };
        yield return new Button("favorites.select.remove", ButtonKind.Danger) { IconName = "heart", FormId = form, Name = "do", Value = "remove" };
    }

    private Base.Ui.Form NameForm(string step, string action, string button, string start, string cancel, params (string Name, string Value)[] fields) =>
        new(action, [new HiddenField("do", step), .. fields.Select(x => (IComponent)new HiddenField(x.Name, x.Value)),
            new FormControl("name", "favorites.collection.name", Form, maxLength: 200, start: start).Required(),
            new Button(button, ButtonKind.Primary), new LinkButton(cancel, "common.cancel", ButtonKind.Quiet)]) { Id = "fav-name" };

    // the cards need the texts, which exist only while writing
    private sealed class Grid(IReadOnlyList<LibraryItemV1> items, bool mixed, bool list, int? size, string here, bool selecting = false) : IComponent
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
            new MediaRow([.. items.Select(x => MediaCards.Card(x, texts, mixed, MediaCards.DetailsHref(x.Id), null, selecting ? null : Heart(x), selecting))]) { Wrap = true, Size = size }.Write(ref h);
        }
    }
}

/// <summary>The favourites of every medium in one mixed grid.</summary>
[Page(Path, Permissions.Session, MaxBody = 16384), Budget(Trips = 5)]
public sealed class FavoritesPage(BaseSessionBridge bridge, ReadWatchlistV1 read, ReadCollectionsV1 collections, ReadCollectionWorksV1 works, CreateCollectionV1 create, UpdateCollectionV1 update,
    AddCollectionWorkV1 add, RemoveCollectionWorkV1 remove, UpdateWatchlistV1 watchlist) : FavoritesPageBase(bridge, read, collections, works, create, update, add, remove, watchlist);

/// <summary>The favourites of one medium (<c>/favorites/movie</c>, <c>series</c>, <c>book</c>, <c>music</c>, <c>game</c>).</summary>
[Page(Path + "/{kind}", Permissions.Session, MaxBody = 16384), Budget(Trips = 5)]
public sealed class FavoritesKindPage(BaseSessionBridge bridge, ReadWatchlistV1 read, ReadCollectionsV1 collections, ReadCollectionWorksV1 works, CreateCollectionV1 create, UpdateCollectionV1 update,
    AddCollectionWorkV1 add, RemoveCollectionWorkV1 remove, UpdateWatchlistV1 watchlist) : FavoritesPageBase(bridge, read, collections, works, create, update, add, remove, watchlist);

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

/// <summary>The question before a collection is deleted (its titles stay favourites), then the delete itself. A smart, foreign or unknown collection is 404.</summary>
[Page(FavoritesPageBase.Path + "/collections/{id}/delete", Permissions.Session, MaxBody = 1024), Budget(Trips = 4)]
public sealed class FavoriteCollectionDeletePage(BaseSessionBridge bridge, ReadCollectionsV1 read, DeleteCollectionV1 delete) : Page
{
    private CollectionV1? _collection;

    public static string Door(long id) => FavoritesPageBase.Path + "/collections/" + id.ToString(CultureInfo.InvariantCulture) + "/delete";

    public override async ValueTask Load(PageContext c)
    {
        if (await Find(c) is { } failed) c.Fail(failed);
    }

    private async Task<Error?> Find(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return Error.Forbidden("no_account");
        try
        {
            if (long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                _collection = (await read.ExecuteAsync<BaseDataList<CollectionV1>>(new CollectionsParametersV1(), c.Ct)).FirstOrDefault(x => x.Id == id && !x.IsSmart);
        }
        catch (SecurityException) { return Error.Forbidden("module_off", "Collections are off."); }
        return _collection is null ? Error.NotFound("collection_not_found", "No such collection.") : null;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (await Find(c) is { } failed) return PageResult.Fail(failed);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await delete.ExecuteAsync<UpdateResult>(new CollectionParametersV1(_collection!.Id), default(NoData), c.Ct); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("collection_not_found", "No such collection.")); }
        return PageResult.Redirect(FavoritesPageBase.Path, "favorites.collection.deleted");
    }

    public override void Define(PageBody page)
    {
        var back = FavoritesPageBase.Path + "?list=" + _collection!.Id.ToString(CultureInfo.InvariantCulture);
        page.Title("favorites.collection.delete").Back(back);
        page.Add(new Confirm("favorites.collection.delete", "favorites.collection.delete_text", "name", _collection.Name, "favorites.collection.delete", Door(_collection.Id), back) { IconName = Ic.Trash });
    }
}
