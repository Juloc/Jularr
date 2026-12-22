using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Profile.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The shared part of the favourites pages: the person's watchlist as one mixed grid (<see cref="FavoritesPage"/>, <c>/favorites</c>) or of one medium (<see cref="FavoritesKindPage"/>, <c>/favorites/{kind}</c>, the kind is the lower-case name of the
/// <see cref="MediaType"/>; an unknown one is 404). 48 to a page (<c>?page=</c>, a link to the next ones), sorted by <c>?sort=</c> (recent, title, year, progress; recent by default), filtered by <c>?progress=</c> (notstarted, inprogress, finished) and the search <c>?q=</c> (a part of a title),
/// as tiles or a list (<c>?view=list</c>, <c>?size=</c>). The heart of a card is <see cref="FavoriteHearts"/>: a title taken out keeps its place, with an empty heart, until the page is opened again, so a wrong tap is undone by a second one. The data is <see cref="ReadWatchlistV1"/> as the person's own account (<see cref="BaseSessionBridge"/>); with the module Library off the page says so.
/// </summary>
public abstract class FavoritesPageBase(BaseSessionBridge bridge, ReadWatchlistV1 read, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile) : Page
{
    public const string Path = "/favorites";
    public const int PageSize = 48;

    // the service refuses an offset above PageRequest.MaximumOffset
    private const int LastPage = (int)(Jularr.Backend.Data.PageRequest.MaximumOffset / PageSize);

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
    private ReadProfileResultV1? _profile;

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
    public static string Address(MediaType? kind, string sort = "recent", string progress = "", bool list = false, int? size = null, int page = 1, string q = "")
    {
        var path = kind is { } type ? Path + "/" + Slug(type) : Path;
        var query = new List<string>();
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
        _number = Math.Clamp(number, 1, LastPage);
        _sort = Sorts.FirstOrDefault(x => x.Slug == c.Query("sort")).Slug ?? "recent";
        _progress = Progresses.FirstOrDefault(x => x.Slug == c.Query("progress")).Slug ?? "";
        _list = c.Query("view") == "list";
        _q = (c.Query("q") ?? "").Trim() is { Length: > 0 and <= 200 } q && !q.Any(char.IsControl) ? q : "";
        _step = MediaView.ReadSize(c.Query("size"));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            var sort = Sorts.First(x => x.Slug == _sort).Sort;
            ProgressStateType? state = _progress.Length == 0 ? null : Progresses.First(x => x.Slug == _progress).State;
            var result = await read.ExecuteAsync<PageResult<LibraryItemV1>>(
                new ReadWatchlistParametersV1(_number, PageSize, _kind is { } type ? [type] : null, null, null, null, state, sort, _q.Length > 0 ? _q : null, includeDetails: _list), c.Ct);
            _items = result.Items;
            var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            if (who.ProfileId is { } id && _items.Count > 0)
                try { _profile = await readProfile.ExecuteAsync<ReadProfileResultV1>(new ReadProfileParametersV1(id), c.Ct); }
                catch (SecurityException) { /* no right to the profile: no language flags */ }
            _more = result.Items.Count == PageSize && _number < LastPage;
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
        string To(MediaType? k) => Address(k, _sort, _progress, _list, _step, q: _q);
        page.TopBarSlot(new Compose((ref Html h) =>
        {
            var current = h.Plain(kind is { } shown ? DownloadViews.CategoryKey(shown) : "favorites.all");
            var items = new List<MenuItem> { MenuItem.Link("favorites.all", To(null), current: kind is null) };
            foreach (var other in Enum.GetValues<MediaType>()) items.Add(MenuItem.Link(DownloadViews.CategoryKey(other), To(other), current: kind == other));
            new MediaSwitch(current, [.. items]).Write(ref h);
        }));

        var action = Address(kind);
        var keep = new List<(string, string)>();
        if (_sort != "recent") keep.Add(("sort", _sort));
        if (_progress.Length > 0) keep.Add(("progress", _progress));
        if (_list) keep.Add(("view", "list"));
        if (_step is { } kept) keep.Add(("size", kept.ToString(CultureInfo.InvariantCulture)));
        const string sheet = "favorites-filter";
        page.Add(new MediaListBar(action, "favorites.lists")
        {
            TopBarSearch = true,
            Keep = keep,
            FilterHref = FilterSheet.Opener(sheet),
            FilterCount = _progress.Length > 0 ? 1 : 0,
            SortFields = [.. Sorts.Select(x => new MediaSortField(x.Key, Address(kind, x.Slug, _progress, _list, _step, q: _q), x.Slug == _sort))],
            View = new MediaView(_list ? MediaViewMode.List : MediaViewMode.Tiles, _step, Address(kind, _sort, _progress, false, _step, q: _q), Address(kind, _sort, _progress, true, _step, q: _q)),
            Query = _q.Length > 0 ? _q : null,
        });
        var filterKeep = new List<(string, string)>();
        if (_sort != "recent") filterKeep.Add(("sort", _sort));
        if (_list) filterKeep.Add(("view", "list"));
        if (_step is { } step) filterKeep.Add(("size", step.ToString(CultureInfo.InvariantCulture)));
        if (_q.Length > 0) filterKeep.Add(("q", _q));
        page.Add(new FilterSheet(sheet, "favorites.filter.title", action,
            new FilterGroup("progress", "favorites.filter.progress", [.. Progresses.Select(x => new FilterOption(x.Slug, x.Key, x.Slug == _progress))], AnyKey: "favorites.filter.any"))
        {
            Keep = filterKeep,
            ResetHref = Address(kind, _sort, "", _list, _step, q: _q),
        });

        if (_items.Count == 0)
        {
            page.Add(_progress.Length > 0 || _q.Length > 0
                ? new EmptyState("heart", "favorites.no_match", "favorites.no_match_text", Address(kind, _sort, "", _list, _step), "favorites.filter.reset", Ic.Refresh)
                : new EmptyState("heart", "favorites.empty", "favorites.empty_text", "/discover", "favorites.discover", Ic.Search));
            return;
        }
        page.Add(new Grid(_items, kind is null, _list, _step, _here, _profile)).Add(FavoriteHearts.Script);
        page.Add(new Pager(_more ? Address(kind, _sort, _progress, _list, _step, _number + 1, _q) : null));
    }

    // the cards need the texts, which exist only while writing
    private sealed class Grid(IReadOnlyList<LibraryItemV1> items, bool mixed, bool list, int? size, string here, ReadProfileResultV1? profile) : IComponent
    {
        public void Write(ref Html h)
        {
            var texts = h.Texts;     // a lambda cannot hold the ref parameter
            LanguageFlag[] Flags(LibraryItemV1 x) => MediaCards.Languages(x.AudioLanguages, x.SubtitleLanguages, profile?.FirstContentLanguage, profile?.SecondContentLanguage);
            if (list)
            {
                new MediaItemList([.. items.Select(x => MediaCards.Item(x, texts, mixed, MediaCards.DetailsHref(x.Id), Flags(x), FavoriteHearts.Of(x, here)))]).Write(ref h);
                return;
            }
            new MediaRow([.. items.Select(x => MediaCards.Card(x, texts, mixed, MediaCards.DetailsHref(x.Id), Flags(x), FavoriteHearts.Of(x, here)))]) { Wrap = true, Size = size }.Write(ref h);
        }
    }
}

/// <summary>The favourites of every medium in one mixed grid.</summary>
[Page(Path, Permissions.Session), Budget(Calls = 4, Trips = 10, Kb = 250)]
public sealed class FavoritesPage(BaseSessionBridge bridge, ReadWatchlistV1 read, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile) : FavoritesPageBase(bridge, read, authentication, readProfile);

/// <summary>The favourites of one medium (<c>/favorites/movie</c>, <c>series</c>, <c>book</c>, <c>music</c>, <c>game</c>).</summary>
[Page(Path + "/{kind}", Permissions.Session), Budget(Calls = 4, Trips = 10, Kb = 250)]
public sealed class FavoritesKindPage(BaseSessionBridge bridge, ReadWatchlistV1 read, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile) : FavoritesPageBase(bridge, read, authentication, readProfile);

/// <summary>
/// The post door of the heart: puts a title into the person's favourites or takes it out (<c>liked</c> of the form, else of the query, which is how the undo of the toast posts), then back to the page it came from (<c>back</c>, a path of this server, else
/// <see cref="FavoritesPageBase.Path"/>) with "Removed from favourites" and an undo, or "Added to favourites"; without a toast for the script of <see cref="FavoriteHearts"/> (<c>quiet=1</c>).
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
        // the script of the hearts shows the new state itself: no toast is kept for the next page
        if (form.Get("quiet") == "1") return PageResult.Redirect(back);
        if (liked) return PageResult.Redirect(back, "favorites.added");
        return PageResult.Redirect(back, "favorites.removed", null, new HintAction(Door(id) + "?liked=true&back=" + Uri.EscapeDataString(back), "favorites.undo", Post: true));
    }

    public override void Define(PageBody page) { }
}
