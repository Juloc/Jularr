using System.Globalization;
using System.Security;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The page of a title, in the order a person asks: its head (base's <see cref="MediaHero"/>) says how far they are and what comes next, with at most three keys and "More" for the rest, then what it is about. Under it one tray of tabs (<see cref="TabPanel"/>): its episodes season by
/// season, and the panels of <see cref="TitleBody"/>: the overview first and open first, then what the title is made of, its people, titles like it and AniList, only the tabs that make sense for its kind. Only the open tab is read, in one read per block and never one per episode; the other seasons are read when they are opened.
/// Open to every signed-in role: the backend checks its own right (<c>profile.media.read</c>) for the mapped account and shows a title only to a profile that may see it. The rules stand in <see cref="TitleHead"/> and <see cref="TitleUnits"/>, the posts in <see cref="TitleMarkPage"/>,
/// <see cref="FavoriteHeartPage"/> and <see cref="TitleRequest"/>.
/// </summary>
// the mapped account, the title, its seasons, the episodes of the season the person is in and of the one shown, the mark that it was opened, the open tab with the people and the editions; a catalog title opened for the first time takes its details once and is read again
[Page(Path + "{id}", Base.Service.Permissions.Session), Budget(Calls = 14, Trips = 44, Kb = 420)]
public sealed class TitlePage(BaseSessionBridge bridge, OpenWorkV1 open, ReadWorkV1 read, ReadWorkSeasonsV1 readSeasons, ReadWorkEpisodesV1 readEpisodes, ReadWorkUnitsV1 readUnits, ReadWorkAvailabilityV1 readFiles,
    ReadWorkCreditsV1 readCredits, TextCatalog catalog) : Page
{
    public const string Path = "/title/";

    private const string DefaultBack = MyLibraryPage.Path;
    private const string Units = TitleBody.Units, Over = TitleBody.Over;

    private WorkDetailsV1? _work;
    private IReadOnlyList<WorkSeasonV1> _seasons = [];
    private IReadOnlyList<WorkEpisodeV1> _episodes = [];
    private IReadOnlyList<WorkUnitItemV1> _units = [];
    private IReadOnlyList<WorkCreditV1> _credits = [];
    private IReadOnlyList<WorkAvailabilityV1> _files = [];
    private TitleNext? _next;
    private TitleBody? _body;
    private TextSet _texts = TextSet.Empty;
    private string _back = DefaultBack;
    private string? _from;
    private string _tab = Over;
    private const string _defaultTab = Over;
    private bool _list, _admin;
    private int? _season, _defaultSeason, _block;
    private WorkUnitType? _kind;

    public static string AddressOf(long id) => Path + id.ToString(CultureInfo.InvariantCulture);

    internal static bool TryId(string? raw, out long id) => long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;

    /// <summary>A day as the family writes it ("12. Jan. 2024"; without the year in this one).</summary>
    internal static string Day(TextSet texts, DateOnly day)
    {
        Span<char> buffer = stackalloc char[Format.BufferSize];
        // the family's short date begins with the weekday ("Fr, 12. Jan."), which says nothing of a day years ago
        var date = buffer[..Format.ShortDate(buffer, day, DateOnly.FromDateTime(DateTime.UtcNow), texts.Format)];
        return new string(date.IndexOf(", ") is > 0 and var comma ? date[(comma + 2)..] : date);
    }

    public override async ValueTask Load(PageContext c)
    {
        if (!TryId(c.Route("id"), out var id)) { c.Fail(Error.NotFound("title_not_found", "No such title.")); return; }
        // without script "Back" follows this address: the list the person came from, never another host
        _from = RequestChecks.LocalOrNull(c.Query("from"));
        _back = _from ?? DefaultBack;
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        _list = c.Query("view") == "list";
        _block = c.QueryInt("part");
        _admin = c.Caller is { Role: Roles.Admin };
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        var title = new WorkParametersV1(id);
        try
        {
            var work = await read.ExecuteAsync<WorkDetailsV1>(title, c.Ct);
            // opening counts as viewed; a title that has only its catalog row takes its details here, so the page comes whole (when the catalog cannot give them it shows the row)
            var opened = await open.ExecuteAsync<OpenedWorkV1>(title, default(NoData), c.Ct);
            if (work.AwaitsDetails && !opened.AreDetailsUnavailable) work = await read.ExecuteAsync<WorkDetailsV1>(title, c.Ct);
            if (work.MediaTypeId == MediaType.Series) await ReadEpisodesAsync(c, title);
            else if (work.MediaTypeId is MediaType.Book or MediaType.Music)
            {
                _units = await readUnits.ExecuteAsync<BaseDataList<WorkUnitItemV1>>(title, c.Ct);
                // volumes before chapters; the address chooses the other
                var kinds = _units.Select(unit => unit.WorkUnitTypeId).Distinct().ToArray();
                _kind = kinds.Length == 0 ? null : c.Query("kind") == "chapter" && kinds.Contains(WorkUnitType.Chapter) ? WorkUnitType.Chapter : kinds[0];
                _next = TitleUnits.Next([.. _units.Where(unit => unit.WorkUnitTypeId == kinds[0])]);
            }
            // a title that is one file; also a book whose file belongs to no volume
            if (_next is null && _seasons.Count == 0 && work.AvailabilityStateId != MediaAvailabilityState.Missing)
            {
                _files = [.. (await readFiles.ExecuteAsync<PageResult<WorkAvailabilityV1>>(new ReadWorkAvailabilityParametersV1(id, page: 1, pageSize: 24), c.Ct)).Items];
                _next = TitleHead.NextFile(_files);
            }
            _credits = await readCredits.ExecuteAsync<BaseDataList<WorkCreditV1>>(title, c.Ct);
            // what stands under the head: its tabs, and what the open one needs
            _body = await TitleBody.ReadAsync(c, new TitleKnown(work, _seasons, _episodes, _units, _credits, _files, _next), _texts, _from, _admin);
            _tab = _body.Tab;
            _work = work;
        }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("title_not_found", "No such title.")); }
        // the Library module is off or the right is missing: the title is not there for this person
        catch (SecurityException) { c.Fail(Error.NotFound("title_not_found", "No such title.")); }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    // the season the person is in names what comes next; another one is read only when it is opened
    private async ValueTask ReadEpisodesAsync(PageContext c, WorkParametersV1 title)
    {
        _seasons = await readSeasons.ExecuteAsync<BaseDataList<WorkSeasonV1>>(title, c.Ct);
        _defaultSeason = TitleHead.CurrentSeason(_seasons);
        if (_defaultSeason is not { } current) return;
        _season = c.QueryInt("season") is { } asked && _seasons.Any(season => season.SeasonNumber == asked) ? asked : current;
        _episodes = await readEpisodes.ExecuteAsync<BaseDataList<WorkEpisodeV1>>(new ReadWorkEpisodesParametersV1(title.WorkId, current), c.Ct);
        _next = TitleHead.NextEpisode(_episodes);
        if (_season != current && c.Query("tab") is Units) _episodes = await readEpisodes.ExecuteAsync<BaseDataList<WorkEpisodeV1>>(new ReadWorkEpisodesParametersV1(title.WorkId, _season.Value), c.Ct);
    }

    // the chapters of one book are no volumes: they are not its size
    private int Count => _units.Count > 0 && _units.All(unit => unit.WorkUnitTypeId == WorkUnitType.Chapter) && _work?.MediaSubtypeId is null ? 0 : _seasons.Count > 0 ? _seasons.Where(season => season.SeasonNumber != 0).Sum(season => season.EpisodeCount) : _units.Count(unit => unit.WorkUnitTypeId == (_units.Count > 0 ? _units[0].WorkUnitTypeId : default));

    /// <summary>The page's address with its choices: only what differs from the page as it opens stands in it.</summary>
    private string Href(string? tab = null, int? season = null, bool? list = null, int? block = null, WorkUnitType? kind = null)
    {
        var query = new List<string>(6);
        if ((tab ?? _tab) != _defaultTab) query.Add("tab=" + (tab ?? _tab));
        if ((season ?? _season) is { } s && s != _defaultSeason) query.Add("season=" + s.ToString(CultureInfo.InvariantCulture));
        if ((kind ?? _kind) == WorkUnitType.Chapter && _units.Count > 0 && _units[0].WorkUnitTypeId != WorkUnitType.Chapter) query.Add("kind=chapter");
        if (list ?? _list) query.Add("view=list");
        // another season or kind begins at its own block
        if ((block ?? (season is null && kind is null ? _block : null)) is { } part) query.Add("part=" + part.ToString(CultureInfo.InvariantCulture));
        if (_from is not null) query.Add("from=" + Uri.EscapeDataString(_from));
        return AddressOf(_work!.Id) + (query.Count == 0 ? "" : "?" + string.Join('&', query));
    }

    public override void Define(PageBody page)
    {
        if (_work is not { } work) { page.Title("title.title"); return; }
        page.TitleOf(work.CanonicalTitle);
        page.WithoutHead();     // the banner is the head: the name stands once
        page.Place(LibraryKind.PlaceOf(DiscoverQuery.Route, LibraryKind.Of(work.MediaTypeId, work.MediaSubtypeId)));
        if (TitleBody.Drafts(work, _units).Length > 0) page.Add(_body!.Draft.Panel());
        page.Add(new SwapPart(TitleUnits.HeadPart, Hero(work)));
        var body = _body!;
        page.Add(FavoriteHearts.Script);
        IComponent[] shown = _tab == Units && _seasons.Count > 0 ? UnitList(work) : body.Show();
        var tabs = body.Tabs().ToArray();
        var bar = tabs.Length > 1 ? new Tabs("title.tabs", [.. tabs.Select(tab => new NavLink(body.Href(tab.Key, list: false), "", tab.Key == _tab) { Text = tab.Text })]) : null;
        page.Add(new TabPanel(bar, shown) { Name = TitleUnits.ListPart });
    }

    private EpisodeWord Word(WorkDetailsV1 work) => work.MediaTypeId switch { MediaType.Book => EpisodeWord.Read, MediaType.Music => EpisodeWord.Heard, _ => EpisodeWord.Seen };

    private MediaHero Hero(WorkDetailsV1 work)
    {
        var here = Href();
        var plex = _next is null && Uri.TryCreate(work.PlexUrl, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps ? work.PlexUrl : null;
        var game = work.MediaTypeId == MediaType.Game;
        var play = game ? TitleGame.Head(_body!, here) : null;
        var main = play?.Main is { } goOn ? goOn : _next is { } next ? TitleHead.Main(work, next, _texts) : plex is not null ? new LinkButton(plex, "title.plex", true) { IconName = "play", NewTab = true } : null;
        var (state, percent, count) = MediaCards.Availability(work.AvailabilityStateId, work.IsRequestable ? MediaStateType.NotRequested : null, work.AvailableUnits, work.MonitoredUnits);
        PostButton Request(string key, ButtonKind kind) => new(TitleRequest.Door(work.Id), key) { Kind = kind, Mini = false, IconName = Ic.Plus, Fields = TitleRequest.Fields(here) };
        LinkButton Platform(string key, ButtonKind kind) => new(TitleGameRequestPage.AddressOf(work.Id), key, kind) { IconName = Ic.Plus, Dialog = true };      // a game is asked for one of its platforms: the dialog has them

        var book = _body!.IsBook;
        LinkButton Book(string key, ButtonKind kind) => new(TitleBookRequestPage.AddressOf(work.Id), key, kind) { IconName = Ic.Plus, Dialog = true };      // e-book, audiobook or both
        var album = TitleAlbum.HeadKeys(work, _units, here);

        // at most three keys (the owner, 23 Dec): what comes next, remember it, and ask for the rest when something is missing
        var keys = new List<IComponent>(2)
        {
            new PostButton(FavoriteHeartPage.Door(work.Id), work.IsWatchlisted ? "title.listed" : "title.list") { Kind = ButtonKind.Neutral, Mini = false, IconName = work.IsWatchlisted ? "heart" : "heart-line", Fields = [("back", here), (MediaHeart.Field, work.IsWatchlisted ? "false" : "true")] },
        };
        if (play?.Finished is { } finished) keys.Add(finished);
        // with three keys there already, "request what is missing" of a game is a line of "More"
        var askInMore = play?.Finished is not null && work.IsRequestable && main is not null && state != MediaAvailability.Have;
        if (!askInMore && work.IsRequestable && main is not null && state != MediaAvailability.Have) keys.Add(game ? Platform("title.request_missing", ButtonKind.Neutral) : book ? Book("title.request_missing", ButtonKind.Neutral) : Request("title.request_missing", ButtonKind.Neutral));
        if (work.IsRequestable && main is null && game) main = Platform("title.request", ButtonKind.Primary);
        if (work.IsRequestable && main is null && book) main = Book("title.request", ButtonKind.Primary);
        if (album is { } music) keys.Insert(0, music.Shuffle);      // an album plays through the person's queue


        // everything else is a line of "More"
        var more = new List<MenuItem>(6);
        if (play?.Restart is { } restart) more.Add(restart);
        if (askInMore) more.Add(MenuItem.Link("title.request_missing", TitleGameRequestPage.AddressOf(work.Id), Ic.Plus, dialog: true));
        // the place in the one file that is open now, not the progress of the whole title
        if (_next is { Started: true } started && !game) more.Add(MenuItem.Post("title.restart", TitleMarkPage.Door(work.Id), Ic.SkipBack, false, [.. TitleMarkPage.Fields(here, started.UnitId, EpisodeWord.Seen), ("restart", started.Href)]));
        if (work.TrailerKey is { Length: > 0 } trailer) more.Add(MenuItem.Link("title.trailer", "https://www.youtube.com/watch?v=" + Uri.EscapeDataString(trailer), Ic.Film) with { NewTab = true });
        if (!game && (_next is not null || Count > 0))
        {
            var done = work.ProgressStateId == ProgressStateType.Finished;
            var word = Word(work);
            var key = done ? EpisodeSeen.TextKey(word, undo: true) : (_seasons.Count > 0 || _units.Count > 0 ? "title.all_" : "title.one_") + word.ToString().ToLowerInvariant();
            more.Add(MenuItem.Post(key, TitleMarkPage.Door(work.Id), done ? Ic.X : _seasons.Count > 0 || _units.Count > 0 ? Ic.CheckAll : Ic.Check, false, [.. TitleMarkPage.Fields(here, null, word), (EpisodeSeen.Field, done ? "false" : "true")]));
        }
        if (work.RequestId is { } request && work.RequestStatusTypeId is >= AcquisitionRequestStatusType.Open and <= AcquisitionRequestStatusType.Importing)
            more.Add(MenuItem.Post("title.withdraw", TitleRequest.UndoAddress(work.Id, request, here), Ic.X));
        if (_admin)
        {
            if (more.Count > 0) more.Add(MenuItem.Separator());
            if (state is MediaAvailability.Partial or MediaAvailability.Searching or MediaAvailability.Requested or MediaAvailability.Missing) more.Add(MenuItem.Post("title.search", WorkActions.SearchStart(work.Id) + "0", Ic.Search, false, ("back", here)));
            more.Add(MenuItem.Link("title.manage", WorkPage.Path + work.Id.ToString(CultureInfo.InvariantCulture), Ic.Sliders));
        }

        return new MediaHero(work.CanonicalTitle, TitleHead.Synopsis(work.Overview))
        {
            Image = MediaCards.Image(work.BackdropUrl), Sources = MediaCards.Sources(work.BackdropUrl, MediaCards.BannerWidth), Poster = MediaCards.Image(work.PosterUrl, MediaCards.PosterWidth), PosterSources = MediaCards.Sources(work.PosterUrl, MediaCards.PosterWidth), Back = _back, ShortOnPhone = true, TextLast = true,
            Byline = TitleHead.Byline(work, _credits, _texts), SquarePoster = work.MediaTypeId == MediaType.Music,
            Tags = [.. TitleHead.Tags(work, Count, _texts), .. play?.Tags ?? []], Availability = state, AvailabilityPercent = percent, AvailabilityCount = count,
            Progress = TitleHead.Progress(work, _seasons, _next, _texts),
            Primary = album is null ? main : null, PrimaryPost = album is { } plays ? plays.Play : main is null && work.IsRequestable ? Request("title.request", ButtonKind.Primary) : null, Actions = [.. keys], MenuItems = [.. more], SwapParts = [TitleUnits.HeadPart, TitleUnits.ListPart],
        };
    }

    private IComponent[] UnitList(WorkDetailsV1 work)
    {
        var episodes = _seasons.Count > 0;
        var covers = !episodes && _kind is WorkUnitType.Volume;
        var units = episodes ? [] : _units.Where(unit => unit.WorkUnitTypeId == _kind).ToArray();
        (decimal Number, bool Done)[] numbers = episodes ? [.. _episodes.Select(x => (x.Number, x.IsCompleted))] : [.. units.Select(x => (x.Number, x.IsCompleted))];
        var next = episodes ? Index(_episodes, x => x.MediaAssetId) : Index(units, x => x.MediaAssetId);
        var block = TitleUnits.Block(numbers.Length, _block, next);
        var picture = MediaCards.Image(episodes ? work.BackdropUrl ?? work.PosterUrl : work.PosterUrl, 500);
        var on = new TitleUnitContext(work.Id, Href(), picture, _next?.AssetId, work.ProgressStateId == ProgressStateType.InProgress) { Admin = _admin };
        var from = block * TitleUnits.BlockSize;
        EpisodeCard[] cards = episodes ? [.. _episodes.Skip(from).Take(TitleUnits.BlockSize).Select((x, at) => TitleUnits.Episode(x, on, _texts, day => Day(_texts, day), from + at == 0))]
            : [.. units.Skip(from).Take(TitleUnits.BlockSize).Select((x, at) => TitleUnits.Unit(x, on, _texts, day => Day(_texts, day), from + at == 0))];

        var word = Word(work);
        SeasonTab[] seasons = episodes ? _seasons.Count < 2 ? [] : [.. _seasons.Select(x => new SeasonTab(Href(season: x.SeasonNumber), SeasonName(x), x.SeasonNumber == _season, Math.Min(x.WatchedCount, x.EpisodeCount), x.EpisodeCount,
                x.SeasonNumber == 0 ? MediaCards.Plain(_texts, "title.specials") : x.SeasonNumber.ToString(CultureInfo.InvariantCulture), x.AvailableCount == 0 ? MediaCards.Plain(_texts, "title.season.none") : MediaCards.Fill(_texts, "title.season.new", x.EpisodeCount)))]
            : [.. _units.Select(x => x.WorkUnitTypeId).Distinct().ToArray() is { Length: > 1 } kinds ? kinds.Select(kind => Kind(kind, [.. _units.Where(x => x.WorkUnitTypeId == kind)])) : []];
        var blocks = TitleUnits.Blocks(numbers, block, part => Href(block: part));
        var head = new EpisodeHead(null, episodes ? new Capsule("title.view",
            new NavLink(Href(list: false), "title.view.tiles", !_list, "grid"), new NavLink(Href(list: true), "title.view.list", _list, Ic.List)) : null)
        { Seasons = seasons.Length > 0 ? new SeasonTabs("title.seasons", seasons) { Word = word } : null, Parts = blocks.Length > 0 ? new SeasonTabs("title.blocks", blocks) { Word = word } : null };
        IComponent list = cards.Length == 0 ? new EmptyState(Ic.Film, "title.no_units") { Compact = true }
            : new EpisodeGrid(cards) { Layout = !episodes && !covers ? EpisodeLayout.Rows : _list && !covers ? EpisodeLayout.List : EpisodeLayout.Tiles, Poster = covers };
        return seasons.Length > 0 || blocks.Length > 0 || episodes ? [head, list] : [list];

        SeasonTab Kind(WorkUnitType kind, WorkUnitItemV1[] all) => new(Href(kind: kind), MediaCards.Plain(_texts, kind == WorkUnitType.Chapter ? "title.tab.chapters" : "title.tab.volumes"), kind == _kind, all.Count(x => x.IsCompleted), all.Length,
            Note: MediaCards.Fill(_texts, "title.kind.new", all.Length));

        int Index<T>(IReadOnlyList<T> all, Func<T, long?> asset)
        {
            for (var i = 0; i < all.Count; i++) if (_next is not null && asset(all[i]) == _next.AssetId) return i;
            return -1;
        }
    }

    private string SeasonName(WorkSeasonV1 season) => season.SeasonNumber == 0 ? MediaCards.Plain(_texts, "title.specials") : MediaCards.Fill(_texts, "title.season", season.SeasonNumber);
}
