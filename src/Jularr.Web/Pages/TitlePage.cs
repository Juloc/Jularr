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
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.AniList.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.AniList.V1;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Profile.V1;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Pages;

/// <summary>
/// The page of a title, in the order a person asks: its head (base's <see cref="MediaHero"/>) says how far they are and what comes next, with at most three keys and "More" for the rest, then what it is about. Under it one tray of tabs (<see cref="TabPanel"/>): its episodes season by
/// season (or its volumes, chapters, tracks), the overview (one block of facts, the people, similar titles) and where the person stands on AniList. The episodes come first when something of the title is here, else the overview; a title that is one file (a film, a book, a game) has the
/// overview alone, without tabs, with its editions when there are several. Only the open tab is read, in one read per block and never one per episode; the other seasons are read when they are opened.
/// Open to every signed-in role: the backend checks its own right (<c>profile.media.read</c>) for the mapped account and shows a title only to a profile that may see it. The rules stand in <see cref="TitleHead"/> and <see cref="TitleUnits"/>, the posts in <see cref="TitleMarkPage"/>,
/// <see cref="FavoriteHeartPage"/> and <see cref="TitleRequest"/>.
/// </summary>
// the mapped account, the title, its seasons, the episodes of the season the person is in and of the one shown, the mark that it was opened, the open tab with the people and the editions; a catalog title opened for the first time takes its details once and is read again
[Page(Path + "{id}", Base.Service.Permissions.Session), Budget(Calls = 14, Trips = 36, Kb = 460)]
public sealed partial class TitlePage(BaseSessionBridge bridge, OpenWorkV1 open, ReadWorkV1 read, ReadWorkSeasonsV1 readSeasons, ReadWorkEpisodesV1 readEpisodes, ReadWorkUnitsV1 readUnits, ReadWorkAvailabilityV1 readFiles,
    ReadWorkLanguagesV1 readLanguages, ReadWorkCreditsV1 readCredits, ReadWorkEditionsV1 readEditions, ReadWorkAniListV1 readAniList,
    ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, TextCatalog catalog, IServiceProvider services) : Page
{
    public const string Path = "/title/";

    private const string DefaultBack = MyLibraryPage.Path;
    private const string Units = "units", Over = "over", People = "people", Similar = "like", AniList = "anilist";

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
    private string _tab = Over;
    private DraftChoice _draft = null!;
    private string? _firstLanguage, _secondLanguage;
    private TimeZoneInfo _zone = TimeZoneInfo.Utc;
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
        _zone = services.GetService<Zones>()?.For(c.Caller) ?? TimeZoneInfo.Utc;
        _draft = DraftChoice.Read(c, ("hero", "Kopf", 3), ("tabs", "Reiter", 2), ("folgen", "Folgen", 2));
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
            // who made it stands under the name of a book and an album; with enough people they have a tab of their own
            _credits = await readCredits.ExecuteAsync<BaseDataList<WorkCreditV1>>(title, c.Ct);
            _work = work;
            var tabs = Tabs(work).Select(tab => tab.Key).ToArray();
            _tab = c.Query("tab") is { } asked && tabs.Contains(asked) ? asked : Over;
            if (_tab == Over) _languages = await readLanguages.ExecuteAsync<WorkLanguagesV1>(title, c.Ct);
            if (_tab == Over && work.MediaTypeId == MediaType.Book && _units.Count == 0) _editions = await readEditions.ExecuteAsync<BaseDataList<WorkEditionV1>>(title, c.Ct);
            if (work.AniListId is not null || _tab == AniList)
            {
                try { _aniList = await readAniList.ExecuteAsync<WorkAniListV1>(title, c.Ct); }
                catch (SecurityException) { /* the AniList module is off: the tab has the link alone, the head no sign */ }
            }
            if (_seasons.Count > 0) await ReadLanguagesAsync(c);
        }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("title_not_found", "No such title.")); }
        // the Library module is off or the right is missing: the title is not there for this person
        catch (SecurityException) { c.Fail(Error.NotFound("title_not_found", "No such title.")); }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    // the person's own two languages: an episode shows the flags a card shows
    private async ValueTask ReadLanguagesAsync(PageContext c)
    {
        try
        {
            if ((await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct)).ProfileId is not { } id) return;
            var profile = await readProfile.ExecuteAsync<ReadProfileResultV1>(new ReadProfileParametersV1(id), c.Ct);
            (_firstLanguage, _secondLanguage) = (profile.FirstContentLanguage, profile.SecondContentLanguage);
        }
        catch (SecurityException) { /* no right to the profile: no language flags */ }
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
        if (_season != current && c.Query("tab") == Units) _episodes = await readEpisodes.ExecuteAsync<BaseDataList<WorkEpisodeV1>>(new ReadWorkEpisodesParametersV1(title.WorkId, _season.Value), c.Ct);
    }

    private int Count => _seasons.Count > 0 ? _seasons.Where(season => season.SeasonNumber != 0).Sum(season => season.EpisodeCount) : _units.Count(unit => unit.WorkUnitTypeId == (_units.Count > 0 ? _units[0].WorkUnitTypeId : default));

    /// <summary>The tabs of a title, the overview first and open (the owner, 23 Dec): then what it is made of, who made it, titles like it, and AniList for what AniList knows.</summary>
    private IEnumerable<(string Key, string Text)> Tabs(WorkDetailsV1 work)
    {
        yield return (Over, MediaCards.Plain(_texts, "title.tab.over"));
        if (_seasons.Count > 0 || _units.Count > 0)
        {
            // how many there are stands in the head; volumes and chapters are chosen one level below
            var word = _seasons.Count > 0 ? "title.tab.episodes" : _units[0].WorkUnitTypeId switch { WorkUnitType.Volume => _units.Any(unit => unit.WorkUnitTypeId == WorkUnitType.Chapter) ? "title.tab.volumes_chapters" : "title.tab.volumes", WorkUnitType.Chapter => "title.tab.chapters", _ => "title.tab.tracks" };
            yield return (Units, MediaCards.Plain(_texts, word));
        }
        if (_credits.Count > 0) yield return (People, MediaCards.Plain(_texts, "title.people"));
        yield return (Similar, MediaCards.Plain(_texts, "title.similar"));
        if (work.AniListId is not null || work.MediaSubtypeId is not null) yield return (AniList, "AniList");
    }

    /// <summary>The page's address with its choices: only what differs from the page as it opens stands in it.</summary>
    private string Href(string? tab = null, int? season = null, bool? list = null, int? block = null, WorkUnitType? kind = null)
    {
        var query = new List<string>(6);
        if ((tab ?? _tab) != Over) query.Add("tab=" + (tab ?? _tab));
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
        var kind = LibraryKind.Of(work.MediaTypeId, work.MediaSubtypeId);
        // the banner is the head and the name stands once; a phone's bar has the way back and says where one is
        page.HeadInPage(MediaCards.Plain(_texts, kind?.TextKey ?? "mylibrary.all")).Back(_back);
        page.Place(LibraryKind.PlaceOf(DiscoverQuery.Route, kind));
        page.Add(_draft.Panel());
        page.Add(FavoriteHearts.Script);
        page.Add(new SwapPart(TitleUnits.HeadPart, Hero(work)));
        var tabs = Tabs(work).ToArray();
        IComponent[] shown = _tab switch
        {
            Units => UnitList(work),
            People => [PeopleCard()],
            Similar => [SimilarTitles(work, all: true)],
            AniList => [AniListCard(work)],
            _ => [.. Overview(work)],
        };
        var bar = tabs.Length > 1 ? new Tabs("title.tabs", [.. tabs.Select(tab => new NavLink(Href(tab.Key), "", tab.Key == _tab) { Text = tab.Text })]) : null;
        page.Add(new TabPanel(bar, shown) { Name = TitleUnits.ListPart, Tray = _draft["tabs"] == 'a' });
    }

    private static Deferred SimilarTitles(WorkDetailsV1 work, bool all = false) => new(TitleSimilar.AddressOf(work.Id, all), 360, 280) { Uses = ["c/MediaBack.js", "c/MediaRow.js"] };

    // the editions a person can choose from, one calm block of what the head does not say, the people, titles like it
    private IEnumerable<IComponent> Overview(WorkDetailsV1 work)
    {
        if (Editions(work) is { } editions) yield return editions;
        yield return Facts(work);
    }

    private EpisodeWord Word(WorkDetailsV1 work) => work.MediaTypeId switch { MediaType.Book => EpisodeWord.Read, MediaType.Music => EpisodeWord.Heard, _ => EpisodeWord.Seen };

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

    private Card PeopleCard()
    {
        var shown = _credits.DistinctBy(credit => (credit.PersonId, credit.PersonRoleId)).Take(24);
        return new Card(null, new MediaCredits([.. shown.Select(credit => new MediaCredit(credit.Name, string.IsNullOrWhiteSpace(credit.Credit) ? MediaCards.Plain(_texts, "title.role." + credit.PersonRoleId.ToString().ToLowerInvariant()) : credit.Credit, MediaCards.Image(credit.ImageUrl, 250)))]));
    }

    // the editions of a book when there are several: which is here, how far the person is in it, and it opens
    private Card? Editions(WorkDetailsV1 work)
    {
        if (_editions.Count < 2) return null;
        return new Card("title.edition", new EpisodeGrid([.. _editions.Select(edition => TitleUnits.Edition(edition, _files.FirstOrDefault(file => file.WorkEditionId == edition.Id && file.IsAvailable), work, _next?.AssetId, _texts))]) { Layout = EpisodeLayout.Rows });
    }

    /// <summary>The sentence on how the two stand to each other: the problem that keeps them apart, else who is ahead.</summary>
    private static string AniListWord(WorkAniListV1 entry) => entry.SyncProblemId switch
    {
        AniListSyncProblemType.SignInNeeded => "title.anilist.sign_in", AniListSyncProblemType.Unreachable => "title.anilist.unreachable", AniListSyncProblemType.SendingOff => "title.anilist.sending_off", AniListSyncProblemType.SendFailed => "title.anilist.send_failed",
        _ => entry.SyncStateId switch { AniListSyncStateType.LocalAhead => "title.anilist.ahead_here", AniListSyncStateType.AniListAhead => "title.anilist.ahead_there", AniListSyncStateType.Synchronized => "title.anilist.in_step", _ => "title.anilist.nothing_here" },
    };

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
            Say(AniListWord(entry));
        }
        var acts = new List<IComponent>();
        if (TitleHead.AniListHref(work) is { } href) acts.Add(new LinkButton(href, "title.anilist.open", ButtonKind.Neutral) { IconName = "external", NewTab = true });
        if (_aniList is not null) acts.Add(new LinkButton(AniListSettingsPage.Path, _aniList.IsConnected ? "title.anilist.settings" : "title.anilist.connect", ButtonKind.Neutral) { IconName = Ic.Sliders });
        if (acts.Count > 0) body.Add(new El(Tag.Div, [.. acts]).Class("cluster"));
        else if (body.Count == 0) Say("title.anilist.unknown");
        return new Card(null, new El(Tag.Div, [.. body]).Class("stack"));
    }
}
