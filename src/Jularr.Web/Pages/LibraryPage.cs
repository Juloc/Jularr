using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Library.V1;
using Jularr.Backend.Service.User.Profile.V1;

namespace Jularr.Web.Pages;

/// <summary>One medium of the library: the word in the address, its name and what the service filters by (a type lists its titles without subtype).</summary>
public sealed record LibraryKind(string Key, string TextKey, MediaType? Type, MediaSubtype? Subtype = null)
{
    public static readonly IReadOnlyList<LibraryKind> All =
    [
        new("filme", "rules.media.movie", MediaType.Movie), new("serien", "rules.media.series", MediaType.Series), new("anime", "rules.media.anime", null, MediaSubtype.Anime),
        new("manga", "rules.media.manga", null, MediaSubtype.Manga), new("lightnovels", "rules.media.lightnovel", null, MediaSubtype.LightNovel), new("buecher", "rules.media.book", MediaType.Book),
        new("musik", "rules.media.music", MediaType.Music), new("spiele", "rules.media.game", MediaType.Game),
    ];
}

/// <summary>What the address of the library asks for. <see cref="Kind"/> null is "Alles", every medium mixed.</summary>
public sealed record LibraryQuery(LibraryKind? Kind, string Search, LibrarySortType Sort, bool List, int? Size, int Number)
{
    public const int PageSize = 48;

    // the service refuses an offset above PageRequest.MaximumOffset
    private const int LastNumber = (int)(Jularr.Backend.Data.PageRequest.MaximumOffset / PageSize);

    private static readonly (LibrarySortType Sort, string Word)[] Sorts =
        [(LibrarySortType.RecentlyAdded, "added"), (LibrarySortType.Title, "title"), (LibrarySortType.Year, "year"), (LibrarySortType.Progress, "progress")];

    public static LibraryQuery Read(PageContext c, LibraryKind? kind)
    {
        var search = new string([.. (c.Query("q") ?? "").Where(ch => !char.IsControl(ch))]).Trim();
        var sort = Sorts.FirstOrDefault(x => x.Word == c.Query("sort")).Sort;
        return new(kind, search.Length > 200 ? search[..200] : search, sort == default ? LibrarySortType.RecentlyAdded : sort,
            c.Query("view") == "liste", MediaView.ReadSize(c.Query("size")), Math.Clamp(c.QueryInt("p") ?? 1, 1, LastNumber));
    }

    public string Path => Kind is null ? MyLibraryPage.Path : MyLibraryPage.Path + "/" + Kind.Key;

    public bool HasNext(int count) => count == PageSize && Number < LastNumber;

    private IEnumerable<(string Name, string Value)> Pairs(bool search, bool size)
    {
        if (Sort != LibrarySortType.RecentlyAdded) yield return ("sort", Sorts.First(x => x.Sort == Sort).Word);
        if (List) yield return ("view", "liste");
        if (size && Size is { } step) yield return ("size", step.ToString(CultureInfo.InvariantCulture));
        if (search && Search.Length > 0) yield return ("q", Search);
    }

    /// <summary>The hidden fields of the bar's form: the search field and the size slider send their own.</summary>
    public (string Name, string Value)[] Keep => [.. Pairs(search: false, size: false)];

    private static string Join(string path, IEnumerable<(string Name, string Value)> pairs)
    {
        var query = string.Join('&', pairs.Select(p => p.Name + "=" + Uri.EscapeDataString(p.Value)));
        return query.Length == 0 ? path : path + "?" + query;
    }

    public string Href => Join(Path, Pairs(search: true, size: true));

    /// <summary>The same list without the search.</summary>
    public string ResetHref => (this with { Search = "" }).Href;

    public string SortHref(LibrarySortType sort) => (this with { Sort = sort }).Href;

    public string ViewHref(bool list) => (this with { List = list }).Href;

    public static IEnumerable<(LibrarySortType Sort, string Word)> SortFields => Sorts;

    private IEnumerable<(string, string)> Paged(int number) => Pairs(search: true, size: true).Append(("p", number.ToString(CultureInfo.InvariantCulture)));

    /// <summary>The next titles: the page's own address (without script) and the part that adds them to the list in place.</summary>
    public Pager Next(int count) => new(HasNext(count) ? Join(Path, Paged(Number + 1)) : null)
    {
        Part = HasNext(count) ? Join(LibraryRows.Route, Kind is null ? Paged(Number + 1) : Paged(Number + 1).Prepend(("kind", Kind.Key))) : null,
        Into = LibraryRows.ListId,
    };
}

/// <summary>The titles of one page of the library with the person's own languages, read as the mapped account.</summary>
public sealed record LibraryTitles(IReadOnlyList<LibraryItemV1> Items, IReadOnlyList<ContinueItemV1> Started, string? FirstLanguage, string? SecondLanguage)
{
    /// <summary>Null after <see cref="PageContext.Fail"/>: no mapped account. <paramref name="continueReader"/> is given only where the "continue" row stands.</summary>
    public static async ValueTask<LibraryTitles?> ReadAsync(PageContext c, LibraryQuery query, BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile,
        ReadLibraryV1 read, ReadContinueV1? continueReader = null)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return null; }
        IReadOnlyList<LibraryItemV1> items = [];
        IReadOnlyList<ContinueItemV1> started = [];
        ReadProfileResultV1? profile = null;
        try
        {
            var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            if (who.ProfileId is not { } id) { c.Fail(Error.Forbidden("no_account")); return null; }
            try { profile = await readProfile.ExecuteAsync<ReadProfileResultV1>(new ReadProfileParametersV1(id), c.Ct); }
            catch (SecurityException) { /* no right to the profile: no language flags */ }
            try
            {
                var parameters = new ReadLibraryParametersV1(query.Kind?.Type is { } type ? [type] : null, query.Search.Length > 0 ? query.Search : null, query.Sort, query.Number, LibraryQuery.PageSize,
                    query.Kind?.Subtype is { } subtype ? [subtype] : null);
                items = (await read.ExecuteAsync<Jularr.Backend.Data.PageResult<LibraryItemV1>>(parameters, c.Ct)).Items;
                if (continueReader is not null) started = [.. await continueReader.ExecuteAsync<BaseDataList<ContinueItemV1>>(new ReadContinueParametersV1(), c.Ct)];
            }
            catch (SecurityException) { /* the Library module is off or the right is missing: nothing comes */ }
        }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); return null; }
        return new(items, started, profile?.FirstContentLanguage, profile?.SecondContentLanguage);
    }

    public IComponent[] Entries(TextSet texts, LibraryQuery query) => [.. Items.Select(x =>
    {
        var flags = MediaCards.Languages(x.AudioLanguages, x.SubtitleLanguages, FirstLanguage, SecondLanguage);
        IComponent part = query.List
            ? MediaCards.Item(x, texts, query.Kind is null, MediaCards.DetailsHref(x.Id), flags)
            : MediaCards.Card(x, texts, query.Kind is null, MediaCards.DetailsHref(x.Id), flags);
        return (IComponent)new El(Tag.Li, part);
    })];
}

/// <summary>
/// The person's library: <c>/library</c> (every medium mixed, with "continue" on top of the tiles) and <c>/library/{kind}</c>. Search, sort and view (tiles with their size, or a list) live in base's <see cref="MediaListBar"/>;
/// the titles come in pages of <see cref="LibraryQuery.PageSize"/>, the next ones added in place by base's <see cref="Pager"/> (<see cref="LibraryRows"/>). The grid and the list are written here with base's classes,
/// not as <see cref="MediaRow"/> and <see cref="MediaItemList"/>, because those give their list no id for the pager to add to.
/// </summary>
public abstract class LibraryBase(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadLibraryV1 read, ReadContinueV1 continueReader, TextCatalog catalog) : Page
{
    private LibraryQuery _query = null!;
    private LibraryTitles? _titles;
    private TextSet _texts = TextSet.Empty;

    protected async ValueTask LoadKind(PageContext c, LibraryKind? kind)
    {
        _query = LibraryQuery.Read(c, kind);
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        var withStarted = kind is null && !_query.List && _query.Search.Length == 0 && _query.Number == 1;
        _titles = await LibraryTitles.ReadAsync(c, _query, bridge, authentication, readProfile, read, withStarted ? continueReader : null);
    }

    public override void Define(PageBody page)
    {
        var kind = _query.Kind;
        var titles = _titles!;
        var word = kind?.TextKey ?? "mylibrary.title";
        // no title row (the owner's choice for wide screens): the page is named for screen readers by a hidden heading
        page.Title(word);
        page.WithoutHead().Add(new El(Tag.H1, new Compose((ref Html h) => h.T(word))).Class("sr-only"));
        page.Place(MyLibraryPage.Path);
        page.TopBarSlot(new MediaSwitch(System.Net.WebUtility.HtmlDecode(System.Text.Encoding.UTF8.GetString(_texts.Get(kind?.TextKey ?? "mylibrary.all"))),
        [
            MenuItem.Link("mylibrary.all", MyLibraryPage.Path, current: kind is null),
            .. LibraryKind.All.Select(k => MenuItem.Link(k.TextKey, MyLibraryPage.Path + "/" + k.Key, current: k == kind)),
        ]));

        page.Add(new MediaListBar(_query.Path, "mylibrary.lists")
        {
            TopBarSearch = true, Query = _query.Search.Length > 0 ? _query.Search : null, Keep = _query.Keep,
            SortFields = [.. LibraryQuery.SortFields.Select(f => new MediaSortField("mylibrary.sort." + f.Word, _query.SortHref(f.Sort), f.Sort == _query.Sort))],
            View = new MediaView(_query.List ? MediaViewMode.List : MediaViewMode.Tiles, _query.Size, _query.ViewHref(false), _query.ViewHref(true)),
        });

        if (titles.Items.Count == 0 && _query.Number == 1)
        {
            page.Add(_query.Search.Length > 0
                ? new EmptyState(Ic.Search, "mylibrary.none", "mylibrary.none_text", _query.ResetHref, "mylibrary.reset", Ic.X)
                : new EmptyState(Ic.Archive, "mylibrary.empty", "mylibrary.empty_text"));
            return;
        }

        var started = titles.Started.Count > 0;
        if (started)
            page.Add(new MediaRow([.. titles.Started.Select(x => MediaCards.Card(x, _texts, true, MediaCards.DetailsHref(x.WorkId)))]) { TitleKey = "mylibrary.continue" });

        var list = new El(Tag.Ul, titles.Entries(_texts, _query)).Class(_query.List ? "media-items" : "media-list").Set(Attr.Id, LibraryRows.ListId);
        var section = new El(Tag.Section).Class("media-row").Class("stack").Class("s");
        if (_query.List) section.Class("media-item-list");
        else if (_query.Size is { } size) section.Class("sized").Class("media-size-" + size.ToString(CultureInfo.InvariantCulture));
        // the head of the grid like the head of a row above it (base's MediaRow writes the same)
        if (started) section.Add(new El(Tag.Div, new El(Tag.H2, new Compose((ref Html h) => h.T("mylibrary.all"))).Class("ct")).Class("cluster").Class("between"));
        section.Add(_query.List ? list : new El(Tag.Div, list).Class("media-wrap"));
        page.Add(section);
        page.Add(_query.Next(titles.Items.Count));
    }
}

// the account, who it is, its profile, the titles and what is started
[Budget(Calls = 4, Trips = 12)]
[Page(Path, Base.Service.Permissions.Session)]
public sealed class MyLibraryPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadLibraryV1 read, ReadContinueV1 continueReader, TextCatalog catalog)
    : LibraryBase(bridge, authentication, readProfile, read, continueReader, catalog)
{
    public const string Path = "/library";

    public override ValueTask Load(PageContext c) => LoadKind(c, null);
}

[Budget(Calls = 4, Trips = 12)]
[Page(MyLibraryPage.Path + "/{kind}", Base.Service.Permissions.Session)]
public sealed class MyLibraryKindPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadLibraryV1 read, ReadContinueV1 continueReader, TextCatalog catalog)
    : LibraryBase(bridge, authentication, readProfile, read, continueReader, catalog)
{
    public override ValueTask Load(PageContext c)
    {
        if (LibraryKind.All.FirstOrDefault(k => k.Key == c.Route("kind")) is { } kind) return LoadKind(c, kind);
        c.Fail(Error.NotFound());
        return ValueTask.CompletedTask;
    }
}

/// <summary>The next titles of the library for base's Pager: one list with the entries and, while more may come, the next pager.</summary>
[Budget(Calls = 4, Trips = 12)]
[Part(Route, Base.Service.Permissions.Session)]
public sealed class LibraryRows(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadLibraryV1 read, TextCatalog catalog) : Part
{
    public const string Route = "/library-rows";
    public const string ListId = "library-titles";

    private LibraryQuery _query = null!;
    private LibraryTitles? _titles;
    private TextSet _texts = TextSet.Empty;

    public override async ValueTask Load(PageContext c)
    {
        _query = LibraryQuery.Read(c, LibraryKind.All.FirstOrDefault(k => k.Key == c.Query("kind")));
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        _titles = await LibraryTitles.ReadAsync(c, _query, bridge, authentication, readProfile, read);
    }

    public override IComponent Define() =>
        new El(Tag.Ul, [.. _titles!.Entries(_texts, _query), _query.Next(_titles.Items.Count)]).Class(_query.List ? "media-items" : "media-list");
}
