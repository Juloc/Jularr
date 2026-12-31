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
using Jularr.Backend.Service.User.Music.V1;
using Jularr.Backend.Service.User.Profile.V1;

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
                    var parameters = new ReadLibraryParametersV1(types, query.Search.Length > 0 ? query.Search : null, query.Sort, query.Number, query.Per, subtypes, f.YearFrom, f.YearTo,
                        f.AvailabilityTypeIds, f.ProgressStateId, f.StoredGenres, f.Sound, f.Subtitles, f.MinimumRating, f.StoredNotGenres, includeDetails: true);      // the cover plays: a card needs to know its file as a row does
                    var titles = read.ExecuteAsync<Jularr.Backend.Data.PageResult<LibraryItemV1>>(parameters, c.Ct);
                    // the choices are those of the medium, not narrowed by what is chosen already
                    var choosing = options?.ExecuteAsync<LibraryFilterOptionsV1>(new ReadLibraryParametersV1(types, mediaSubtypeIds: subtypes, availabilityTypeIds: f.AvailabilityTypeIds), c.Ct);
                    var continuing = continueReader?.ExecuteAsync<BaseDataList<ContinueItemV1>>(StartedTitles.Of(query.Kind), c.Ct);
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

    private LanguageFlag[] Flags(LibraryItemV1 x) => MediaCards.Languages(x.AudioLanguages, x.SubtitleLanguages, FirstLanguage, SecondLanguage);

    public MediaCard[] Cards(TextSet texts, MediaListQuery query) => [.. Items.Select(x => MediaCards.Card(x, texts, query.Kind is null, MediaCards.DetailsHref(x.Id), Flags(x), FavoriteHearts.Of(x, query.Here), back: query.Here, library: true))];

    public MediaItem[] Rows(TextSet texts, MediaListQuery query) => [.. Items.Select(x => MediaCards.Item(x, texts, query.Kind is null, MediaCards.DetailsHref(x.Id), Flags(x), FavoriteHearts.Of(x, query.Here), back: query.Here, library: true))];

    /// <summary>The titles as entries of a list that is there already (the next page).</summary>
    public IComponent[] Entries(TextSet texts, MediaListQuery query) => [.. (query.List ? (IEnumerable<IComponent>)Rows(texts, query) : Cards(texts, query)).Select(x => new El(Tag.Li, x))];
}

/// <summary>
/// The person's library: <c>/library</c> (every medium mixed) and <c>/library/{kind}</c>, the started titles on top. Search, filter (<see cref="MediaFilter"/>), sort and view (tiles with their size, or a list) live in base's <see cref="MediaListBar"/>;
/// the titles come in pages of <see cref="MediaListQuery.PageSize"/>, the next ones added in place by base's <see cref="Pager"/> (<see cref="LibraryRows"/>). /// </summary>
public abstract class LibraryBase(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadLibraryV1 read, ReadContinueV1 continueReader, ReadLibraryFilterOptionsV1 options, TextCatalog catalog) : JularrPage(bridge)
{
    private const string SheetId = "filter";

    private MediaListQuery _query = null!;
    private LibraryTitles? _titles;
    private TextSet _texts = TextSet.Empty;
    private int _year;


    private MusicHome? _music;

    /// <summary>With <paramref name="music"/> (the music page) its rows stand between the bar and the albums while nothing is searched or filtered, in place of the started titles.</summary>
    protected async ValueTask LoadKind(PageContext c, LibraryKind? kind, MusicHomeReads? music = null)
    {
        _query = MediaListQuery.Read(c, MyLibraryPage.Path, kind, MediaFilterParts.All, await MediaSizes.OfAsync(c), hereIsDefault: true);
        if (_query.Filter.HasSliderEnds) { c.Redirect(_query.Href); return; }
        _year = DateTime.UtcNow.Year;
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        var withStarted = _query.Search.Length == 0 && _query.Filter.Count == 0 && _query.Number == 1;
        _titles = await LibraryTitles.ReadAsync(c, _query, Bridge, authentication, readProfile, read, withStarted && music is null ? continueReader : null, options);
        if (_titles is not null && withStarted && music is not null)
        {
            await using var scope = await Bridge.EnterAsync(c.Request.HttpContext, c.Ct);
            if (scope is not null) _music = await music.ReadAsync(c, continueReader);
        }
    }

    public override void Define(PageBody page)
    {
        var titles = _titles!;
        MediaPages.Head(page, "mylibrary.title", MyLibraryPage.Path, _query.Kind, _texts);
        // every file of the games libraries, also one that no title holds: this is the one way to it
        if (_query.Kind?.Type == MediaType.Game) page.Action(new LinkButton(GameFilesPage.Path, "game.files.title", ButtonKind.Quiet) { IconName = Ic.Folder });

        page.Add(new MediaListBar(_query.Path, "mylibrary.lists")
        {
            Query = _query.Search.Length > 0 ? _query.Search : null, Keep = _query.Keep,
            FilterHref = FilterSheet.Opener(SheetId), FilterCount = _query.Filter.Count,
            SortFields = [.. MediaListQuery.SortFields.Select(f => new MediaSortField("mylibrary.sort." + f.Word, _query.SortHref(f.Sort), f.Sort == _query.Sort))],
            View = new MediaView(_query.List ? MediaViewMode.List : MediaViewMode.Tiles, _query.Size, _query.ViewHref(false), _query.ViewHref(true)) { SaveTo = MediaSizePage.Path },
        });

        page.Add(new FilterSheet(SheetId, "mediafilter.title", _query.Path)
        {
            Keep = _query.SheetKeep, ResetHref = _query.FilterHref(_query.Filter.Cleared),
            Sections = _query.Filter.Sections(_texts, GenreWords.Order(_texts, titles.Choices.Genres), titles.Choices.AudioLanguages, titles.Choices.SubtitleLanguages, [titles.FirstLanguage, titles.SecondLanguage], _year, _query.FilterHref),
        });
        var chips = _query.Filter.Chips(_texts, _query.FilterHref);
        if (chips.Length > 0) page.Add(new Chips("mediafilter.set", chips));

        // the order of every library page: the bar, the rows, all titles; on the music page the rows are its own
        _music?.Add(page, _query, _texts);

        if (titles.Items.Count == 0 && _query.Number == 1)
        {
            page.Add(_query.Search.Length > 0 || _query.Filter.Count > 0
                ? new EmptyState(Ic.Search, "mylibrary.none", "mylibrary.none_text", _query.ResetHref, "mylibrary.reset", Ic.X)
                : new EmptyState(Ic.Archive, "mylibrary.empty", "mylibrary.empty_text"));
            return;
        }

        var started = titles.Started.Count > 0;
        if (started)
        {
            var titleKey = StartedTitles.TextKey(_query.Kind);
            page.Add(new SwapPart(ContinueHidePage.Part, _query.List
                ? new MediaItemList([.. titles.Started.Take(StartedTitles.Rows).Select(x => StartedTitles.Item(x, _query, _texts))]) { TitleKey = titleKey, Size = _query.Size, EagerFirst = MediaListQuery.FirstSeen }
                : new MediaRow([.. titles.Started.Select(x => StartedTitles.Card(x, _query, _texts))]) { TitleKey = titleKey, Size = _query.Size, EagerFirst = MediaListQuery.FirstSeen }));
        }
        else if (_music is null && _query.Search.Length == 0 && _query.Filter.Count == 0 && _query.Number == 1) page.Add(new SwapPart(ContinueHidePage.Part));

        // the titles have a name only under another row
        var name = started || _music is not null ? "mylibrary.all" : null;
        var first = started || _music is not null ? 0 : MediaListQuery.FirstSeen;
        page.Add(_query.List
            ? new MediaItemList(titles.Rows(_texts, _query)) { ListId = LibraryRows.ListId, TitleKey = name, Size = _query.Size, EagerFirst = first }
            : new MediaRow(titles.Cards(_texts, _query)) { Wrap = true, ListId = LibraryRows.ListId, TitleKey = name, Size = _query.Size, EagerFirst = first });
        if (started || _music?.Begun.Count > 0) page.Add(ContinueHidePage.HiddenForm(_query.Here));
        page.Add(FavoriteHearts.Script);
        page.Add(_query.Next(titles.Items.Count, LibraryRows.Route, LibraryRows.ListId));
    }
}

// the account, who it is, its profile, the titles, the choices of the filter and what is started
[Budget(Calls = 5, Trips = 15, Kb = 250)]
[Page(Path, Base.Service.Permissions.Session)]
public sealed class MyLibraryPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadLibraryV1 read, ReadContinueV1 continueReader, ReadLibraryFilterOptionsV1 options, TextCatalog catalog)
    : LibraryBase(bridge, authentication, readProfile, read, continueReader, options, catalog)
{
    public const string Path = "/library";

    public override ValueTask Load(PageContext c) => LoadKind(c, null);
}

// the music page also reads its rows: queue, begun, last heard, new records, followed artists, playlists, liked songs
[Budget(Calls = 12, Trips = 40, Kb = 300)]
[Page(MyLibraryPage.Path + "/{kind}", Base.Service.Permissions.Session)]
public sealed class MyLibraryKindPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadLibraryV1 read, ReadContinueV1 continueReader, ReadLibraryFilterOptionsV1 options, TextCatalog catalog,
    ReadPlayQueueV1 queue, ReadRecentMusicV1 recent, ReadMusicNewReleasesV1 releases, ReadMusicFollowingV1 following, ReadPlaylistsV1 playlists, ReadLikedSongsV1 liked)
    : LibraryBase(bridge, authentication, readProfile, read, continueReader, options, catalog)
{
    public override ValueTask Load(PageContext c)
    {
        if (LibraryKind.TryRead(c.Route("kind"), out var kind)) return LoadKind(c, kind, kind?.Key == "musik" ? new MusicHomeReads(queue, recent, releases, following, playlists, liked) : null);
        c.Fail(Error.NotFound());
        return ValueTask.CompletedTask;
    }
}

/// <summary>The next titles of the library for base's Pager: one list with the entries and, while more may come, the next pager.</summary>
[Budget(Calls = 4, Trips = 12, Kb = 200)]
[Part(Route, Base.Service.Permissions.Session)]
public sealed class LibraryRows(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadLibraryV1 read, TextCatalog catalog) : Part
{
    public const string Route = "/library-rows";
    public const string ListId = "library-titles";

    private MediaListQuery _query = null!;
    private LibraryTitles? _titles;
    private TextSet _texts = TextSet.Empty;

    public override async ValueTask Load(PageContext c)
    {
        _query = MediaListQuery.Read(c, MyLibraryPage.Path, LibraryKind.All.FirstOrDefault(k => k.Key == c.Query("kind")), MediaFilterParts.All, MediaView.SizeOf(c), hereIsDefault: true);
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        _titles = await LibraryTitles.ReadAsync(c, _query, bridge, authentication, readProfile, read);
    }

    public override IComponent Define() =>
        new El(Tag.Ul, [.. _titles!.Entries(_texts, _query), _query.Next(_titles.Items.Count, Route, ListId)]).Class(_query.List ? "media-items" : "media-list");
}
