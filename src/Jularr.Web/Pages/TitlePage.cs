using System.Globalization;
using System.Net;
using System.Security;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Provider;
using Jularr.Backend.Data.User.AniList.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.AniList.V1;
using Jularr.Backend.Service.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The page of a title, in the order a person asks: its head (base's <see cref="MediaHero"/>) says how far they are and what comes next, with at most three keys and "More" for the rest, then what it is about. Under it one tray of tabs (<see cref="TabPanel"/>): its episodes season by
/// season (or its volumes, chapters, tracks), the overview (one block of facts, the people, similar titles) and where the person stands on AniList. The episodes come first when something of the title is here, else the overview; a title that is one file (a film, a book, a game) has the
/// overview alone, without tabs, with its editions when there are several. Only the open tab is read, in one read per block and never one per episode; the other seasons are read when they are opened.
/// Open to every signed-in role: the backend checks its own right (<c>profile.media.read</c>) for the mapped account and shows a title only to a profile that may see it. The rules stand in <see cref="TitleHead"/> and <see cref="TitleUnits"/>, the posts in <see cref="TitleMarkPage"/>,
/// <see cref="FavoriteHeartPage"/> and <see cref="TitleRequest"/>.
/// </summary>
// the mapped account, the title, its seasons, the episodes of the season the person is in and of the one shown, the mark that it was opened, the open tab with the people and the editions; a catalog title opened for the first time takes its details once and is read again
[Page(Path + "{id}", Base.Service.Permissions.Session), Budget(Calls = 10, Trips = 30, Kb = 420)]
public sealed class TitlePage(BaseSessionBridge bridge, OpenWorkV1 open, ReadWorkV1 read, ReadWorkSeasonsV1 readSeasons, ReadWorkEpisodesV1 readEpisodes, ReadWorkUnitsV1 readUnits, ReadWorkAvailabilityV1 readFiles,
    ReadWorkLanguagesV1 readLanguages, ReadWorkCreditsV1 readCredits, ReadWorkEditionsV1 readEditions, ReadWorkAniListV1 readAniList, TextCatalog catalog) : Page
{
    public const string Path = "/title/";

    private const string DefaultBack = MyLibraryPage.Path;
    private const string Units = "units", Over = "over", Similar = "like", AniList = "anilist";

    private WorkDetailsV1? _work;
    private IReadOnlyList<WorkSeasonV1> _seasons = [];
    private IReadOnlyList<WorkEpisodeV1> _episodes = [];
    private IReadOnlyList<WorkUnitItemV1> _units = [];
    private IReadOnlyList<WorkCreditV1> _credits = [];
    private IReadOnlyList<WorkEditionV1> _editions = [];
    private IReadOnlyList<WorkAvailabilityV1> _files = [];
    private TitleNext? _next;
    private WorkLanguagesV1? _languages;
    private WorkAniListV1? _aniList;
    private TextSet _texts = TextSet.Empty;
    private string _back = DefaultBack;
    private string? _from;
    private string _tab = Over, _defaultTab = Over;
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
            var tabs = Tabs(work).Select(tab => tab.Key).ToArray();
            _defaultTab = tabs.Contains(Units) && _next is not null ? Units : Over;
            _tab = c.Query("tab") is { } asked && tabs.Contains(asked) ? asked : _defaultTab;
            // who made it stands under the name of a book and an album, the people of every title in the overview
            if (_tab == Over || work.MediaTypeId is MediaType.Book or MediaType.Music) _credits = await readCredits.ExecuteAsync<BaseDataList<WorkCreditV1>>(title, c.Ct);
            if (_tab == Over) _languages = await readLanguages.ExecuteAsync<WorkLanguagesV1>(title, c.Ct);
            if (_tab == Over && work.MediaTypeId == MediaType.Book && _units.Count == 0) _editions = await readEditions.ExecuteAsync<BaseDataList<WorkEditionV1>>(title, c.Ct);
            if (_tab == AniList)
            {
                try { _aniList = await readAniList.ExecuteAsync<WorkAniListV1>(title, c.Ct); }
                catch (SecurityException) { /* the AniList module is off: the tab has the link alone */ }
            }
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
        if (_season != current && c.Query("tab") is null or Units) _episodes = await readEpisodes.ExecuteAsync<BaseDataList<WorkEpisodeV1>>(new ReadWorkEpisodesParametersV1(title.WorkId, _season.Value), c.Ct);
    }

    private int Count => _seasons.Count > 0 ? _seasons.Where(season => season.SeasonNumber != 0).Sum(season => season.EpisodeCount) : _units.Count(unit => unit.WorkUnitTypeId == (_units.Count > 0 ? _units[0].WorkUnitTypeId : default));

    /// <summary>The tabs of a title: what it is made of, the overview, titles like it, AniList for what AniList knows. A title that is one file has only its overview (with the similar titles) and then no row of tabs.</summary>
    private IEnumerable<(string Key, string Text)> Tabs(WorkDetailsV1 work)
    {
        if (_seasons.Count > 0 || _units.Count > 0)
        {
            // how many there are stands in the head; volumes and chapters are chosen one level below
            var word = _seasons.Count > 0 ? "title.tab.episodes" : _units[0].WorkUnitTypeId switch { WorkUnitType.Volume => _units.Any(unit => unit.WorkUnitTypeId == WorkUnitType.Chapter) ? "title.tab.volumes_chapters" : "title.tab.volumes", WorkUnitType.Chapter => "title.tab.chapters", _ => "title.tab.tracks" };
            yield return (Units, MediaCards.Plain(_texts, word));
        }
        yield return (Over, MediaCards.Plain(_texts, "title.tab.over"));
        if (_seasons.Count > 0 || _units.Count > 0) yield return (Similar, MediaCards.Plain(_texts, "title.similar"));
        if (work.AniListId is not null || work.MediaSubtypeId is not null) yield return (AniList, "AniList");
    }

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
        page.Add(new SwapPart(TitleUnits.HeadPart, Hero(work)));
        var tabs = Tabs(work).ToArray();
        IComponent[] shown = _tab switch
        {
            Units => UnitList(work),
            Similar => [SimilarTitles(work, all: true)],
            AniList => [AniListCard(work)],
            _ => [.. Overview(work)],
        };
        var bar = tabs.Length > 1 ? new Tabs("title.tabs", [.. tabs.Select(tab => new NavLink(Href(tab.Key), "", tab.Key == _tab) { Text = tab.Text })]) : null;
        page.Add(new TabPanel(bar, shown) { Name = TitleUnits.ListPart });
    }

    private static Deferred SimilarTitles(WorkDetailsV1 work, bool all = false) => new(TitleSimilar.AddressOf(work.Id, all), 360, 280) { Uses = ["c/MediaBack.js", "c/MediaRow.js"] };

    // the editions a person can choose from, one calm block of what the head does not say, the people, titles like it
    private IEnumerable<IComponent> Overview(WorkDetailsV1 work)
    {
        if (Editions(work) is { } editions) yield return editions;
        yield return Facts(work);
        if (People() is { } people) yield return people;
        yield return SimilarTitles(work);
    }

    private EpisodeWord Word(WorkDetailsV1 work) => work.MediaTypeId switch { MediaType.Book => EpisodeWord.Read, MediaType.Music => EpisodeWord.Heard, _ => EpisodeWord.Seen };

    private MediaHero Hero(WorkDetailsV1 work)
    {
        var here = Href();
        var plex = _next is null && Uri.TryCreate(work.PlexUrl, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps ? work.PlexUrl : null;
        var main = _next is { } next ? TitleHead.Main(work, next, _texts) : plex is not null ? new LinkButton(plex, "title.plex", true) { IconName = "play", NewTab = true } : null;
        var (state, percent, count) = MediaCards.Availability(work.AvailabilityStateId, work.IsRequestable ? MediaStateType.NotRequested : null, work.AvailableUnits, work.MonitoredUnits);
        var game = work.MediaTypeId == MediaType.Game;
        PostButton Request(string key, ButtonKind kind) => new(TitleRequest.Door(work.Id), key) { Kind = kind, Mini = false, IconName = Ic.Plus, Fields = TitleRequest.Fields(here) };
        LinkButton Platform(string key, ButtonKind kind) => new(TitleGameRequestPage.AddressOf(work.Id), key, kind) { IconName = Ic.Plus, Dialog = true };      // a game is asked for one of its platforms: the dialog has them

        // at most three keys (the owner, 23 Dec): what comes next, remember it, and ask for the rest when something is missing
        var keys = new List<IComponent>(2)
        {
            new PostButton(FavoriteHeartPage.Door(work.Id), work.IsWatchlisted ? "title.listed" : "title.list") { Kind = ButtonKind.Neutral, Mini = false, IconName = work.IsWatchlisted ? "heart" : "heart-line", Fields = [("back", here), (MediaHeart.Field, work.IsWatchlisted ? "false" : "true")] },
        };
        if (work.IsRequestable && main is not null && state != MediaAvailability.Have) keys.Add(game ? Platform("title.request_missing", ButtonKind.Neutral) : Request("title.request_missing", ButtonKind.Neutral));
        if (work.IsRequestable && main is null && game) main = Platform("title.request", ButtonKind.Primary);

        // everything else is a line of "More"
        var more = new List<MenuItem>(6);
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
            Tags = [.. TitleHead.Tags(work, Count, _texts)], Availability = state, AvailabilityPercent = percent, AvailabilityCount = count,
            Progress = TitleHead.Progress(work, _seasons, _next, _texts),
            Primary = main, PrimaryPost = main is null && work.IsRequestable ? Request("title.request", ButtonKind.Primary) : null, Actions = [.. keys], MenuItems = [.. more], SwapParts = [TitleUnits.HeadPart, TitleUnits.ListPart],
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

    // a language as its flag and its name; null when nothing says one
    private El? Spoken(params string[] codes)
    {
        var known = codes.Where(code => !string.IsNullOrWhiteSpace(code)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return known.Length == 0 ? null : new El(Tag.Span, new LanguageFlags([.. known.Take(6).Select(code => new LanguageFlag(code))]), new Text(string.Join(", ", known.Select(code => TitleHead.Language(_texts, code)).Distinct())));
    }

    private Card Facts(WorkDetailsV1 work)
    {
        var facts = new List<(string, IComponent)>(12);
        void Add(string key, string? value) { if (!string.IsNullOrWhiteSpace(value)) facts.Add((key, new Text(value))); }
        void Speak(string key, params string[] codes) { if (Spoken(codes) is { } languages) facts.Add((key, languages)); }
        string? By(params PersonRole[] roles) => string.Join(", ", _credits.Where(credit => roles.Contains(credit.PersonRoleId)).Select(credit => credit.Name).Distinct().Take(3)) is { Length: > 0 } names ? names : null;
        Add("title.fact.released", work.ReleasedOn is { } day ? Day(_texts, day) : work.ReleaseYear?.ToString(CultureInfo.InvariantCulture));
        if (_seasons.Count(season => season.SeasonNumber != 0) is > 1 and var seasons) Add("title.fact.seasons", seasons.ToString(CultureInfo.InvariantCulture));
        Add("title.fact.genres", string.Join(", ", GenreWords.Shown(_texts, (work.Genres ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Take(4)));
        Add("title.fact.franchise", work.FranchiseName);
        // few people are facts, many have a block of their own
        if (!HasPeople)
        {
            Add("title.fact.director", By(PersonRole.Director));
            Add("title.role.developer", By(PersonRole.Developer));
            Add("title.role.narrator", By(PersonRole.Narrator));
        }
        Add("title.fact.studio", work.Studio);
        Add("title.fact.publisher", _editions.Select(edition => edition.Publisher).FirstOrDefault(publisher => !string.IsNullOrWhiteSpace(publisher)));
        Add("title.fact.translator", By(PersonRole.Translator));
        Add("title.fact.platforms", string.Join(", ", work.Platforms));
        Speak("title.audio", _languages?.AudioLanguages ?? []);
        Speak("title.subtitles", _languages?.SubtitleLanguages ?? []);
        if (_languages is { AudioLanguages.Length: 0 } && _editions.Count < 2) Speak("title.editions", _languages.EditionLanguages);
        Speak("title.fact.language", work.OriginalLanguage ?? "");
        if (!string.Equals(work.OriginalTitle, work.CanonicalTitle, StringComparison.OrdinalIgnoreCase)) Add("title.fact.original", work.OriginalTitle);
        Add("title.fact.quality", _languages?.Height is { } height ? height >= 2000 ? "4K" : height >= 900 ? "1080p" : height >= 660 ? "720p" : height.ToString(CultureInfo.InvariantCulture) + "p" : null);
        return new Card("title.short", new Facts([.. facts]) { Cells = true });
    }

    // a film or a series with a cast: who is named in the head or as a fact does not stand here again
    private bool HasPeople => _work is { MediaTypeId: MediaType.Movie or MediaType.Series } && _credits.Count >= 3;

    private Card? People()
    {
        if (!HasPeople) return null;
        var shown = _credits.DistinctBy(credit => (credit.PersonId, credit.PersonRoleId)).Take(12);
        return new Card("title.people", new MediaCredits([.. shown.Select(credit => new MediaCredit(credit.Name, string.IsNullOrWhiteSpace(credit.Credit) ? MediaCards.Plain(_texts, "title.role." + credit.PersonRoleId.ToString().ToLowerInvariant()) : credit.Credit, MediaCards.Image(credit.ImageUrl, 250)))]));
    }

    // the editions of a book when there are several: which is here, how far the person is in it, and it opens
    private Card? Editions(WorkDetailsV1 work)
    {
        if (_editions.Count < 2) return null;
        return new Card("title.edition", new EpisodeGrid([.. _editions.Select(edition => TitleUnits.Edition(edition, _files.FirstOrDefault(file => file.WorkEditionId == edition.Id && file.IsAvailable), work, _next?.AssetId, _texts))]) { Layout = EpisodeLayout.Rows });
    }

    // stored state only: opening the tab asks AniList nothing
    private Card AniListCard(WorkDetailsV1 work)
    {
        var body = new List<IComponent>();
        void Say(string key, params (string, string)[] words) => body.Add(new El(Tag.P, new Compose((ref Html h) => h.T(key, words))));
        var number = CultureInfo.InvariantCulture;
        if (_aniList is { IsConnected: false }) Say("title.anilist.not_connected");
        else if (_aniList is { IsOnList: false }) Say("title.anilist.not_listed");
        else if (_aniList is { } entry)
        {
            string Counted(int progress) => entry.Total is { } total ? MediaCards.Fill(_texts, "title.anilist.of", progress, total) : progress.ToString(number);
            var facts = new List<(string, IComponent)> { ("title.anilist.status", new Compose((ref Html h) => { var key = "title.anilist.status." + (entry.Status ?? "").ToLowerInvariant(); if (h.Texts.Has(key)) h.T(key); else h.Text(entry.Status ?? "\u2013"); })) };
            facts.Add(("title.anilist.there", new Text(Counted(entry.Progress))));
            facts.Add(("title.anilist.here", new Text(Counted(entry.LocalProgress))));
            body.Add(new Facts([.. facts]) { Cells = true });
            Say(entry.SyncProblemId switch
            {
                AniListSyncProblemType.SignInNeeded => "title.anilist.sign_in", AniListSyncProblemType.Unreachable => "title.anilist.unreachable", AniListSyncProblemType.SendingOff => "title.anilist.sending_off",
                AniListSyncProblemType.SendFailed => "title.anilist.send_failed",
                _ => entry.SyncStateId switch { AniListSyncStateType.LocalAhead => "title.anilist.ahead_here", AniListSyncStateType.AniListAhead => "title.anilist.ahead_there", AniListSyncStateType.Synchronized => "title.anilist.in_step", _ => "title.anilist.nothing_here" },
            });
        }
        var acts = new List<IComponent>();
        if (TitleHead.AniListHref(work) is { } href) acts.Add(new LinkButton(href, "title.anilist.open", ButtonKind.Neutral) { IconName = "external", NewTab = true });
        if (_aniList is not null) acts.Add(new LinkButton(AniListSettingsPage.Path, _aniList.IsConnected ? "title.anilist.settings" : "title.anilist.connect", ButtonKind.Neutral) { IconName = Ic.Sliders });
        if (acts.Count > 0) body.Add(new El(Tag.Div, [.. acts]).Class("cluster"));
        else if (body.Count == 0) Say("title.anilist.unknown");
        return new Card(null, new El(Tag.Div, [.. body]).Class("stack"));
    }
}
