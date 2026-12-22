using System.Globalization;
using System.Net;
using System.Security;
using System.Text;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Discover.V1;
using Jularr.Backend.Service.User.Library.V1;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Profile.V1;

namespace Jularr.Web.Pages;

/// <summary>The stored lists of one medium: the service's scope name and the type its catalog titles have.</summary>
public sealed record DiscoverMedium(LibraryKind Kind, string Scope, MediaType Type, MediaSubtype? Subtype)
{
    private static DiscoverMedium Of(string key, string scope, MediaType type, MediaSubtype? subtype = null) => new(LibraryKind.All.First(k => k.Key == key), scope, type, subtype);

    public static readonly IReadOnlyList<DiscoverMedium> All =
    [
        Of("filme", "movies", MediaType.Movie), Of("serien", "series", MediaType.Series), Of("anime", "anime", MediaType.Series, MediaSubtype.Anime),
        Of("manga", "manga", MediaType.Book, MediaSubtype.Manga), Of("lightnovels", "lightnovels", MediaType.Book, MediaSubtype.LightNovel), Of("buecher", "books", MediaType.Book),
        Of("musik", "music", MediaType.Music), Of("spiele", "games", MediaType.Game),
    ];

    /// <summary>The media "Alles" mixes, as the old start page chose one list per way of using media (watch, anime and manga, read, hear, play).</summary>
    public static readonly IReadOnlyList<DiscoverMedium> Mix = [.. new[] { "movies", "anime", "books", "music", "games" }.Select(scope => All.First(m => m.Scope == scope))];

    /// <summary>The list that says what is in demand now: music and games have no trending list.</summary>
    public DiscoverFeedType TopFeed => Type is MediaType.Music or MediaType.Game ? DiscoverFeedType.Popular : DiscoverFeedType.Trending;
}

/// <summary>A stored title of Discover: of a list a film or series (<see cref="Item"/>) or a title of another catalog (<see cref="Catalog"/>), or a search hit (<see cref="Hit"/>).</summary>
public sealed record DiscoverTitle(DiscoverMedium Medium, DiscoverItemV1? Item, DiscoverCatalogItemV1? Catalog, DiscoverSuggestionV1? Hit = null)
{
    public long WorkId => Item?.WorkId ?? Catalog?.WorkId ?? Hit!.WorkId;

    public static IEnumerable<DiscoverTitle> Of(DiscoverMedium medium, IReadOnlyList<DiscoverItemV1> items, IReadOnlyList<DiscoverCatalogItemV1> catalog) =>
        items.Select(x => new DiscoverTitle(medium, x, null)).Concat(catalog.Select(x => new DiscoverTitle(medium, null, x)));

    /// <summary>One title of each list in turn, so a mixed row does not start with one medium only; a title stands once.</summary>
    public static IReadOnlyList<DiscoverTitle> Interleave(IReadOnlyList<IReadOnlyList<DiscoverTitle>> lists) =>
        [.. Enumerable.Range(0, lists.Count == 0 ? 0 : lists.Max(l => l.Count)).SelectMany(at => lists.Where(l => l.Count > at).Select(l => l[at])).DistinctBy(t => t.WorkId)];
}

/// <summary>
/// The person's start page: <c>/discover</c> (every medium mixed) and <c>/discover/{kind}</c>: a hero, then "continue", the top ten of today, the watchlist, the newest titles of the library and what is trending.
/// <c>?list=trend|top|neu</c> is one stored list as a grid; the shelves service answers one batch per list and does not page. <c>?q=</c> (two letters or more) shows the hits among the titles Discover keeps.
/// The list, the view and the size of the cards live in base's <see cref="MediaListBar"/> and in the address.
/// It reads only what is stored (the library, progress, the watchlist and the lists background jobs keep) and never asks a provider while the page loads; a list nobody stored is not shown.
/// With <c>?view=liste</c> every row is the first four as a list.
/// </summary>
public abstract class DiscoverBase(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadDiscoverShelvesV1 readShelves, ReadDiscoverTasteV1 readTaste,
    ReadContinueV1 readContinue, ReadWatchlistV1 readWatchlist, ReadLibraryV1 readLibrary, ReadWorkAvailabilityStatesV1 readStates, SuggestDiscoverV1 suggest, TextCatalog catalog) : Page
{
    public const string Route = "/discover";
    private const int Heroes = 4, Top = 10, RowLength = 20;

    private LibraryKind? _kind;
    private string? _name;
    private bool _list;
    private int? _size;
    private string _query = "";
    private TextSet _texts = TextSet.Empty;
    private IReadOnlyList<DiscoverTitle> _hero = [], _trending = [], _titles = [];
    private IReadOnlyList<ContinueItemV1> _started = [];
    private IReadOnlyList<LibraryItemV1> _watchlist = [], _recent = [];
    private Dictionary<long, WorkAvailabilityStateV1> _states = [];
    private string? _first, _second;

    private string Path => _kind is null ? Route : Route + "/" + _kind.Key;

    // the tabs beside "for you": the address word, the text and the feeds a medium's list may be (a medium has at most one of them)
    private static readonly (string Name, string TextKey, DiscoverFeedType[] Feeds)[] Lists =
    [
        ("trend", "explore.list.trend", [DiscoverFeedType.Trending, DiscoverFeedType.Popular]),
        ("top", "explore.list.top", [DiscoverFeedType.Top, DiscoverFeedType.Top100]),
        ("neu", "explore.list.new", [DiscoverFeedType.New]),
    ];

    // one letter is no search yet
    private bool Searching => _query.Length >= 2;

    private IEnumerable<(string Name, string Value)> Pairs(string? name, bool list)
    {
        if (name is not null) yield return ("list", name);
        if (list) yield return ("view", "liste");
    }

    private string Href(string? name, bool? list = null, string search = "")
    {
        var pairs = Pairs(name, list ?? _list).ToList();
        if (_size is { } size) pairs.Add(("size", size.ToString(CultureInfo.InvariantCulture)));
        if (search.Length > 0) pairs.Add(("q", search));
        return pairs.Count == 0 ? Path : Path + "?" + string.Join('&', pairs.Select(p => p.Name + "=" + Uri.EscapeDataString(p.Value)));
    }

    protected async ValueTask LoadKind(PageContext c, LibraryKind? kind)
    {
        _kind = kind;
        _list = c.Query("view") == "liste";
        _name = Lists.FirstOrDefault(l => l.Name == c.Query("list")).Name;
        _size = MediaView.ReadSize(c.Query("size"));
        var query = new string([.. (c.Query("q") ?? "").Where(ch => !char.IsControl(ch))]).Trim();
        _query = query.Length > 200 ? query[..200] : query;
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        var medium = DiscoverMedium.All.FirstOrDefault(m => m.Kind == kind);

        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            if (who.ProfileId is not { } id) { c.Fail(Error.Forbidden("no_account")); return; }
            // a single list and the search show provider titles only, which have no languages
            var start = _name is null && !Searching;
            if (start)
            {
                try
                {
                    var profile = await readProfile.ExecuteAsync<ReadProfileResultV1>(new ReadProfileParametersV1(id), c.Ct);
                    (_first, _second) = (profile.FirstContentLanguage, profile.SecondContentLanguage);
                }
                catch (SecurityException) { /* no right to the profile: no language flags */ }
            }
            try { await (start ? ReadTitlesAsync(medium, c.Ct) : Searching ? ReadHitsAsync(medium, c.Ct) : ReadListAsync(medium, c.Ct)); }
            catch (SecurityException) { /* the Library module is off or the right is missing: nothing comes */ }
        }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    private async ValueTask ReadTitlesAsync(DiscoverMedium? medium, CancellationToken ct)
    {
        MediaType[]? types = _kind?.Type is { } type ? [type] : null;
        MediaSubtype[]? subtypes = _kind?.Subtype is { } subtype ? [subtype] : null;
        _trending = await ReadShelvesAsync(medium, Lists[0].Feeds, ct);
        var taste = await readTaste.ExecuteAsync<BaseDataList<DiscoverTasteShelfV1>>(new ReadDiscoverTasteDataV1(medium is null ? [.. DiscoverMedium.All.Select(m => m.Scope)] : [medium.Scope]), ct);
        // the titles that fit the person lead the banner, else the trending ones; only a film or a series has a backdrop to show
        var own = DiscoverTitle.Interleave([.. taste.Where(s => s.GenreId is null).Join(DiscoverMedium.All, s => s.ScopeSlug, m => m.Scope,
            (s, m) => (IReadOnlyList<DiscoverTitle>)[.. DiscoverTitle.Of(m, s.Items, s.CatalogItems)])]);
        _hero = [.. own.Concat(_trending).Where(t => MediaCards.Image(t.Item?.BackdropUrl) is not null).DistinctBy(t => t.WorkId).Take(Heroes)];

        _started = [.. (await readContinue.ExecuteAsync<BaseDataList<ContinueItemV1>>(new ReadContinueParametersV1(), ct)).Where(x => _kind is null
            || (_kind.Type is { } t ? x.MediaTypeId == t && x.MediaSubtypeId is null : x.MediaSubtypeId == _kind.Subtype))];
        _watchlist = (await readWatchlist.ExecuteAsync<Jularr.Backend.Data.PageResult<LibraryItemV1>>(new ReadWatchlistParametersV1(1, Top, types, subtypes), ct)).Items;
        _recent = (await readLibrary.ExecuteAsync<Jularr.Backend.Data.PageResult<LibraryItemV1>>(new ReadLibraryParametersV1(types, pageSize: Top, mediaSubtypeIds: subtypes), ct)).Items;

        await ReadStatesAsync(_trending.Take(RowLength).Concat(_hero), ct);
    }

    private async ValueTask ReadListAsync(DiscoverMedium? medium, CancellationToken ct)
    {
        _titles = await ReadShelvesAsync(medium, Lists.First(l => l.Name == _name).Feeds, ct);
        await ReadStatesAsync(_titles, ct);
    }

    // what Discover keeps, ranked by the service: no provider is asked
    private async ValueTask ReadHitsAsync(DiscoverMedium? medium, CancellationToken ct)
    {
        var hits = await suggest.ExecuteAsync<BaseDataList<DiscoverSuggestionV1>>(new SuggestDiscoverDataV1(_query, medium?.Scope), ct);
        _titles = [.. hits.Join(DiscoverMedium.All, x => x.ScopeSlug, m => m.Scope, (x, m) => new DiscoverTitle(m, null, null, x))];
        await ReadStatesAsync(_titles, ct);
    }

    // the stored shelves of one list: of the medium, or one title of each mixed medium in turn; music and games say "in demand" with their popular list
    private async ValueTask<IReadOnlyList<DiscoverTitle>> ReadShelvesAsync(DiscoverMedium? medium, DiscoverFeedType[] feeds, CancellationToken ct)
    {
        var shelves = await readShelves.ExecuteAsync<BaseDataList<DiscoverShelfV1>>(new ReadDiscoverShelvesDataV1(medium?.Scope, feeds, includeKept: true), ct);
        return DiscoverTitle.Interleave([.. (medium is null ? DiscoverMedium.Mix : [medium]).Select(m =>
            (IReadOnlyList<DiscoverTitle>)[.. shelves.Where(s => s.ScopeSlug == m.Scope && (feeds[0] != DiscoverFeedType.Trending || s.DiscoverFeedTypeId == m.TopFeed))
                .SelectMany(s => DiscoverTitle.Of(m, s.Items, s.CatalogItems))])]);
    }

    private async ValueTask ReadStatesAsync(IEnumerable<DiscoverTitle> titles, CancellationToken ct)
    {
        var ids = titles.Select(t => t.WorkId).Distinct().ToArray();
        // the service takes 500 works at once; a mixed list stays below that
        if (ids.Length > 0)
            _states = (await readStates.ExecuteAsync<BaseDataList<WorkAvailabilityStateV1>>(new ReadWorkAvailabilityStatesParametersV1([.. ids.Take(500)]), ct)).ToDictionary(s => s.Id);
    }

    public override void Define(PageBody page)
    {
        var mixed = _kind is null;
        var word = _kind?.TextKey ?? "explore.title";
        // no title row (the owner's choice for wide screens): the page is named for screen readers by a hidden heading
        page.Title(word);
        page.WithoutHead().Add(new El(Tag.H1, new Compose((ref Html h) => h.T(word))).Class("sr-only"));
        page.Place(Route);
        page.TopBarSlot(new MediaSwitch(WebUtility.HtmlDecode(Encoding.UTF8.GetString(_texts.Get(_kind?.TextKey ?? "mylibrary.all"))),
        [
            MenuItem.Link("mylibrary.all", Route, current: _kind is null),
            .. LibraryKind.All.Select(k => MenuItem.Link(k.TextKey, Route + "/" + k.Key, current: k == _kind)),
        ]));
        page.Add(new MediaListBar(Path, "explore.lists",
            [new NavLink(Href(null), "explore.list.foryou", _name is null), .. Lists.Select(l => new NavLink(Href(l.Name), l.TextKey, _name == l.Name))])
        {
            TopBarSearch = true, Query = _query.Length > 0 ? _query : null, Keep = [.. Pairs(_name, _list)],
            View = new MediaView(_list ? MediaViewMode.List : MediaViewMode.Tiles, _size, Href(_name, false, _query), Href(_name, true, _query)),
        });

        if (Searching || _name is not null)
        {
            if (_titles.Count == 0)
                page.Add(Searching ? new EmptyState(Ic.Search, "explore.nohit", "explore.nohit_text", Href(_name), "explore.reset", Ic.X) : new EmptyState(Ic.Spark, "explore.none", "explore.none_text"));
            else if (_list) page.Add(new MediaItemList([.. _titles.Select(t => Item(t, mixed))]));
            else page.Add(new MediaRow([.. _titles.Select(t => Card(t, mixed))]) { Wrap = true, Size = _size });
            return;
        }

        if (_hero.Count == 0 && _trending.Count == 0 && _started.Count == 0 && _watchlist.Count == 0 && _recent.Count == 0)
        {
            page.Add(new EmptyState(Ic.Spark, "explore.empty", "explore.empty_text"));
            return;
        }

        if (_hero.Count > 0) page.Add(new HeroCarousel("hero", [.. _hero.Select(Hero)]) { Seconds = 8 });

        var go = _kind?.Key switch { null => "all", "manga" or "lightnovels" or "buecher" => "read", "musik" => "listen", "spiele" => "play", _ => "watch" };
        Row(page, "explore.continue." + go, null, _started, (x, _) => MediaCards.Card(x, _texts, mixed, MediaCards.DetailsHref(x.WorkId)),
            (x, _) => MediaCards.Item(x, _texts, mixed, MediaCards.DetailsHref(x.WorkId)));
        Row(page, "explore.top10", Href("top"), [.. _trending.Take(Top)], (t, at) => Card(t, mixed, at + 1), (t, at) => Item(t, mixed, at + 1));
        Row(page, "explore.watchlist", "/favorites", _watchlist, (x, _) => MediaCards.Card(x, _texts, mixed, MediaCards.DetailsHref(x.Id), Flags(x)),
            (x, _) => MediaCards.Item(x, _texts, mixed, MediaCards.DetailsHref(x.Id), Flags(x)));
        Row(page, "explore.recent", _kind is null ? MyLibraryPage.Path : MyLibraryPage.Path + "/" + _kind.Key, _recent,
            (x, _) => MediaCards.Card(x, _texts, mixed, MediaCards.DetailsHref(x.Id), Flags(x)), (x, _) => MediaCards.Item(x, _texts, mixed, MediaCards.DetailsHref(x.Id), Flags(x)));
        Row(page, "explore.trending", Href("trend"), [.. _trending.Take(RowLength)], (t, _) => Card(t, mixed), (t, _) => Item(t, mixed));
    }

    private LanguageFlag[] Flags(LibraryItemV1 x) => MediaCards.Languages(x.AudioLanguages, x.SubtitleLanguages, _first, _second);

    private void Row<T>(PageBody page, string titleKey, string? allHref, IReadOnlyList<T> titles, Func<T, int, MediaCard> card, Func<T, int, MediaItem> item)
    {
        if (titles.Count == 0) return;
        if (_list) page.Add(new MediaItemList([.. titles.Take(4).Select(item)]) { TitleKey = titleKey, AllHref = allHref });
        else page.Add(new MediaRow([.. titles.Select(card)]) { TitleKey = titleKey, AllHref = allHref, Size = _size });
    }

    private MediaCard Card(DiscoverTitle t, bool mixed, int? rank = null)
    {
        var (href, state) = (MediaCards.DetailsHref(t.WorkId), _states.GetValueOrDefault(t.WorkId));
        if (t.Hit is { } hit) return MediaCards.Card(hit, t.Medium.Type, t.Medium.Subtype, _texts, mixed, href, state);
        return t.Item is { } item ? MediaCards.Card(item, _texts, mixed, href, state, rank) : MediaCards.Card(t.Catalog!, t.Medium.Type, t.Medium.Subtype, _texts, mixed, href, state, rank);
    }

    private MediaItem Item(DiscoverTitle t, bool mixed, int? rank = null)
    {
        var (href, state) = (MediaCards.DetailsHref(t.WorkId), _states.GetValueOrDefault(t.WorkId));
        if (t.Hit is { } hit) return MediaCards.Item(hit, t.Medium.Type, t.Medium.Subtype, _texts, mixed, href, state);
        return t.Item is { } item ? MediaCards.Item(item, _texts, mixed, href, state, rank) : MediaCards.Item(t.Catalog!, t.Medium.Type, t.Medium.Subtype, _texts, mixed, href, state, rank);
    }

    private MediaHero Hero(DiscoverTitle t)
    {
        var item = t.Item!;
        var card = Card(t, false);
        return new MediaHero(item.Title, "")
        {
            Compact = true, Image = MediaCards.Image(item.BackdropUrl, 1280), Poster = card.Image,
            Rating = item.Rating is > 0 and { } rating ? rating.ToString("0.0", CultureInfo.InvariantCulture) : null,
            Facts = [.. new[] { card.Kind, card.Year }.OfType<string>()],
            Primary = new LinkButton(MediaCards.DetailsHref(t.WorkId), "explore.details", true),
        };
    }
}

// the account, who it is, its profile, the two kinds of stored lists, what is started, the watchlist, the library and the state of the listed titles
[Budget(Calls = 9, Trips = 30, Kb = 400)]
[Page(Route, Base.Service.Permissions.Session)]
public sealed class DiscoverPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadDiscoverShelvesV1 readShelves, ReadDiscoverTasteV1 readTaste,
    ReadContinueV1 readContinue, ReadWatchlistV1 readWatchlist, ReadLibraryV1 readLibrary, ReadWorkAvailabilityStatesV1 readStates, SuggestDiscoverV1 suggest, TextCatalog catalog)
    : DiscoverBase(bridge, authentication, readProfile, readShelves, readTaste, readContinue, readWatchlist, readLibrary, readStates, suggest, catalog)
{
    public override ValueTask Load(PageContext c) => LoadKind(c, null);
}

[Budget(Calls = 9, Trips = 30, Kb = 400)]
[Page(DiscoverBase.Route + "/{kind}", Base.Service.Permissions.Session)]
public sealed class DiscoverKindPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadDiscoverShelvesV1 readShelves, ReadDiscoverTasteV1 readTaste,
    ReadContinueV1 readContinue, ReadWatchlistV1 readWatchlist, ReadLibraryV1 readLibrary, ReadWorkAvailabilityStatesV1 readStates, SuggestDiscoverV1 suggest, TextCatalog catalog)
    : DiscoverBase(bridge, authentication, readProfile, readShelves, readTaste, readContinue, readWatchlist, readLibrary, readStates, suggest, catalog)
{
    public override ValueTask Load(PageContext c)
    {
        if (LibraryKind.All.FirstOrDefault(k => k.Key == c.Route("kind")) is { } kind) return LoadKind(c, kind);
        c.Fail(Error.NotFound());
        return ValueTask.CompletedTask;
    }
}
