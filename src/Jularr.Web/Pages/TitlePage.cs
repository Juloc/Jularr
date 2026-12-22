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
/// The page of a title: its head (base's <see cref="MediaHero"/> with every action), and under one row of tabs its episodes season by season (or its volumes, chapters, tracks), the overview (languages, facts, similar titles) and where the person stands on AniList.
/// The episodes come first when something of the title is here, else the overview; a title that is one file (a film, a book, a game) has the overview alone. Only the open tab is read, in one read per block and never one per episode; the other seasons are read when they are opened.
/// Open to every signed-in role: the backend checks its own right (<c>profile.media.read</c>) for the mapped account and shows a title only to a profile that may see it. The rules stand in <see cref="TitleHead"/> and <see cref="TitleUnits"/>, the posts in <see cref="TitleMarkPage"/>,
/// <see cref="FavoriteHeartPage"/> and <see cref="TitleRequest"/>.
/// </summary>
// the mapped account, the title, its seasons, the episodes of the season the person is in and of the one shown, the mark that it was opened, the open tab; a catalog title opened for the first time takes its details once and is read again
[Page(Path + "{id}", Base.Service.Permissions.Session), Budget(Calls = 8, Trips = 24, Kb = 320)]
public sealed class TitlePage(BaseSessionBridge bridge, OpenWorkV1 open, ReadWorkV1 read, ReadWorkSeasonsV1 readSeasons, ReadWorkEpisodesV1 readEpisodes, ReadWorkUnitsV1 readUnits, ReadWorkAvailabilityV1 readFiles,
    ReadWorkLanguagesV1 readLanguages, ReadWorkAniListV1 readAniList, TextCatalog catalog) : Page
{
    public const string Path = "/title/";

    private const string DefaultBack = MyLibraryPage.Path;
    private const string Units = "units", Over = "over", Similar = "like", AniList = "anilist";

    private WorkDetailsV1? _work;
    private IReadOnlyList<WorkSeasonV1> _seasons = [];
    private IReadOnlyList<WorkEpisodeV1> _episodes = [];
    private IReadOnlyList<WorkUnitItemV1> _units = [];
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
                _next = TitleHead.NextFile((await readFiles.ExecuteAsync<PageResult<WorkAvailabilityV1>>(new ReadWorkAvailabilityParametersV1(id, page: 1, pageSize: 24), c.Ct)).Items);
            var tabs = Tabs(work).Select(tab => tab.Key).ToArray();
            _defaultTab = tabs.Contains(Units) && _next is not null ? Units : Over;
            _tab = c.Query("tab") is { } asked && tabs.Contains(asked) ? asked : _defaultTab;
            if (_tab == Over) _languages = await readLanguages.ExecuteAsync<WorkLanguagesV1>(title, c.Ct);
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
            var word = _seasons.Count > 0 ? "title.tab.episodes" : _units[0].WorkUnitTypeId switch { WorkUnitType.Volume => "title.tab.volumes", WorkUnitType.Chapter => "title.tab.chapters", _ => "title.tab.tracks" };
            yield return (Units, MediaCards.Plain(_texts, word) + (Count > 0 ? " " + Count.ToString(CultureInfo.InvariantCulture) : ""));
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
        if (tabs.Length > 1) page.Add(new Chips("title.tabs", [.. tabs.Select(tab => new Chip(Href(tab.Key), null, tab.Key == _tab, Text: tab.Text))]));
        switch (_tab)
        {
            case Units: page.Add(new SwapPart(TitleUnits.ListPart, UnitList(work))); break;
            case Similar: page.Add(SimilarTitles(work)); break;
            case AniList: page.Add(AniListCard(work)); break;
            default:
                IComponent[] cards = Languages() is { } languages ? [languages, Facts(work)] : [Facts(work)];
                page.Add(cards.Length > 1 ? new El(Tag.Div, cards).Class("duo") : cards[0]);
                page.Add(SimilarTitles(work));
                break;
        }
    }

    private static Deferred SimilarTitles(WorkDetailsV1 work) => new(TitleSimilar.AddressOf(work.Id), 360, 280) { Uses = ["c/MediaBack.js", "c/MediaRow.js"] };

    private EpisodeWord Word(WorkDetailsV1 work) => work.MediaTypeId switch { MediaType.Book => EpisodeWord.Read, MediaType.Music => EpisodeWord.Heard, _ => EpisodeWord.Seen };

    private MediaHero Hero(WorkDetailsV1 work)
    {
        var here = Href();
        var plex = _next is null && Uri.TryCreate(work.PlexUrl, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps ? work.PlexUrl : null;
        var main = _next is { } next ? TitleHead.Main(work, next, _texts) : plex is not null ? new LinkButton(plex, "title.plex", true) { IconName = "play", NewTab = true } : null;
        var (state, percent, count) = MediaCards.Availability(work.AvailabilityStateId, work.IsRequestable ? MediaStateType.NotRequested : null, work.AvailableUnits, work.MonitoredUnits);
        var game = work.MediaTypeId == MediaType.Game;
        PostButton Post(string action, string key, string icon, params (string, string)[] fields) => new(action, key) { Kind = ButtonKind.Neutral, Mini = false, IconName = icon, Fields = fields };
        PostButton Request(string key, ButtonKind kind) => new(TitleRequest.Door(work.Id), key) { Kind = kind, Mini = false, IconName = Ic.Plus, Fields = TitleRequest.Fields(here) };

        // the order the owner settled: go on, from the start, trailer, the list, all seen, ask for the rest; then what only some titles or people have
        var acts = new List<IComponent>(8);
        // the place in the one file that is open now, not the progress of the whole title
        if (_next is { Started: true } started && !game) acts.Add(Post(TitleMarkPage.Door(work.Id), "title.restart", Ic.Refresh, [.. TitleMarkPage.Fields(here, started.UnitId, EpisodeWord.Seen), ("restart", started.Href)]));
        if (work.TrailerKey is { Length: > 0 } trailer) acts.Add(new LinkButton("https://www.youtube.com/watch?v=" + Uri.EscapeDataString(trailer), "title.trailer", ButtonKind.Neutral) { IconName = Ic.Video, NewTab = true });
        acts.Add(Post(FavoriteHeartPage.Door(work.Id), work.IsWatchlisted ? "title.listed" : "title.list", work.IsWatchlisted ? Ic.Check : "heart", ("back", here), (MediaHeart.Field, work.IsWatchlisted ? "false" : "true")));
        if (!game && (_next is not null || Count > 0))
        {
            var done = work.ProgressStateId == ProgressStateType.Finished;
            var word = Word(work);
            var key = done ? EpisodeSeen.TextKey(word, undo: true) : (_seasons.Count > 0 || _units.Count > 0 ? "title.all_" : "title.one_") + word.ToString().ToLowerInvariant();
            acts.Add(Post(TitleMarkPage.Door(work.Id), key, done ? Ic.X : Ic.Check, [.. TitleMarkPage.Fields(here, null, word), (EpisodeSeen.Field, done ? "false" : "true")]));
        }
        // a game is asked for one of its platforms: the dialog has them
        LinkButton Platform(ButtonKind kind) => new(TitleGameRequestPage.AddressOf(work.Id), "title.request", kind) { IconName = Ic.Plus, Dialog = true };
        if (work.IsRequestable && main is not null) acts.Add(game ? Platform(ButtonKind.Neutral) : Request("title.request_missing", ButtonKind.Neutral));
        if (work.IsRequestable && main is null && game) main = Platform(ButtonKind.Primary);
        if (work.RequestId is { } request && work.RequestStatusTypeId is >= AcquisitionRequestStatusType.Open and <= AcquisitionRequestStatusType.Importing)
            acts.Add(Post(TitleRequest.UndoAddress(work.Id, request, here), "title.withdraw", Ic.X));
        if (_admin && (state is MediaAvailability.Partial or MediaAvailability.Searching or MediaAvailability.Requested or MediaAvailability.Missing))
            acts.Add(Post(WorkActions.SearchStart(work.Id) + "0", "title.search", Ic.Search, ("back", here)));
        if (_admin) acts.Add(new LinkButton(WorkPage.Path + work.Id.ToString(CultureInfo.InvariantCulture), "title.manage", ButtonKind.Neutral) { IconName = Ic.Sliders });

        return new MediaHero(work.CanonicalTitle, TitleHead.Synopsis(work.Overview))
        {
            Image = MediaCards.Image(work.BackdropUrl), Sources = MediaCards.Sources(work.BackdropUrl, MediaCards.BannerWidth), Poster = MediaCards.Image(work.PosterUrl, MediaCards.PosterWidth), PosterSources = MediaCards.Sources(work.PosterUrl, MediaCards.PosterWidth), Back = _back, ShortOnPhone = true,
            Tags = [.. TitleHead.Tags(work, Count, _texts)], Availability = state, AvailabilityPercent = percent, AvailabilityCount = count,
            Progress = TitleHead.Progress(work, _seasons, _next, _texts),
            Primary = main, PrimaryPost = main is null && work.IsRequestable ? Request("title.request", ButtonKind.Primary) : null, Actions = [.. acts],
        };
    }

    private El UnitList(WorkDetailsV1 work)
    {
        var episodes = _seasons.Count > 0;
        var covers = !episodes && _kind is WorkUnitType.Volume;
        var units = episodes ? [] : _units.Where(unit => unit.WorkUnitTypeId == _kind).ToArray();
        var numbers = episodes ? _episodes.Select(x => x.Number).ToArray() : [.. units.Select(x => x.Number)];
        var next = episodes ? Index(_episodes, x => x.MediaAssetId) : Index(units, x => x.MediaAssetId);
        var block = TitleUnits.Block(numbers.Length, _block, next);
        var picture = MediaCards.Image(episodes ? work.BackdropUrl ?? work.PosterUrl : work.PosterUrl, 500);
        var on = new TitleUnitContext(work.Id, Href(), picture, _next?.AssetId, work.ProgressStateId == ProgressStateType.InProgress);
        var from = block * TitleUnits.BlockSize;
        EpisodeCard[] cards = episodes ? [.. _episodes.Skip(from).Take(TitleUnits.BlockSize).Select((x, at) => TitleUnits.Episode(x, on, _texts, day => Day(_texts, day), from + at == 0))]
            : [.. units.Skip(from).Take(TitleUnits.BlockSize).Select((x, at) => TitleUnits.Unit(x, on, _texts, day => Day(_texts, day), from + at == 0))];

        Chip[] choice = episodes ? _seasons.Count < 2 ? [] : [.. _seasons.Select(x => new Chip(Href(season: x.SeasonNumber), null, x.SeasonNumber == _season, Text: SeasonName(x)))]
            : [.. _units.Select(x => x.WorkUnitTypeId).Distinct().ToArray() is { Length: > 1 } kinds ? kinds.Select(kind => new Chip(Href(kind: kind), kind == WorkUnitType.Chapter ? "title.tab.chapters" : "title.tab.volumes", kind == _kind)) : []];
        var blocks = TitleUnits.Blocks(numbers, block, part => Href(block: part));
        var head = new EpisodeHead(choice.Length > 0 ? new Chips("title.seasons", choice) : null, covers ? null : new Capsule("title.view",
            new NavLink(Href(list: false), "title.view.tiles", !_list, "grid"), new NavLink(Href(list: true), "title.view.list", _list, Ic.List)))
        { Blocks = blocks.Length > 0 ? new Chips("title.blocks", blocks) : null };
        IComponent list = cards.Length == 0 ? new EmptyState(Ic.Video, "title.no_units") { Compact = true } : new EpisodeGrid(cards) { Layout = _list && !covers ? EpisodeLayout.List : EpisodeLayout.Tiles, Poster = covers };
        return new El(Tag.Div, head, list).Class("stack");

        int Index<T>(IReadOnlyList<T> all, Func<T, long?> asset)
        {
            for (var i = 0; i < all.Count; i++) if (_next is not null && asset(all[i]) == _next.AssetId) return i;
            return -1;
        }
    }

    private string SeasonName(WorkSeasonV1 season) => season.SeasonNumber == 0 ? MediaCards.Plain(_texts, "title.specials") : MediaCards.Fill(_texts, "title.season", season.SeasonNumber);

    // null when nothing of the title says a language
    private Card? Languages()
    {
        if (_languages is not { } found) return null;
        var rows = new List<IComponent>(3);
        void Line(string key, string[] codes)
        {
            if (codes.Length > 0) rows.Add(new ListRow(null, new Compose((ref Html h) => h.T(key)), new Text(string.Join(", ", codes.Select(code => LanguageLabel.Name(code) ?? code).Distinct())), new LanguageFlags([.. codes.Take(6).Select(code => new LanguageFlag(code))])));
        }
        Line("title.audio", found.AudioLanguages);
        Line("title.subtitles", found.SubtitleLanguages);
        Line("title.editions", found.EditionLanguages);
        return rows.Count == 0 ? null : new Card("title.languages", new RowList([.. rows]));
    }

    private Card Facts(WorkDetailsV1 work)
    {
        var facts = new List<(string, IComponent)>(10);
        void Add(string key, string? value) { if (!string.IsNullOrWhiteSpace(value)) facts.Add((key, new Text(value))); }
        Add("title.fact.released", work.ReleasedOn is { } day ? Day(_texts, day) : work.ReleaseYear?.ToString(CultureInfo.InvariantCulture));
        Add(work.MediaTypeId == MediaType.Movie ? "title.fact.length" : "title.fact.size", TitleHead.Size(work, Count, _texts));
        if (_seasons.Count(season => season.SeasonNumber != 0) is > 1 and var seasons) Add("title.fact.seasons", seasons.ToString(CultureInfo.InvariantCulture));
        Add("title.fact.genres", string.Join(", ", GenreWords.Shown(_texts, (work.Genres ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Take(4)));
        Add("title.fact.studio", work.Studio);
        Add("title.fact.platforms", string.Join(", ", work.Platforms));
        Add("title.fact.language", work.OriginalLanguage is { } code ? LanguageLabel.Name(code) ?? code : null);
        if (!string.Equals(work.OriginalTitle, work.CanonicalTitle, StringComparison.OrdinalIgnoreCase)) Add("title.fact.original", work.OriginalTitle);
        Add("title.fact.rating", work.Rating is > 0 and { } rating ? MediaCards.OneDecimal(_texts, rating) + (TitleHead.Catalog(work.RatingSource) is { } source ? " \u00b7 " + source : "") : null);
        Add("title.fact.quality", _languages?.Height is { } height ? height >= 2000 ? "4K" : height >= 900 ? "1080p" : height >= 660 ? "720p" : height.ToString(CultureInfo.InvariantCulture) + "p" : null);
        Add("title.fact.franchise", work.FranchiseName);
        return new Card("title.short", new Facts([.. facts]) { TwoColumns = true });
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
            body.Add(new Facts([.. facts]));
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
