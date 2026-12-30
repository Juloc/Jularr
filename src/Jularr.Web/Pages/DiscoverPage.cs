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

    /// <summary>The filters only the medium's provider answers, once <see cref="Narrow"/> read them; null where every medium is mixed.</summary>
    public CatalogChoice? Catalog { get; init; }

    /// <summary>Something of the address is not asked for, because the provider does not know it (or a search is on).</summary>
    public bool Dropped { get; init; }

    public bool Narrowed => Catalog is { Count: > 0 };

    /// <summary>
    /// The address read against what the medium's provider can answer. With one of its filters chosen the provider alone finds the titles, so what it does not know (a list, the library's own filters,
    /// a genre or an order it lacks) is left out of the address and no chip claims it.
    /// </summary>
    public DiscoverQuery Narrow(DiscoverFilterOptionsV1? offered)
    {
        var others = Query.Extra.Where(x => !CatalogChoice.Names.Contains(x.Name)).ToArray();
        var asked = Query.Extra.Length > others.Length;
        var without = this with { Query = Query with { Extra = others } };
        if (offered is null) return without;
        var isGame = Query.Kind?.Type == MediaType.Game;
        var choice = CatalogChoice.Read(Query.Extra, offered, isGame);
        if (choice.Count == 0 || Search is not null) return without with { Catalog = new CatalogChoice(offered, isGame), Dropped = asked && choice.Count > 0 };

        var f = Query.Filter;
        string[] Known(string[] words) => [.. words.Where(word => GenreWords.Parse([word]) is { Length: > 0 } genres && genres.All(offered.GenreIds.Contains))];
        // books, games and albums carry no rating
        var rates = Query.Kind?.Type is not (MediaType.Book or MediaType.Game or MediaType.Music);
        var filter = f with { Have = "", Sound = [], Subtitles = [], Progress = "", Genres = Known(f.Genres), NotGenres = Known(f.NotGenres), RatingFrom = rates ? f.RatingFrom : null };
        var sorted = Sorts.First(x => x.Word == Sort).Sort is not { } sort || offered.Sorts.Contains(sort);
        (string, string)[] extra = [.. choice.Pairs(), .. others.Where(x => x.Name == "sort" && sorted)];
        var dropped = List.Length > 0 || Reversed || !sorted || f.Have.Length > 0 || f.Sound.Length > 0 || f.Subtitles.Length > 0 || f.Progress.Length > 0 || filter.Genres.Length != f.Genres.Length
            || filter.NotGenres.Length != f.NotGenres.Length || filter.RatingFrom != f.RatingFrom;
        return this with { Query = Query with { Extra = extra, Filter = filter }, Catalog = choice, Dropped = dropped };
    }

    /// <summary>What the provider is asked: the medium, its filters and the page.</summary>
    public ReadDiscoverFilteredDataV1 Filtered()
    {
        var f = Query.Filter;
        var choice = Catalog!;
        return new(ScopesOf(false)[0], Query.Number, Sorts.First(x => x.Word == Sort).Sort, GenreWords.Parse(f.Genres), choice.Tags, choice.Format, choice.Status, choice.Source, choice.Platforms,
            choice.Country, season: choice.Season, yearFrom: f.YearFrom, yearTo: f.YearTo, excludedGenreIds: GenreWords.Parse(f.NotGenres), minimumRating: f.MinimumRating);
    }

    /// <summary>The same list without any filter, also without the provider's.</summary>
    public string UnfilteredHref => (Query with { Extra = [.. Query.Extra.Where(x => !CatalogChoice.Names.Contains(x.Name))], Filter = Query.Filter.Cleared, Number = 1 }).Href;

    public static DiscoverQuery Read(PageContext c, LibraryKind? kind, int size)
    {
        var query = MediaListQuery.Read(c, Route, kind, MediaFilterParts.All, size, keep: ["list", "sort", "dir", .. CatalogChoice.Names]);
        // only known words of Discover's own fields stay in its addresses
        var found = new DiscoverQuery(query);
        var known = found.With(found.List, found.Sort, found.Reversed).Query with { Number = Math.Min(query.Number, LastNumber) };
        // the provider's filters stay as they came until Narrow read them
        var others = known.Extra.Where(x => !CatalogChoice.Names.Contains(x.Name));
        return new(known with { Extra = kind is null ? [.. others] : [.. others, .. query.Extra.Where(x => CatalogChoice.Names.Contains(x.Name))] });
    }

    private string? Extra(string name) => Query.Extra.FirstOrDefault(x => x.Name == name).Value;
    public string List => Lists.Any(l => l.Word == Extra("list")) ? Extra("list")! : "";
    public string Sort => Sorts.Any(s => s.Word == Extra("sort")) ? Extra("sort")! : "";
    public bool Reversed => Sort.Length > 0 && Extra("dir") == "up";

    // one letter is no search yet
    public string? Search => Query.Search.Length >= 2 ? Query.Search : null;

    /// <summary>Whether the page is one grid or list: a list, an order, a filter or a search is chosen. Without any it is the start page with its rows.</summary>
    public bool IsGrid => List.Length > 0 || Sort.Length > 0 || Query.Filter.Count > 0 || Search is not null || Narrowed;

    /// <summary>Whether the search also asks the net: then the library's own titles stand first and everything else follows. A filter only the library's titles can match, or a list, needs no other machine.</summary>
    public bool AsksOnline => Search is not null && List.Length == 0 && Query.Filter is { Have.Length: 0, Sound.Length: 0, Subtitles.Length: 0, ProgressStateId: null };

    /// <summary>The exact title first, then the titles that begin with the words; a chosen order stays.</summary>
    public IEnumerable<T> Fitting<T>(IEnumerable<T> items) where T : LibraryItemV1 => Search is not { } text || Sort.Length > 0 ? items : items.OrderBy(x =>
        x.Title.Equals(text, StringComparison.CurrentCultureIgnoreCase) ? 0 : x.Title.StartsWith(text, StringComparison.CurrentCultureIgnoreCase) ? 1 : 2);

    /// <summary>The library's titles this search finds, with the filters it knows.</summary>
    public ReadLibraryParametersV1 Own()
    {
        var f = Query.Filter;
        return new(Query.Kind?.Type is { } type ? [type] : null, Search, Sort switch { "name" => LibrarySortType.Title, "release" => LibrarySortType.Year, _ => LibrarySortType.RecentlyAdded },
            pageSize: MediaListQuery.PageSize, mediaSubtypeIds: Query.Kind?.Subtype is { } subtype ? [subtype] : null, releaseYearFrom: f.YearFrom, releaseYearTo: f.YearTo, genres: f.StoredGenres,
            minimumRating: f.MinimumRating, excludedGenres: f.StoredNotGenres, includeDetails: true);
    }

    /// <summary>The same address with everything it holds, as the part at <paramref name="route"/> reads it; the medium comes as <c>kind</c>.</summary>
    public string PartHref(string route)
    {
        var href = Query.Href;
        var fields = href.Contains('?') ? href[(href.IndexOf('?') + 1)..] : "";
        return route + "?" + (Query.Kind is { } kind ? "kind=" + kind.Key + "&" : "") + fields;
    }

    /// <summary>The same address with this list, order and direction, at the first page.</summary>
    public DiscoverQuery With(string list, string sort, bool reversed)
    {
        var extra = new List<(string, string)>(Query.Extra.Where(x => CatalogChoice.Names.Contains(x.Name)));
        if (list.Length > 0) extra.Add(("list", list));
        if (sort.Length > 0) extra.Add(("sort", sort));
        if (sort.Length > 0 && reversed) extra.Add(("dir", "up"));
        return new(Query with { Extra = [.. extra], Number = 1 });
    }

    /// <summary>A tab: that list alone, without search, order and filter.</summary>
    public string ListHref(string list)
    {
        var alone = With(list, "", false).Query;
        return (alone with { Search = "", Filter = Query.Filter.Cleared, Extra = [.. alone.Extra.Where(x => !CatalogChoice.Names.Contains(x.Name))] }).Href;
    }

    public string SortHref(string sort) => With(List, sort, Reversed).Query.Href;

    public string? DirectionHref => Sort.Length == 0 ? null : With(List, Sort, !Reversed).Query.Href;

    public bool MayHaveNext(int count) => Query.HasNext(count) && (List != "top" || Query.Number * MediaListQuery.PageSize < TopLength);

    public string[] ScopesOf(bool mixedStart) => Query.Kind is { } kind ? [Scopes[kind.Key]] : mixedStart ? Mix : [];

    /// <summary>The read of the grid's page.</summary>
    public ReadDiscoverStoredDataV1 Grid() => Read(null);

    /// <summary>These titles, wherever they are kept, as far as the medium and the filter let them through.</summary>
    public ReadDiscoverStoredDataV1 Only(long[] ids) => Read(ids);

    private ReadDiscoverStoredDataV1 Read(long[]? ids)
    {
        var f = Query.Filter;
        var genres = GenreWords.Parse(f.Genres);
        DiscoverAvailabilityType[]? have = f.Have switch { "da" => [DiscoverAvailabilityType.Available], "mine" => [DiscoverAvailabilityType.MyRequests], _ => null };
        // words that name no genre the catalogs know find nothing
        return new(ScopesOf(false), Lists.Where(l => l.Word == List).Select(l => (DiscoverFeedType?)l.Feed).FirstOrDefault(), genres, GenreWords.Parse(f.NotGenres), f.YearFrom, f.YearTo,
            f.MinimumRating, have, f.Genres.Length > 0 && genres.Length == 0 ? "\u00a7" : ids is null ? Search : null, f.Sound, f.Subtitles, f.ProgressStateId, Sorts.First(s => s.Word == Sort).Sort, Reversed,
            ids is null ? Query.Number : 1, includeDetails: true, workIds: ids);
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

    public static MediaCard[] Cards(IReadOnlyList<LibraryItemV1> items, DiscoverQuery query, TextSet texts, string? first, string? second) => [.. items.Select(x =>
        MediaCards.Card(x, texts, query.Query.Kind is null, MediaCards.DetailsHref(x.Id), MediaCards.Languages(x.AudioLanguages, x.SubtitleLanguages, first, second), FavoriteHearts.Of(x, query.Query.Here), back: query.Query.Here))];

    public static MediaItem[] Rows(IReadOnlyList<LibraryItemV1> items, DiscoverQuery query, TextSet texts, string? first, string? second) => [.. items.Select(x =>
        MediaCards.Item(x, texts, query.Query.Kind is null, MediaCards.DetailsHref(x.Id), MediaCards.Languages(x.AudioLanguages, x.SubtitleLanguages, first, second), FavoriteHearts.Of(x, query.Query.Here), genres: x is DiscoverStoredItemV1 stored ? GenreWords.Of(stored.GenreIds) : null, back: query.Query.Here))];

    /// <summary>The titles as entries of a list that is there already (the next page).</summary>
    public static IComponent[] Of(IReadOnlyList<DiscoverStoredItemV1> items, DiscoverQuery query, TextSet texts, string? first, string? second) =>
        [.. (query.Query.List ? (IEnumerable<IComponent>)Rows(items, query, texts, first, second) : Cards(items, query, texts, first, second)).Select(x => new El(Tag.Li, x))];

    /// <summary>The pager to the next page: the page's own address without script, the part that adds it in place with it.</summary>
    public static Pager Next(DiscoverQuery query, int count) => !query.MayHaveNext(count) && query.AsksOnline ? DiscoverOnline.Next(query) : query.Query.Next(query.MayHaveNext(count) ? MediaListQuery.PageSize : 0, Route, Id);
}

/// <summary>
/// The person's start page: <c>/discover</c> (every medium mixed) and <c>/discover/{kind}</c>: a hero, then "continue", the top ten of today, the watchlist, the newest titles of the library and what is trending.
/// With a list (<c>?list=trend|top|neu</c>), an order, a filter or a search the page is one grid or list of the stored titles, the next pages added in place (<see cref="DiscoverRows"/>); "Top 100" ends at a hundred.
/// It reads only what is stored; the one question to a provider while the page loads is for the tag names of anime, manga and light novels, kept a day. With <c>?view=liste</c> every row is its first four as list items.
/// A filter only the provider knows (<see cref="CatalogChoice"/>) brings the titles after the page, by <see cref="DiscoverFound"/>.
/// </summary>
public abstract class DiscoverBase(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadDiscoverStoredV1 readStored, ReadDiscoverStoredOptionsV1 readGenres,
    ReadDiscoverTasteV1 readTaste, ReadDiscoverSeedsV1 readSeeds, ReadContinueV1 readContinue, ReadWatchlistV1 readWatchlist, ReadLibraryV1 readLibrary, ReadLibraryFilterOptionsV1 readLanguages, ReadDiscoverFilterOptionsV1 readOptions, TextCatalog catalog) : JularrPage(bridge)
{
    public const string Route = DiscoverQuery.Route;
    private const int Heroes = 8, Top = 10, RowLength = 20, BannerPool = 10, FewestOfGenre = 4, SeedRows = 2, GenreRows = 4;
    private const string SheetId = "filter";

    private DiscoverQuery _query = null!;
    private TextSet _texts = TextSet.Empty;
    private int _year;
    private IReadOnlyList<DiscoverStoredItemV1> _hero = [], _titles = [];
    private int _read;
    private (string Genre, DiscoverStoredItemV1[] Titles)[] _genreRows = [];
    private (DiscoverStoredItemV1 Seed, DiscoverStoredItemV1[] Titles)[] _seedRows = [];
    private IReadOnlyList<ContinueItemV1> _started = [];
    private IReadOnlyList<LibraryItemV1> _watchlist = [], _recent = [], _own = [];
    private bool _online;
    private string[] _genres = [], _sound = [], _subtitles = [];
    private string? _first, _second;


    protected async ValueTask LoadKind(PageContext c, LibraryKind? kind)
    {
        _query = DiscoverQuery.Read(c, kind, await MediaSizes.OfAsync(c));
        if (_query.Query.Filter.HasSliderEnds) { c.Redirect(_query.Query.Href); return; }
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        _year = DateTime.UtcNow.Year;
        _online = c.Query(DiscoverOnline.Field) == "1";

        await Loading(c, async () =>
        {
            try
            {
                var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
                if (who.ProfileId is not { } id) { c.Fail(Error.Forbidden("no_account")); return; }
                // the reads need nothing of each other and each has its own connection, so the page waits for the slowest one and not for all of them in a row
                await ReadOptionsAsync(c.Ct);
                await Task.WhenAll(ReadLanguagesAsync(id, c.Ct), ReadTitlesAsync(c.Ct));
                if (_hero.Count > 0) MediaCards.Preload(c.Request.HttpContext, [MediaCards.BannerPicture(_hero[0])]);
            }
            // an account without its one profile cannot use the user services: the same answer as no account
            catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
        });
    }

    // what one medium's provider can filter by; anime, manga and light novels also name their tags, which the service keeps for a day
    private async Task ReadOptionsAsync(CancellationToken ct)
    {
        if (_query.Query.Kind is not { } kind) return;
        try
        {
            _query = _query.Narrow(await readOptions.ExecuteAsync<DiscoverFilterOptionsV1>(new ReadDiscoverFilterOptionsDataV1(_query.ScopesOf(false)[0], includesNames: kind.Subtype is not null), ct));
        }
        catch (SecurityException) { _query = _query.Narrow(null); }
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
        // what the provider filters comes after the page, by its pager
        try { await Task.WhenAll(_query.Narrowed ? Task.CompletedTask : _query.IsGrid ? ReadGridAsync(ct) : ReadStartAsync(ct), ReadChoicesAsync(ct)); }
        catch (SecurityException) { /* the Library module is off or the right is missing: nothing comes */ }
    }

    private async Task ReadGridAsync(CancellationToken ct)
    {
        var reading = ReadStoredAsync(_query.Grid(), ct);
        var own = _query is { AsksOnline: true, Query.Number: 1 } ? readLibrary.ExecuteAsync<Jularr.Backend.Data.PageResult<LibraryItemV1>>(_query.Own(), ct) : null;
        await Task.WhenAll(reading, own ?? Task.CompletedTask);
        var read = await reading;
        _read = read.Count;
        _titles = _query.Cut(read);
        if (own is null) return;

        // what is here stands first, also a title the library knows under another name
        var found = (await own).Items;
        var here = found.Select(x => x.Id).ToHashSet();
        _own = [.. _query.Fitting(found.Concat(_titles.Where(x => x.MediaStateTypeId == MediaStateType.Available && !here.Contains(x.Id))))];
        here.UnionWith(_own.Select(x => x.Id));
        _titles = [.. _query.Fitting(_titles.Where(x => !here.Contains(x.Id)))];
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
        var continuing = readContinue.ExecuteAsync<BaseDataList<ContinueItemV1>>(StartedTitles.Of(kind), ct);
        var watchlist = readWatchlist.ExecuteAsync<Jularr.Backend.Data.PageResult<LibraryItemV1>>(new ReadWatchlistParametersV1(1, Top, types, subtypes, includeDetails: true), ct);
        var recent = readLibrary.ExecuteAsync<Jularr.Backend.Data.PageResult<LibraryItemV1>>(new ReadLibraryParametersV1(types, pageSize: Top, mediaSubtypeIds: subtypes, includeDetails: true), ct);
        await Task.WhenAll(ReadBannerAsync(ct), continuing, watchlist, recent);
        _started = [.. await continuing];
        _watchlist = (await watchlist).Items;
        _recent = (await recent).Items;
    }

    // the trending titles, the banner, the rows of a finished title and those of a genre
    private async Task ReadBannerAsync(CancellationToken ct)
    {
        var kind = _query.Query.Kind;
        var scopes = _query.ScopesOf(true);
        var bannerScopes = kind is null ? DiscoverQuery.AllScopes : scopes;
        var trending = ReadStoredAsync(new ReadDiscoverStoredDataV1(scopes, DiscoverFeedType.Trending, includeDetails: true), ct);
        var fitting = readTaste.ExecuteAsync<BaseDataList<DiscoverTasteShelfV1>>(new ReadDiscoverTasteDataV1(bannerScopes, ofEachType: kind is not null), ct);
        var finished = readSeeds.ExecuteAsync<BaseDataList<DiscoverSeedV1>>(new ReadDiscoverTasteDataV1(bannerScopes), ct);
        await Task.WhenAll(trending, fitting, finished);
        var seeds = (await finished).Where(x => x.WorkIds.Length >= FewestOfGenre).ToArray();
        _titles = await trending;
        var taste = await fitting;

        // what fits the person, else what is trending in that medium: one title of every medium, then a second one, so the banner has nearly always something of each
        var perScope = kind is null ? 2 : Heroes;
        var fits = taste.Where(s => s.GenreId is null).GroupBy(s => s.ScopeSlug).ToDictionary(g => g.Key, g => g.SelectMany(Ids).Distinct().Take(BannerPool).ToArray());
        var bare = bannerScopes.Where(slug => fits.GetValueOrDefault(slug) is not { Length: > 0 }).ToArray();
        var instead = await Task.WhenAll(bare.Select(async slug => (Slug: slug,
            Titles: kind is not null ? _titles : await ReadStoredAsync(new ReadDiscoverStoredDataV1([slug], DiscoverFeedType.Trending, includeDetails: true), ct))));
        // another choice every few minutes; coming back from a title shows the same one
        var random = new Random((int)(DateTime.UtcNow.Ticks / TimeSpan.FromMinutes(10).Ticks));
        var picks = bannerScopes.Select(slug => (fits.GetValueOrDefault(slug) is { Length: > 0 } own ? own : [.. instead.First(x => x.Slug == slug).Titles.Take(BannerPool).Select(x => x.Id)])
            .OrderBy(_ => random.Next()).ToArray()).Where(ids => ids.Length > 0).OrderBy(_ => random.Next()).ToArray();

        var rows = taste.Where(s => s.GenreId is not null).GroupBy(s => s.GenreId!.Value)
            .Select(g => (Genre: g.Key, Ids: Mixed([.. g.Select(shelf => Ids(shelf).ToArray())]).Distinct().Take(RowLength).ToArray())).Where(row => row.Ids.Length >= FewestOfGenre).ToArray();

        var known = _titles.Concat(instead.SelectMany(x => x.Titles)).DistinctBy(x => x.Id).ToDictionary(x => x.Id);
        var missing = picks.SelectMany(ids => ids).Concat(rows.SelectMany(row => row.Ids)).Concat(seeds.SelectMany(x => x.WorkIds.Prepend(x.WorkId))).Where(id => !known.ContainsKey(id)).Distinct().ToArray();
        foreach (var part in await Task.WhenAll(missing.Chunk(MediaListQuery.PageSize).Select(ids => ReadStoredAsync(new ReadDiscoverStoredDataV1(includeDetails: true, workIds: ids), ct))))
            foreach (var x in part) known[x.Id] = x;

        // a title without any picture is no banner
        var usable = Mixed([.. picks.Select(ids => Known(ids).Where(MediaCards.HasBanner).ToArray())]).DistinctBy(x => x.Id).ToArray();
        // with few media the banner takes more of each
        _hero = [.. usable.Take(Math.Max(Heroes, picks.Length * perScope))];
        _genreRows = [.. rows.Select(row => (GenreWords.Of(row.Genre), Known(row.Ids))).Where(row => row.Item2.Length >= FewestOfGenre).Take(GenreRows)];

        // where every medium is mixed, each names its newest title only
        _seedRows = [.. seeds.Where(x => known.ContainsKey(x.WorkId)).Select(x => (Seed: known[x.WorkId], Titles: Known(x.WorkIds))).Where(row => row.Titles.Length >= FewestOfGenre)
            .GroupBy(row => (row.Seed.MediaSubtypeId is null ? row.Seed.MediaTypeId : default, row.Seed.MediaSubtypeId)).SelectMany(g => g.Take(kind is null ? 1 : SeedRows)).Take(SeedRows)];

        DiscoverStoredItemV1[] Known(long[] ids) => [.. ids.Select(id => known.GetValueOrDefault(id)).OfType<DiscoverStoredItemV1>()];
    }

    private static IEnumerable<long> Ids(DiscoverTasteShelfV1 shelf) => shelf.Items.Select(x => x.WorkId).Concat(shelf.CatalogItems.Select(x => x.WorkId));

    // the first of each list, then the second of each
    private static IEnumerable<T> Mixed<T>(T[][] lists) => lists.SelectMany(list => list.Select((x, at) => (At: at, Item: x))).OrderBy(x => x.At).Select(x => x.Item);

    public override void Define(PageBody page)
    {
        MediaPages.Head(page, "explore.title", Route, _query.Query.Kind, _texts);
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
            Query = query.Search.Length > 0 ? query.Search : null, Keep = query.Keep,
            FilterHref = FilterSheet.Opener(SheetId), FilterCount = query.Filter.Count + (_query.Catalog?.Count ?? 0),
            SortFields = [.. DiscoverQuery.Sorts.Where(s => !_query.Narrowed || s.Sort is not { } sort || _query.Catalog!.Offered.Sorts.Contains(sort))
                .Select(s => new MediaSortField("explore.sort." + (s.Word.Length == 0 ? "recommended" : s.Word), _query.SortHref(s.Word), s.Word == _query.Sort))],
            DirectionHref = _query.Narrowed ? null : _query.DirectionHref, Descending = !_query.Reversed,
            View = new MediaView(query.List ? MediaViewMode.List : MediaViewMode.Tiles, query.Size, query.ViewHref(false), query.ViewHref(true)) { SaveTo = MediaSizePage.Path },
        });
        page.Add(new FilterSheet(SheetId, "mediafilter.title", query.Path)
        {
            // the sheet sends the provider's filters itself
            Keep = [.. query.SheetKeep.Where(x => !CatalogChoice.Names.Contains(x.Name))], ResetHref = _query.UnfilteredHref,
            Sections = query.Filter.Sections(_texts, _genres, _sound, _subtitles, [_first, _second], _year, query.FilterHref, _query.Catalog?.Sections() ?? []),
        });
        var chips = query.Filter.Chips(_texts, query.FilterHref);
        if (_query.Narrowed)
        {
            // the last chip takes all off
            chips = [.. chips.SkipLast(1), .. _query.Catalog!.Chips(_texts, pair => (query with { Extra = [.. query.Extra.Where(x => x != pair)], Number = 1 }).Href),
                new Chip(_query.UnfilteredHref, "mediafilter.reset")];
        }
        if (chips.Length > 0) page.Add(new Chips("mediafilter.set", chips));
        if (_query.Dropped) page.Add(new Muted(_query.Narrowed ? "dfilter.dropped" : "dfilter.dropped-search"));
    }

    private void AddGrid(PageBody page)
    {
        var query = _query.Query;
        if (_query.Narrowed)
        {
            Titles([], null, DiscoverEntries.Id, null);
            page.Add(_online ? new Deferred(DiscoverFound.PartHref(_query), 320) : DiscoverFound.Next(_query, query.Number));
            return;
        }
        if (_query.AsksOnline)
        {
            // the answers of the net come last, so nothing that stands already moves
            if (_own.Count > 0)
                Titles(_own, "explore.search.own", null, _own.Count >= MediaListQuery.PageSize ? (query with { BasePath = MyLibraryPage.Path, Extra = [] }).Href : null);
            Titles(_titles, "explore.search.net", DiscoverEntries.Id, null);
            page.Add(_online ? new Deferred(_query.PartHref(DiscoverOnline.Route), 320) : DiscoverEntries.Next(_query, _read));
            return;
        }
        if (_titles.Count == 0 && query.Number == 1)
        {
            page.Add(_query.Search is not null || query.Filter.Count > 0
                ? new EmptyState(Ic.Search, "explore.nohit", "explore.nohit_text", query.ResetHref, "explore.reset", Ic.X)
                : new EmptyState(Ic.Spark, "explore.none", "explore.none_text"));
            return;
        }

        Titles(_titles, null, DiscoverEntries.Id, null);
        page.Add(DiscoverEntries.Next(_query, _read));

        void Titles(IReadOnlyList<LibraryItemV1> titles, string? titleKey, string? id, string? allHref) => page.Add(query.List
            ? new MediaItemList(DiscoverEntries.Rows(titles, _query, _texts, _first, _second)) { TitleKey = titleKey, AllHref = allHref, ListId = id, Size = query.Size, EagerFirst = MediaListQuery.FirstSeen }
            : new MediaRow(DiscoverEntries.Cards(titles, _query, _texts, _first, _second)) { TitleKey = titleKey, AllHref = allHref, Wrap = true, ListId = id, Size = query.Size, EagerFirst = MediaListQuery.FirstSeen });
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

        if (_hero.Count > 0) page.Add(new HeroCarousel("hero", [.. _hero.Select(x => MediaCards.Hero(x, _texts, MediaCards.DetailsHref(x.Id), _query.Query.Here))]) { Seconds = 8, Thin = true });

        // the row stands in its own part, also when it is empty, so that taking a title out changes this part only
        page.Add(new SwapPart(ContinueHidePage.Part, _started.Count == 0 ? [] : [RowOf(StartedTitles.TextKey(kind), null, _started, (x, _) => StartedTitles.Card(x, _query.Query, _texts), (x, _) => StartedTitles.Item(x, _query.Query, _texts))]));
        if (_started.Count > 0) page.Add(ContinueHidePage.HiddenForm(_query.Query.Here));
        Because(0);
        Row(page, "explore.top10", _query.ListHref("top"), [.. _titles.Take(Top)], (x, at) => Card(x, mixed, at + 1), (x, at) => Item(x, mixed, at + 1));
        Row(page, "explore.watchlist", "/favorites", _watchlist, (x, _) => Card(x, mixed), (x, _) => Item(x, mixed));
        Row(page, "explore.recent", kind is null ? MyLibraryPage.Path : MyLibraryPage.Path + "/" + kind.Key, _recent, (x, _) => Card(x, mixed), (x, _) => Item(x, mixed));
        Because(1);
        Row(page, "explore.trending", _query.ListHref("trend"), [.. _titles.Take(RowLength)], (x, _) => Card(x, mixed), (x, _) => Item(x, mixed));
        foreach (var (genre, titles) in _genreRows)
            Row(page, null, _query.Query.FilterHref(_query.Query.Filter.Cleared with { Genres = [genre] }), titles, (x, _) => Card(x, mixed), (x, _) => Item(x, mixed), GenreWords.Shown(_texts, genre));

        // what goes with a title the person finished; all of them are on its own page
        void Because(int at)
        {
            if (at >= _seedRows.Length) return;
            var (seed, titles) = _seedRows[at];
            var how = seed.MediaTypeId switch { MediaType.Movie or MediaType.Series => "watched", MediaType.Music => "heard", MediaType.Game => "played", _ => "read" };
            Row(page, null, TitlePage.AddressOf(seed.Id) + "?tab=" + TitleBody.Similar, titles, (x, _) => Card(x, mixed), (x, _) => Item(x, mixed), MediaCards.Fill(_texts, "explore.because." + how, seed.Title));
        }
    }

    private int _rows;

    private void Row<T>(PageBody page, string? titleKey, string? allHref, IReadOnlyList<T> titles, Func<T, int, MediaCard> card, Func<T, int, MediaItem> item, string? title = null)
    {
        if (titles.Count > 0) page.Add(RowOf(titleKey, allHref, titles, card, item, title));
    }

    private IComponent RowOf<T>(string? titleKey, string? allHref, IReadOnlyList<T> titles, Func<T, int, MediaCard> card, Func<T, int, MediaItem> item, string? title = null)
    {
        // the row under the banner is seen when the page opens
        var first = _rows++ == 0 ? MediaListQuery.FirstSeen : 0;
        return _query.Query.List
            ? new MediaItemList([.. titles.Take(StartedTitles.Rows).Select(item)]) { TitleKey = titleKey, Title = title, AllHref = allHref, Size = _query.Query.Size, EagerFirst = first }
            : new MediaRow([.. titles.Select(card)]) { TitleKey = titleKey, Title = title, AllHref = allHref, Size = _query.Query.Size, EagerFirst = first };
    }

    private LanguageFlag[] Flags(LibraryItemV1 x) => MediaCards.Languages(x.AudioLanguages, x.SubtitleLanguages, _first, _second);

    private MediaCard Card(LibraryItemV1 x, bool mixed, int? rank = null) => MediaCards.Card(x, _texts, mixed, MediaCards.DetailsHref(x.Id), Flags(x), FavoriteHearts.Of(x, _query.Query.Here), rank: rank, back: _query.Query.Here);

    private MediaItem Item(LibraryItemV1 x, bool mixed, int? rank = null) => MediaCards.Item(x, _texts, mixed, MediaCards.DetailsHref(x.Id), Flags(x), FavoriteHearts.Of(x, _query.Query.Here), rank: rank,
        genres: x is DiscoverStoredItemV1 stored ? GenreWords.Of(stored.GenreIds) : null, back: _query.Query.Here);
}

// the account, who it is, its profile; on the start page the trending titles, the taste, the finished titles, the banner's missing titles, what is started, the watchlist and the library; the filter's genres and languages
[Budget(Calls = 12, Trips = 48, Kb = 450)]
[Page(Route, Base.Service.Permissions.Session)]
public sealed class DiscoverPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadDiscoverStoredV1 readStored, ReadDiscoverStoredOptionsV1 readGenres,
    ReadDiscoverTasteV1 readTaste, ReadDiscoverSeedsV1 readSeeds, ReadContinueV1 readContinue, ReadWatchlistV1 readWatchlist, ReadLibraryV1 readLibrary, ReadLibraryFilterOptionsV1 readLanguages, ReadDiscoverFilterOptionsV1 readOptions, TextCatalog catalog)
    : DiscoverBase(bridge, authentication, readProfile, readStored, readGenres, readTaste, readSeeds, readContinue, readWatchlist, readLibrary, readLanguages, readOptions, catalog)
{
    public override ValueTask Load(PageContext c) => LoadKind(c, null);
}

[Budget(Calls = 12, Trips = 48, Kb = 450)]
[Page(DiscoverBase.Route + "/{kind}", Base.Service.Permissions.Session)]
public sealed class DiscoverKindPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadDiscoverStoredV1 readStored, ReadDiscoverStoredOptionsV1 readGenres,
    ReadDiscoverTasteV1 readTaste, ReadDiscoverSeedsV1 readSeeds, ReadContinueV1 readContinue, ReadWatchlistV1 readWatchlist, ReadLibraryV1 readLibrary, ReadLibraryFilterOptionsV1 readLanguages, ReadDiscoverFilterOptionsV1 readOptions, TextCatalog catalog)
    : DiscoverBase(bridge, authentication, readProfile, readStored, readGenres, readTaste, readSeeds, readContinue, readWatchlist, readLibrary, readLanguages, readOptions, catalog)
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

        await bridge.LoadingAsync(c, async () =>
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
        }, new() { SignedOut = true });
    }

    public override IComponent Define() =>
        new El(Tag.Ul, [.. DiscoverEntries.Of(_titles, _query, _texts, _first, _second), DiscoverEntries.Next(_query, _read)]).Class(_query.Query.List ? "media-items" : "media-list");
}
