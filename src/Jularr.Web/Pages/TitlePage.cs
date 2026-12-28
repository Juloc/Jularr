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
/// The page of a title, in the order a person asks: its head (base's <see cref="MediaHero"/>) says how far they are and what comes next, with at most three keys and "More" for the rest, then what it is about. Under it one tray of tabs (<see cref="TabPanel"/>): the panels of <see cref="TitleBody"/>, the overview first and open
/// first, then what the title is made of (the episodes of a series season by season are this page's own), its people, titles like it and AniList, only the tabs that make sense for its kind. Only the open tab is read, in one read per block and never one per episode; the other seasons are read when they are opened.
/// Open to every signed-in role: the backend checks its own right (<c>profile.media.read</c>) for the mapped account and shows a title only to a profile that may see it. The rules stand in <see cref="TitleHead"/> and <see cref="TitleUnits"/>, the posts in <see cref="TitleMarkPage"/>,
/// <see cref="FavoriteHeartPage"/> and <see cref="TitleRequest"/>.
/// </summary>
// the mapped account, the title, its seasons, the episodes of the season the person is in and of the one shown, the mark that it was opened, the open tab with the people and the editions; a catalog title opened for the first time takes its details once and is read again
[Page(Path + "{id}", Base.Service.Permissions.Session), Budget(Calls = 14, Trips = 46, Kb = 460)]
public sealed partial class TitlePage(BaseSessionBridge bridge, OpenWorkV1 open, ReadWorkV1 read, ReadWorkSeasonsV1 readSeasons, ReadWorkEpisodesV1 readEpisodes, ReadWorkUnitsV1 readUnits, ReadWorkAvailabilityV1 readFiles,
    ReadWorkCreditsV1 readCredits, ReadWorkAniListV1 readAniList,
    ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, TextCatalog catalog, IServiceProvider services) : Page
{
    public const string Path = "/title/";

    private const string DefaultBack = MyLibraryPage.Path;
    private const string Units = TitleBody.Units, Over = TitleBody.Over, AniList = TitleBody.AniList;

    private WorkDetailsV1? _work;
    private IReadOnlyList<WorkSeasonV1> _seasons = [];
    private IReadOnlyList<WorkEpisodeV1> _episodes = [];
    private IReadOnlyList<WorkUnitItemV1> _units = [];
    private IReadOnlyList<WorkCreditV1> _credits = [];
    private IReadOnlyList<WorkAvailabilityV1> _files = [];
    private TitleNext? _next;
    private TitleBody? _body;
    private DraftChoice? _draft;
    private TextSet _texts = TextSet.Empty;
    private string _back = DefaultBack;
    private string? _from;
    private string _tab = Over;
    private string? _firstLanguage, _secondLanguage;
    private TimeZoneInfo _zone = TimeZoneInfo.Utc;
    private bool _list, _admin;
    private int? _season, _defaultSeason, _block;
    private int _size = MediaView.Default;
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
        _draft = DraftChoice.Read(c, ("fold", "A: Taste wächst nach unten|B: Menü wie beim Rechtsklick|C: Tasten, der Rest wird dunkel", 3));
        _list = c.Query("view") == "list";
        _block = c.QueryInt("part");
        _admin = c.Caller is { Role: Roles.Admin };
        _zone = services.GetService<Zones>()?.For(c.Caller) ?? TimeZoneInfo.Utc;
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
            // stored state only: it asks AniList nothing
            WorkAniListV1? aniList = null, shown = null;
            if (TitleBody.HasAniList(work))
            {
                try
                {
                    aniList = await readAniList.ExecuteAsync<WorkAniListV1>(new WorkAniListParametersV1(id), c.Ct);
                    // the head speaks of the entry that is being followed; a season's episodes and the AniList tab of the one that is shown
                    shown = c.Query("tab") switch
                    {
                        AniList when c.QueryInt(TitleAniList.Which) is { } asked && asked != aniList.MediaId && aniList.Parts.Any(x => x.MediaId == asked) => await readAniList.ExecuteAsync<WorkAniListV1>(new WorkAniListParametersV1(id, asked), c.Ct),
                        Units when _season is { } season && aniList is { IsConnected: true, Parts.Count: > 0 } && TitleAniList.Covers(aniList, season) != true => await readAniList.ExecuteAsync<WorkAniListV1>(new WorkAniListParametersV1(id, seasonNumber: season), c.Ct),
                        _ => aniList,
                    };
                }
                catch (SecurityException) { /* the AniList module is off: the tab has the link alone, the head no sign */ }
            }
            // what stands under the head: its tabs, and what the open one needs
            _body = await TitleBody.ReadAsync(c, new TitleKnown(work, _seasons, _episodes, _units, _credits, _files, _next, aniList, shown), _texts, _from, _admin);
            _tab = _body.Tab;
            _work = work;
            if (_seasons.Count > 0) await ReadLanguagesAsync(c);
            if (_seasons.Count > 0 && _tab == Units) _size = await MediaSizes.OfEpisodesAsync(c);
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

    // the chapters of one book are no volumes: they are not its size
    private int Count => _units.Count > 0 && _units.All(unit => unit.WorkUnitTypeId == WorkUnitType.Chapter) && _work?.MediaSubtypeId is null ? 0 : _seasons.Count > 0 ? _seasons.Where(season => season.SeasonNumber != 0).Sum(season => season.EpisodeCount) : _units.Count(unit => unit.WorkUnitTypeId == (_units.Count > 0 ? _units[0].WorkUnitTypeId : default));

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
        page.Add(FavoriteHearts.Script);
        page.Add(CardFeel.Here);
        var draft = _draft!;
        page.Add(draft.Panel());
        page.Add(new SwapPart(TitleUnits.HeadPart, new TitleKeys(Hero(work), draft["fold"])));
        var body = _body!;
        var tabs = body.Tabs().ToArray();
        IComponent[] shown = _tab == Units && _seasons.Count > 0 ? UnitList(work) : body.Show();
        var bar = tabs.Length > 1 ? new Tabs("title.tabs", [.. tabs.Select(tab => new NavLink(body.Href(tab.Key, list: false), "", tab.Key == _tab) { Text = tab.Text })]) : null;
        page.Add(new TabPanel(bar, shown) { Name = TitleUnits.ListPart });
    }

    internal static EpisodeWord Word(WorkDetailsV1 work) => work.MediaTypeId switch { MediaType.Book => EpisodeWord.Read, MediaType.Music => EpisodeWord.Heard, _ => EpisodeWord.Seen };
}
