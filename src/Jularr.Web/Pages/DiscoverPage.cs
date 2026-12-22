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

/// <summary>What the address of Discover asks for: the list address of every media page (<see cref="Query"/>) with Discover's own list, order and direction.</summary>
public sealed record DiscoverQuery(MediaListQuery Query)
{
    public const string Route = "/discover";

    /// <summary>The "Top 100" list ends after its hundredth title.</summary>
    public const int TopLength = 100;

    public static readonly (string Word, DiscoverFeedType Feed, string TextKey)[] Lists =
        [("trend", DiscoverFeedType.Trending, "explore.list.trend"), ("top", DiscoverFeedType.Top, "explore.list.top"), ("neu", DiscoverFeedType.New, "explore.list.new")];

    // not the words of the library's orders, which the shared address reads for itself
    public static readonly (string Word, DiscoverSort? Sort)[] Sorts =
        [("", null), ("popular", DiscoverSort.Popularity), ("rating", DiscoverSort.Score), ("release", DiscoverSort.Released), ("name", DiscoverSort.Title)];

    // the scopes of the stored lists by medium; "Alles" mixes one scope per way of using media (watch, anime and manga, read, hear, play)
    private static readonly Dictionary<string, string> Scopes = new()
    {
        ["filme"] = "movies", ["serien"] = "series", ["anime"] = "anime", ["manga"] = "manga", ["lightnovels"] = "lightnovels", ["buecher"] = "books", ["musik"] = "music", ["spiele"] = "games",
    };

    private static readonly string[] Mix = ["movies", "anime", "books", "music", "games"];

    /// <summary>The scope of the stored lists a title belongs to.</summary>
    public static string? ScopeOf(MediaType type, MediaSubtype? subtype) =>
        LibraryKind.All.FirstOrDefault(k => subtype is null ? k.Type == type : k.Subtype == subtype) is { } kind ? Scopes.GetValueOrDefault(kind.Key) : null;

    public static string[] AllScopes => [.. Scopes.Values];

    // the last page the service answers
    private const int LastNumber = 500;

    public static DiscoverQuery Read(PageContext c, LibraryKind? kind, int size)
    {
        var query = MediaListQuery.Read(c, Route, kind, MediaFilterParts.All, size, hereIsDefault: false, "list", "sort", "dir");
        // only known words of Discover's own fields stay in its addresses
        var found = new DiscoverQuery(query);
        return new(found.With(found.List, found.Sort, found.Reversed).Query with { Number = Math.Min(query.Number, LastNumber) });
    }

    private string? Extra(string name) => Query.Extra.FirstOrDefault(x => x.Name == name).Value;
    public string List => Lists.Any(l => l.Word == Extra("list")) ? Extra("list")! : "";
    public string Sort => Sorts.Any(s => s.Word == Extra("sort")) ? Extra("sort")! : "";
    public bool Reversed => Sort.Length > 0 && Extra("dir") == "up";

    // one letter is no search yet
    public string? Search => Query.Search.Length >= 2 ? Query.Search : null;

    /// <summary>Whether the page is one grid or list: a list, an order, a filter or a search is chosen. Without any it is the start page with its rows.</summary>
    public bool IsGrid => List.Length > 0 || Sort.Length > 0 || Query.Filter.Count > 0 || Search is not null;

    /// <summary>The same address with this list, order and direction, at the first page.</summary>
    public DiscoverQuery With(string list, string sort, bool reversed)
    {
        var extra = new List<(string, string)>(3);
        if (list.Length > 0) extra.Add(("list", list));
        if (sort.Length > 0) extra.Add(("sort", sort));
        if (sort.Length > 0 && reversed) extra.Add(("dir", "up"));
        return new(Query with { Extra = [.. extra], Number = 1 });
    }

    /// <summary>A tab: that list alone, without search, order and filter.</summary>
    public string ListHref(string list) => (With(list, "", false).Query with { Search = "", Filter = Query.Filter.Cleared }).Href;

    public string SortHref(string sort) => With(List, sort, Reversed).Query.Href;

    public string? DirectionHref => Sort.Length == 0 ? null : With(List, Sort, !Reversed).Query.Href;

    public bool MayHaveNext(int count) => Query.HasNext(count) && (List != "top" || Query.Number * MediaListQuery.PageSize < TopLength);

    public string[] ScopesOf(bool mixedStart) => Query.Kind is { } kind ? [Scopes[kind.Key]] : mixedStart ? Mix : [];

    /// <summary>The read of the grid's page.</summary>
    public ReadDiscoverStoredDataV1 Grid()
    {
        var f = Query.Filter;
        var genres = GenreWords.Parse(f.Genres);
        DiscoverAvailabilityType[]? have = f.Have switch { "da" => [DiscoverAvailabilityType.Available], "mine" => [DiscoverAvailabilityType.MyRequests], _ => null };
        // words that name no genre the catalogs know find nothing
        return new(ScopesOf(false), Lists.Where(l => l.Word == List).Select(l => (DiscoverFeedType?)l.Feed).FirstOrDefault(), genres, GenreWords.Parse(f.NotGenres), f.YearFrom, f.YearTo,
            f.MinimumRating, have, f.Genres.Length > 0 && genres.Length == 0 ? "\u00a7" : Search, f.Sound, f.Subtitles, f.ProgressStateId, Sorts.First(s => s.Word == Sort).Sort, Reversed,
            Query.Number, includeDetails: Query.List);
    }

    /// <summary>The titles of the page: what was read, cut at the hundredth of the top list.</summary>
    public IReadOnlyList<DiscoverStoredItemV1> Cut(IReadOnlyList<DiscoverStoredItemV1> items) =>
        List != "top" ? items : [.. items.Take(Math.Max(0, TopLength - (Query.Number - 1) * MediaListQuery.PageSize))];
}

/// <summary>The stored titles of one page of Discover's grid or list, as entries with the person's own languages.</summary>
public static class DiscoverEntries
{
    public const string Id = "discover-titles";
    public const string Route = "/discover-rows";

    public static MediaCard[] Cards(IReadOnlyList<DiscoverStoredItemV1> items, DiscoverQuery query, TextSet texts, string? first, string? second) => [.. items.Select(x =>
        MediaCards.Card(x, texts, query.Query.Kind is null, MediaCards.DetailsHref(x.Id), MediaCards.Languages(x.AudioLanguages, x.SubtitleLanguages, first, second), FavoriteHearts.Of(x, query.Query.Here)))];

    public static MediaItem[] Rows(IReadOnlyList<DiscoverStoredItemV1> items, DiscoverQuery query, TextSet texts, string? first, string? second) => [.. items.Select(x =>
        MediaCards.Item(x, texts, query.Query.Kind is null, MediaCards.DetailsHref(x.Id), MediaCards.Languages(x.AudioLanguages, x.SubtitleLanguages, first, second), FavoriteHearts.Of(x, query.Query.Here), genres: GenreWords.Of(x.GenreIds), back: query.Query.Here))];

    /// <summary>The titles as entries of a list that is there already (the next page).</summary>
    public static IComponent[] Of(IReadOnlyList<DiscoverStoredItemV1> items, DiscoverQuery query, TextSet texts, string? first, string? second) =>
        [.. (query.Query.List ? (IEnumerable<IComponent>)Rows(items, query, texts, first, second) : Cards(items, query, texts, first, second)).Select(x => new El(Tag.Li, x))];

    /// <summary>The pager to the next page: the page's own address without script, the part that adds it in place with it.</summary>
    public static Pager Next(DiscoverQuery query, int count) => query.Query.Next(query.MayHaveNext(count) ? MediaListQuery.PageSize : 0, Route, Id);
}

/// <summary>
/// The person's start page: <c>/discover</c> (every medium mixed) and <c>/discover/{kind}</c>: a hero, then "continue", the top ten of today, the watchlist, the newest titles of the library and what is trending.
/// With a list (<c>?list=trend|top|neu</c>), an order, a filter or a search the page is one grid or list of the stored titles, the next pages added in place (<see cref="DiscoverRows"/>); "Top 100" ends at a hundred.
/// It reads only what is stored and never asks a provider while the page loads. With <c>?view=liste</c> every row is its first four as list items.
/// </summary>
public abstract class DiscoverBase(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadDiscoverStoredV1 readStored, ReadDiscoverStoredOptionsV1 readGenres,
    ReadDiscoverTasteV1 readTaste, ReadContinueV1 readContinue, ReadWatchlistV1 readWatchlist, ReadLibraryV1 readLibrary, ReadLibraryFilterOptionsV1 readLanguages, TextCatalog catalog) : Page
{
    public const string Route = DiscoverQuery.Route;
    private const int Heroes = 4, Top = 10, RowLength = 20;
    private const string SheetId = "filter";

    private DiscoverQuery _query = null!;
    private TextSet _texts = TextSet.Empty;
    private int _year;
    private IReadOnlyList<DiscoverStoredItemV1> _hero = [], _titles = [];
    private int _read;
    private IReadOnlyList<ContinueItemV1> _started = [];
    private IReadOnlyList<LibraryItemV1> _watchlist = [], _recent = [];
    private string[] _genres = [], _sound = [], _subtitles = [];
    private string? _first, _second;

    protected async ValueTask LoadKind(PageContext c, LibraryKind? kind)
    {
        _query = DiscoverQuery.Read(c, kind, await MediaSizes.OfAsync(c));
        if (_query.Query.Filter.HasSliderEnds) { c.Redirect(_query.Query.Href); return; }
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        _year = DateTime.UtcNow.Year;

        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            if (who.ProfileId is not { } id) { c.Fail(Error.Forbidden("no_account")); return; }
            // the reads need nothing of each other and each has its own connection, so the page waits for the slowest one and not for all of them in a row
            await Task.WhenAll(ReadLanguagesAsync(id, c.Ct), ReadTitlesAsync(c.Ct));
            if (_hero.Count > 0) MediaCards.Preload(c.Request.HttpContext, [MediaCards.Image(_hero[0].BackdropUrl, MediaCards.BannerWidth)]);
        }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    private async Task ReadLanguagesAsync(long profileId, CancellationToken ct)
    {
        try
        {
            var profile = await readProfile.ExecuteAsync<ReadProfileResultV1>(new ReadProfileParametersV1(profileId), ct);
            (_first, _second) = (profile.FirstContentLanguage, profile.SecondContentLanguage);
        }
        catch (SecurityException) { /* no right to the profile: no language flags */ }
    }

    private async Task ReadTitlesAsync(CancellationToken ct)
    {
        try { await Task.WhenAll(_query.IsGrid ? ReadGridAsync(ct) : ReadStartAsync(ct), ReadChoicesAsync(ct)); }
        catch (SecurityException) { /* the Library module is off or the right is missing: nothing comes */ }
    }

    private async Task ReadGridAsync(CancellationToken ct)
    {
        var read = await ReadStoredAsync(_query.Grid(), ct);
        _read = read.Count;
        _titles = _query.Cut(read);
    }

    private async Task<IReadOnlyList<DiscoverStoredItemV1>> ReadStoredAsync(ReadDiscoverStoredDataV1 data, CancellationToken ct) =>
        (await readStored.ExecuteAsync<Jularr.Backend.Data.PageResult<DiscoverStoredItemV1>>(data, ct)).Items;

    // the filter's choices: the genres of the stored titles, and the languages of the library's (only its titles can match one)
    private async Task ReadChoicesAsync(CancellationToken ct)
    {
        var kind = _query.Query.Kind;
        var readingGenres = readGenres.ExecuteAsync<DiscoverStoredOptionsV1>(new ReadDiscoverStoredOptionsDataV1(_query.ScopesOf(false)), ct);
        var readingLanguages = readLanguages.ExecuteAsync<LibraryFilterOptionsV1>(new ReadLibraryParametersV1(kind?.Type is { } type ? [type] : null,
            mediaSubtypeIds: kind?.Subtype is { } subtype ? [subtype] : null), ct);
        await Task.WhenAll(readingGenres, readingLanguages);
        _genres = GenreWords.Order(_texts, GenreWords.Of((await readingGenres).GenreIds));
        var languages = await readingLanguages;
        (_sound, _subtitles) = (languages.AudioLanguages, languages.SubtitleLanguages);
    }

    private async Task ReadStartAsync(CancellationToken ct)
    {
        var kind = _query.Query.Kind;
        MediaType[]? types = kind?.Type is { } type ? [type] : null;
        MediaSubtype[]? subtypes = kind?.Subtype is { } subtype ? [subtype] : null;
        var continuing = readContinue.ExecuteAsync<BaseDataList<ContinueItemV1>>(new ReadContinueParametersV1(), ct);
        var watchlist = readWatchlist.ExecuteAsync<Jularr.Backend.Data.PageResult<LibraryItemV1>>(new ReadWatchlistParametersV1(1, Top, types, subtypes, includeDetails: _query.Query.List), ct);
        var recent = readLibrary.ExecuteAsync<Jularr.Backend.Data.PageResult<LibraryItemV1>>(new ReadLibraryParametersV1(types, pageSize: Top, mediaSubtypeIds: subtypes, includeDetails: _query.Query.List), ct);
        await Task.WhenAll(ReadBannerAsync(ct), continuing, watchlist, recent);
        _started = [.. (await continuing).Where(x => kind is null || (kind.Type is { } t ? x.MediaTypeId == t && x.MediaSubtypeId is null : x.MediaSubtypeId == kind.Subtype))];
        _watchlist = (await watchlist).Items;
        _recent = (await recent).Items;
    }

    // the trending titles and the banner
    private async Task ReadBannerAsync(CancellationToken ct)
    {
        var scopes = _query.ScopesOf(true);
        var trending = ReadStoredAsync(new ReadDiscoverStoredDataV1(scopes, DiscoverFeedType.Trending, includeDetails: true), ct);
        var fitting = readTaste.ExecuteAsync<BaseDataList<DiscoverTasteShelfV1>>(new ReadDiscoverTasteDataV1(_query.Query.Kind is null ? DiscoverQuery.AllScopes : scopes), ct);
        await Task.WhenAll(trending, fitting);
        _titles = await trending;

        // the titles that fit the person lead the banner, else the trending ones; only a title with a backdrop is shown there
        var taste = await fitting;
        var own = taste.Where(s => s.GenreId is null).SelectMany(s => s.Items.Where(x => MediaCards.Image(x.BackdropUrl) is not null).Take(Heroes).Select((x, at) => (At: at, x.WorkId)))
            .OrderBy(x => x.At).Select(x => x.WorkId).Distinct().Take(Heroes).ToArray();
        var known = _titles.ToDictionary(x => x.Id);
        var missing = own.Where(workId => !known.ContainsKey(workId)).ToArray();
        if (missing.Length > 0)
            foreach (var x in await ReadStoredAsync(new ReadDiscoverStoredDataV1(includeDetails: true, workIds: missing), ct)) known[x.Id] = x;
        _hero = [.. own.Where(known.ContainsKey).Select(workId => known[workId]).Concat(_titles).Where(x => MediaCards.Image(x.BackdropUrl) is not null).DistinctBy(x => x.Id).Take(Heroes)];
    }

    public override void Define(PageBody page)
    {
        var query = _query.Query;
        var word = query.Kind?.TextKey ?? "explore.title";
        // no title row (the owner's choice for wide screens): the page is named for screen readers by a hidden heading
        page.Title(word);
        page.WithoutHead().Add(new El(Tag.H1, new Compose((ref Html h) => h.T(word))).Class("sr-only"));
        page.Place(LibraryKind.PlaceOf(Route, query.Kind));
        page.TopBarSlot(new MediaSwitch(WebUtility.HtmlDecode(Encoding.UTF8.GetString(_texts.Get(query.Kind?.TextKey ?? "mylibrary.all"))),
        [
            MenuItem.Link("mylibrary.all", Route, current: query.Kind is null),
            .. LibraryKind.Shown.Select(k => MenuItem.Link(k.TextKey, Route + "/" + k.Key, current: k == query.Kind)),
        ]));
        AddBar(page);

        if (_query.IsGrid) AddGrid(page);
        else AddStart(page);
        page.Add(FavoriteHearts.Script);
    }

    private void AddBar(PageBody page)
    {
        var query = _query.Query;
        page.Add(new MediaListBar(query.Path, "explore.lists",
            [new NavLink(_query.ListHref(""), "explore.list.foryou", _query.List.Length == 0), .. DiscoverQuery.Lists.Select(l => new NavLink(_query.ListHref(l.Word), l.TextKey, _query.List == l.Word))])
        {
            TopBarSearch = true, Query = query.Search.Length > 0 ? query.Search : null, Keep = query.Keep,
            FilterHref = FilterSheet.Opener(SheetId), FilterCount = query.Filter.Count,
            SortFields = [.. DiscoverQuery.Sorts.Select(s => new MediaSortField("explore.sort." + (s.Word.Length == 0 ? "recommended" : s.Word), _query.SortHref(s.Word), s.Word == _query.Sort))],
            DirectionHref = _query.DirectionHref, Descending = !_query.Reversed,
            View = new MediaView(query.List ? MediaViewMode.List : MediaViewMode.Tiles, query.Size, query.ViewHref(false), query.ViewHref(true)) { SaveTo = MediaSizePage.Path },
        });
        page.Add(new FilterSheet(SheetId, "mediafilter.title", query.Path)
        {
            Keep = query.SheetKeep, ResetHref = query.FilterHref(query.Filter.Cleared),
            Sections = query.Filter.Sections(_genres, _sound, _subtitles, [_first, _second], _year, query.FilterHref),
        });
        var chips = query.Filter.Chips(_texts, query.FilterHref);
        if (chips.Length > 0) page.Add(new Chips("mediafilter.set", chips));
    }

    private void AddGrid(PageBody page)
    {
        var query = _query.Query;
        if (_titles.Count == 0 && query.Number == 1)
        {
            page.Add(_query.Search is not null || query.Filter.Count > 0
                ? new EmptyState(Ic.Search, "explore.nohit", "explore.nohit_text", query.ResetHref, "explore.reset", Ic.X)
                : new EmptyState(Ic.Spark, "explore.none", "explore.none_text"));
            return;
        }

        page.Add(query.List
            ? new MediaItemList(DiscoverEntries.Rows(_titles, _query, _texts, _first, _second)) { ListId = DiscoverEntries.Id, Size = query.Size, EagerFirst = MediaListQuery.FirstSeen }
            : new MediaRow(DiscoverEntries.Cards(_titles, _query, _texts, _first, _second)) { Wrap = true, ListId = DiscoverEntries.Id, Size = query.Size, EagerFirst = MediaListQuery.FirstSeen });
        page.Add(DiscoverEntries.Next(_query, _read));
    }

    private void AddStart(PageBody page)
    {
        var kind = _query.Query.Kind;
        var mixed = kind is null;
        if (_hero.Count == 0 && _titles.Count == 0 && _started.Count == 0 && _watchlist.Count == 0 && _recent.Count == 0)
        {
            page.Add(new EmptyState(Ic.Spark, "explore.empty", "explore.empty_text"));
            return;
        }

        if (_hero.Count > 0) page.Add(new HeroCarousel("hero", [.. _hero.Select(x => MediaCards.Hero(x, _texts, MediaCards.DetailsHref(x.Id), _query.Query.Here))]) { Seconds = 8 });

        var go = kind?.Key switch { null => "all", "manga" or "lightnovels" or "buecher" => "read", "musik" => "listen", "spiele" => "play", _ => "watch" };
        Row(page, "explore.continue." + go, null, _started, (x, _) => MediaCards.Card(x, _texts, mixed, MediaCards.DetailsHref(x.WorkId), heart: FavoriteHearts.Of(x, _query.Query.Here)),
            (x, _) => MediaCards.Item(x, _texts, mixed, MediaCards.DetailsHref(x.WorkId), FavoriteHearts.Of(x, _query.Query.Here)));
        Row(page, "explore.top10", _query.ListHref("top"), [.. _titles.Take(Top)], (x, at) => Card(x, mixed, at + 1), (x, at) => Item(x, mixed, at + 1));
        Row(page, "explore.watchlist", "/favorites", _watchlist, (x, _) => Card(x, mixed), (x, _) => Item(x, mixed));
        Row(page, "explore.recent", kind is null ? MyLibraryPage.Path : MyLibraryPage.Path + "/" + kind.Key, _recent, (x, _) => Card(x, mixed), (x, _) => Item(x, mixed));
        Row(page, "explore.trending", _query.ListHref("trend"), [.. _titles.Take(RowLength)], (x, _) => Card(x, mixed), (x, _) => Item(x, mixed));
    }

    private int _rows;

    private void Row<T>(PageBody page, string titleKey, string? allHref, IReadOnlyList<T> titles, Func<T, int, MediaCard> card, Func<T, int, MediaItem> item)
    {
        if (titles.Count == 0) return;
        // the row under the banner is seen when the page opens
        var first = _rows++ == 0 ? MediaListQuery.FirstSeen : 0;
        if (_query.Query.List) page.Add(new MediaItemList([.. titles.Take(4).Select(item)]) { TitleKey = titleKey, AllHref = allHref, Size = _query.Query.Size, EagerFirst = first });
        else page.Add(new MediaRow([.. titles.Select(card)]) { TitleKey = titleKey, AllHref = allHref, Size = _query.Query.Size, EagerFirst = first });
    }

    private LanguageFlag[] Flags(LibraryItemV1 x) => MediaCards.Languages(x.AudioLanguages, x.SubtitleLanguages, _first, _second);

    private MediaCard Card(LibraryItemV1 x, bool mixed, int? rank = null) => MediaCards.Card(x, _texts, mixed, MediaCards.DetailsHref(x.Id), Flags(x), FavoriteHearts.Of(x, _query.Query.Here), rank: rank);

    private MediaItem Item(LibraryItemV1 x, bool mixed, int? rank = null) => MediaCards.Item(x, _texts, mixed, MediaCards.DetailsHref(x.Id), Flags(x), FavoriteHearts.Of(x, _query.Query.Here), rank: rank,
        genres: x is DiscoverStoredItemV1 stored ? GenreWords.Of(stored.GenreIds) : null, back: _query.Query.Here);
}

// the account, who it is, its profile; on the start page the trending titles, the taste, the banner's missing titles, what is started, the watchlist and the library; the filter's genres and languages
[Budget(Calls = 10, Trips = 40, Kb = 400)]
[Page(Route, Base.Service.Permissions.Session)]
public sealed class DiscoverPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadDiscoverStoredV1 readStored, ReadDiscoverStoredOptionsV1 readGenres,
    ReadDiscoverTasteV1 readTaste, ReadContinueV1 readContinue, ReadWatchlistV1 readWatchlist, ReadLibraryV1 readLibrary, ReadLibraryFilterOptionsV1 readLanguages, TextCatalog catalog)
    : DiscoverBase(bridge, authentication, readProfile, readStored, readGenres, readTaste, readContinue, readWatchlist, readLibrary, readLanguages, catalog)
{
    public override ValueTask Load(PageContext c) => LoadKind(c, null);
}

[Budget(Calls = 10, Trips = 40, Kb = 400)]
[Page(DiscoverBase.Route + "/{kind}", Base.Service.Permissions.Session)]
public sealed class DiscoverKindPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadDiscoverStoredV1 readStored, ReadDiscoverStoredOptionsV1 readGenres,
    ReadDiscoverTasteV1 readTaste, ReadContinueV1 readContinue, ReadWatchlistV1 readWatchlist, ReadLibraryV1 readLibrary, ReadLibraryFilterOptionsV1 readLanguages, TextCatalog catalog)
    : DiscoverBase(bridge, authentication, readProfile, readStored, readGenres, readTaste, readContinue, readWatchlist, readLibrary, readLanguages, catalog)
{
    public override ValueTask Load(PageContext c)
    {
        if (LibraryKind.TryRead(c.Route("kind"), out var kind)) return LoadKind(c, kind);
        c.Fail(Error.NotFound());
        return ValueTask.CompletedTask;
    }
}

/// <summary>The next titles of Discover's grid or list for base's Pager: one list with the entries and, while more may come, the next pager.</summary>
[Budget(Calls = 4, Trips = 12, Kb = 200)]
[Part(DiscoverEntries.Route, Base.Service.Permissions.Session)]
public sealed class DiscoverRows(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadDiscoverStoredV1 readStored, TextCatalog catalog) : Part
{
    private DiscoverQuery _query = null!;
    private IReadOnlyList<DiscoverStoredItemV1> _titles = [];
    private TextSet _texts = TextSet.Empty;
    private string? _first, _second;
    private int _read;

    public override async ValueTask Load(PageContext c)
    {
        _query = DiscoverQuery.Read(c, LibraryKind.All.FirstOrDefault(k => k.Key == c.Query("kind")), MediaView.SizeOf(c));
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);

        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            if (who.ProfileId is not { } id) { c.Fail(Error.Forbidden("no_account")); return; }
            await Task.WhenAll(ReadLanguagesAsync(), ReadTitlesAsync());

            async Task ReadLanguagesAsync()
            {
                try
                {
                    var profile = await readProfile.ExecuteAsync<ReadProfileResultV1>(new ReadProfileParametersV1(id), c.Ct);
                    (_first, _second) = (profile.FirstContentLanguage, profile.SecondContentLanguage);
                }
                catch (SecurityException) { /* no right to the profile: no language flags */ }
            }

            async Task ReadTitlesAsync()
            {
                try
                {
                    var read = (await readStored.ExecuteAsync<Jularr.Backend.Data.PageResult<DiscoverStoredItemV1>>(_query.Grid(), c.Ct)).Items;
                    _read = read.Count;
                    _titles = _query.Cut(read);
                }
                catch (SecurityException) { /* the Library module is off or the right is missing: nothing comes */ }
            }
        }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    public override IComponent Define() =>
        new El(Tag.Ul, [.. DiscoverEntries.Of(_titles, _query, _texts, _first, _second), DiscoverEntries.Next(_query, _read)]).Class(_query.Query.List ? "media-items" : "media-list");
}
