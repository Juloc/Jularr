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
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Pages;

/// <summary>The titles of one page of the library with the person's own languages, read as the mapped account.</summary>
public sealed record LibraryTitles(IReadOnlyList<LibraryItemV1> Items, IReadOnlyList<ContinueItemV1> Started, string? FirstLanguage, string? SecondLanguage)
{
    /// <summary>Null after <see cref="PageContext.Fail"/>: no mapped account. <paramref name="continueReader"/> is given only where the "continue" row stands.</summary>
    public static async ValueTask<LibraryTitles?> ReadAsync(PageContext c, MediaListQuery query, BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile,
        ReadLibraryV1 read, ReadContinueV1? continueReader = null, ReadLibraryFilterOptionsV1? options = null)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return null; }
        IReadOnlyList<LibraryItemV1> items = [];
        IReadOnlyList<ContinueItemV1> started = [];
        ReadProfileResultV1? profile = null;
        var choices = new LibraryFilterOptionsV1([], [], []);
        try
        {
            var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            if (who.ProfileId is not { } id) { c.Fail(Error.Forbidden("no_account")); return null; }
            // the reads need nothing of each other and each has its own connection, so the page waits for the slowest one and not for all of them in a row
            await Task.WhenAll(ReadLanguagesAsync(), ReadTitlesAsync());

            async Task ReadLanguagesAsync()
            {
                try { profile = await readProfile.ExecuteAsync<ReadProfileResultV1>(new ReadProfileParametersV1(id), c.Ct); }
                catch (SecurityException) { /* no right to the profile: no language flags */ }
            }

            async Task ReadTitlesAsync()
            {
                try
                {
                    MediaType[]? types = query.Kind?.Type is { } type ? [type] : null;
                    MediaSubtype[]? subtypes = query.Kind?.Subtype is { } subtype ? [subtype] : null;
                    var f = query.Filter;
                    var parameters = new ReadLibraryParametersV1(types, query.Search.Length > 0 ? query.Search : null, query.Sort, query.Number, MediaListQuery.PageSize, subtypes, f.YearFrom, f.YearTo,
                        f.AvailabilityTypeIds, f.ProgressStateId, f.Genres, f.Sound, f.Subtitles, f.MinimumRating, f.NotGenres, includeDetails: query.List);
                    var titles = read.ExecuteAsync<Jularr.Backend.Data.PageResult<LibraryItemV1>>(parameters, c.Ct);
                    // the choices are those of the medium, not narrowed by what is chosen already
                    var choosing = options?.ExecuteAsync<LibraryFilterOptionsV1>(new ReadLibraryParametersV1(types, mediaSubtypeIds: subtypes, availabilityTypeIds: f.AvailabilityTypeIds), c.Ct);
                    var continuing = continueReader?.ExecuteAsync<BaseDataList<ContinueItemV1>>(new ReadContinueParametersV1(), c.Ct);
                    await Task.WhenAll(titles, choosing ?? Task.CompletedTask, continuing ?? Task.CompletedTask);
                    items = (await titles).Items;
                    if (choosing is not null) choices = await choosing;
                    if (continuing is not null) started = [.. await continuing];
                }
                catch (SecurityException) { /* the Library module is off or the right is missing: nothing comes */ }
            }
        }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); return null; }
        return new(items, started, profile?.FirstContentLanguage, profile?.SecondContentLanguage) { Choices = choices };
    }

    public LibraryFilterOptionsV1 Choices { get; init; } = new([], [], []);

    public IComponent[] Entries(TextSet texts, MediaListQuery query, TimeZoneInfo zone) => [.. Items.Select(x =>
    {
        var flags = MediaCards.Languages(x.AudioLanguages, x.SubtitleLanguages, FirstLanguage, SecondLanguage);
        IComponent part = query.List
            ? MediaCards.Item(x, texts, query.Kind is null, MediaCards.DetailsHref(x.Id), flags, zone: zone)
            : MediaCards.Card(x, texts, query.Kind is null, MediaCards.DetailsHref(x.Id), flags);
        return (IComponent)new El(Tag.Li, part);
    })];
}

/// <summary>
/// The person's library: <c>/library</c> (every medium mixed, with "continue" on top of the tiles) and <c>/library/{kind}</c>. Search, filter (<see cref="MediaFilter"/>), sort and view (tiles with their size, or a list) live in base's <see cref="MediaListBar"/>;
/// the titles come in pages of <see cref="MediaListQuery.PageSize"/>, the next ones added in place by base's <see cref="Pager"/> (<see cref="LibraryRows"/>). The grid and the list are written here with base's classes,
/// not as <see cref="MediaRow"/> and <see cref="MediaItemList"/>, because those give their list no id for the pager to add to.
/// </summary>
public abstract class LibraryBase(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadLibraryV1 read, ReadContinueV1 continueReader, ReadLibraryFilterOptionsV1 options, TextCatalog catalog, IServiceProvider services) : Page
{
    private const string SheetId = "filter";

    private MediaListQuery _query = null!;
    private LibraryTitles? _titles;
    private TextSet _texts = TextSet.Empty;
    private int _year;
    private TimeZoneInfo _zone = TimeZoneInfo.Utc;

    protected async ValueTask LoadKind(PageContext c, LibraryKind? kind)
    {
        _query = MediaListQuery.Read(c, MyLibraryPage.Path, kind, MediaFilterParts.All, hereIsDefault: true);
        _year = DateTime.UtcNow.Year;
        _zone = services.GetService<Zones>()?.For(c.Caller) ?? TimeZoneInfo.Utc;
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        var withStarted = kind is null && !_query.List && _query.Search.Length == 0 && _query.Filter.Count == 0 && _query.Number == 1;
        _titles = await LibraryTitles.ReadAsync(c, _query, bridge, authentication, readProfile, read, withStarted ? continueReader : null, options);
        if (_titles is { } titles)
            MediaCards.Preload(c.Request.HttpContext, titles.Started.Select(x => x.PosterUrl).Concat(titles.Items.Select(x => x.PosterUrl)).Take(4).Select(url => MediaCards.Image(url, MediaCards.PosterWidth)));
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
            FilterHref = FilterSheet.Opener(SheetId), FilterCount = _query.Filter.Count,
            SortFields = [.. MediaListQuery.SortFields.Select(f => new MediaSortField("mylibrary.sort." + f.Word, _query.SortHref(f.Sort), f.Sort == _query.Sort))],
            View = new MediaView(_query.List ? MediaViewMode.List : MediaViewMode.Tiles, _query.Size, _query.ViewHref(false), _query.ViewHref(true)),
        });

        page.Add(new FilterSheet(SheetId, "mediafilter.title", _query.Path)
        {
            Keep = _query.SheetKeep, ResetHref = _query.FilterHref(_query.Filter.Cleared),
            Sections = _query.Filter.Sections(GenreWords.Order(_texts, titles.Choices.Genres), titles.Choices.AudioLanguages, titles.Choices.SubtitleLanguages, [titles.FirstLanguage, titles.SecondLanguage], _year),
        });
        var chips = _query.Filter.Chips(_texts, _query.FilterHref);
        if (chips.Length > 0) page.Add(new Chips("mediafilter.set", chips));

        if (titles.Items.Count == 0 && _query.Number == 1)
        {
            page.Add(_query.Search.Length > 0 || _query.Filter.Count > 0
                ? new EmptyState(Ic.Search, "mylibrary.none", "mylibrary.none_text", _query.ResetHref, "mylibrary.reset", Ic.X)
                : new EmptyState(Ic.Archive, "mylibrary.empty", "mylibrary.empty_text"));
            return;
        }

        var started = titles.Started.Count > 0;
        if (started)
            page.Add(new MediaRow([.. titles.Started.Select(x => MediaCards.Card(x, _texts, true, MediaCards.DetailsHref(x.WorkId)))]) { TitleKey = "mylibrary.continue", Size = _query.Size });

        var list = new El(Tag.Ul, titles.Entries(_texts, _query, _zone)).Class(_query.List ? "media-items" : "media-list").Set(Attr.Id, LibraryRows.ListId);
        var section = new El(Tag.Section).Class("media-row").Class("stack").Class("s");
        if (_query.List) section.Class("media-item-list");
        else if (_query.Size is { } size) section.Class("sized").Class("media-size-" + size.ToString(CultureInfo.InvariantCulture));
        // the head of the grid like the head of a row above it (base's MediaRow writes the same)
        if (started) section.Add(new El(Tag.Div, new El(Tag.H2, new Compose((ref Html h) => h.T("mylibrary.all"))).Class("ct")).Class("cluster").Class("between"));
        section.Add(_query.List ? list : new El(Tag.Div, list).Class("media-wrap"));
        page.Add(section);
        page.Add(_query.Next(titles.Items.Count, LibraryRows.Route, LibraryRows.ListId));
    }
}

// the account, who it is, its profile, the titles, the choices of the filter and what is started
[Budget(Calls = 5, Trips = 15)]
[Page(Path, Base.Service.Permissions.Session)]
public sealed class MyLibraryPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadLibraryV1 read, ReadContinueV1 continueReader, ReadLibraryFilterOptionsV1 options, TextCatalog catalog, IServiceProvider services)
    : LibraryBase(bridge, authentication, readProfile, read, continueReader, options, catalog, services)
{
    public const string Path = "/library";

    public override ValueTask Load(PageContext c) => LoadKind(c, null);
}

[Budget(Calls = 5, Trips = 15)]
[Page(MyLibraryPage.Path + "/{kind}", Base.Service.Permissions.Session)]
public sealed class MyLibraryKindPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadLibraryV1 read, ReadContinueV1 continueReader, ReadLibraryFilterOptionsV1 options, TextCatalog catalog, IServiceProvider services)
    : LibraryBase(bridge, authentication, readProfile, read, continueReader, options, catalog, services)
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
public sealed class LibraryRows(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadLibraryV1 read, TextCatalog catalog, IServiceProvider services) : Part
{
    public const string Route = "/library-rows";
    public const string ListId = "library-titles";

    private MediaListQuery _query = null!;
    private LibraryTitles? _titles;
    private TextSet _texts = TextSet.Empty;
    private TimeZoneInfo _zone = TimeZoneInfo.Utc;

    public override async ValueTask Load(PageContext c)
    {
        _query = MediaListQuery.Read(c, MyLibraryPage.Path, LibraryKind.All.FirstOrDefault(k => k.Key == c.Query("kind")), MediaFilterParts.All, hereIsDefault: true);
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        _zone = services.GetService<Zones>()?.For(c.Caller) ?? TimeZoneInfo.Utc;
        _titles = await LibraryTitles.ReadAsync(c, _query, bridge, authentication, readProfile, read);
    }

    public override IComponent Define() =>
        new El(Tag.Ul, [.. _titles!.Entries(_texts, _query, _zone), _query.Next(_titles.Items.Count, Route, ListId)]).Class(_query.List ? "media-items" : "media-list");
}
