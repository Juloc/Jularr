using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Calendar.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Calendar.V1;
using Jularr.Backend.Service.User.Profile.V1;
using Jularr.Backend.Service.User.Request.V1;

namespace Jularr.Web.Pages;

/// <summary>What the address of the calendar asks for: the week counted from today's (0), one medium or all, the person's own titles or everything, and the look on a wide screen.</summary>
public sealed record CalendarQuery(int Week, LibraryKind? Kind, bool All, bool Rows)
{
    public const int Furthest = 26;

    public static CalendarQuery Read(PageContext c) => new(Math.Clamp(c.QueryInt("week") ?? 0, -Furthest, Furthest), LibraryKind.All.FirstOrDefault(k => k.Key == c.Query("kind")), c.Query("list") == "all", c.Query("v") == "b");

    public string Href
    {
        get
        {
            var pairs = new List<string>();
            if (Week != 0) pairs.Add("week=" + Week.ToString(CultureInfo.InvariantCulture));
            if (Kind is not null) pairs.Add("kind=" + Kind.Key);
            if (All) pairs.Add("list=all");
            if (Rows) pairs.Add("v=b");
            return pairs.Count == 0 ? CalendarPage.Path : CalendarPage.Path + "?" + string.Join('&', pairs);
        }
    }

    public string? Step(int by) => Math.Abs(Week + by) > Furthest ? null : (this with { Week = Week + by }).Href;
}

/// <summary>What comes out on one day of one title: one unit, or several of the same season or volume line ("S2 · F1–8").</summary>
public sealed record CalendarRelease(CalendarEntryV1 First, CalendarEntryV1 Last, int Units)
{
    /// <summary>The entries of a day as releases: units of one title and one season stand together.</summary>
    public static IReadOnlyList<CalendarRelease> Of(IEnumerable<CalendarEntryV1> entries) =>
        [.. entries.GroupBy(e => (e.WorkId, e.WorkUnitTypeId, e.ParentUnitNumber)).Select(g => { var all = g.OrderBy(e => e.UnitNumber).ToArray(); return new CalendarRelease(all[0], all[^1], all.Length); })];

    /// <summary>The first unit that can be opened, else the first.</summary>
    public MediaAvailability State(DateOnly today) =>
        First.IsAvailable ? MediaAvailability.Have
        : First.IsMonitored ? First.Day <= today ? MediaAvailability.Searching : MediaAvailability.None
        : First.IsRequested ? MediaAvailability.Requested : MediaAvailability.Requestable;

    public string? Unit(TextSet texts)
    {
        if (First is not { WorkUnitTypeId: { } type, UnitNumber: { } from }) return null;
        var number = Number(from) + (Units > 1 && Last.UnitNumber is { } to ? "–" + Number(to) : "");
        return type switch
        {
            WorkUnitType.Episode when First.ParentUnitNumber is { } season => MediaCards.Fill(texts, "calendar.unit.episode_of", Number(season), number),
            WorkUnitType.Episode => MediaCards.Fill(texts, "calendar.unit.episode", number),
            WorkUnitType.Volume => MediaCards.Fill(texts, "calendar.unit.volume", number),
            WorkUnitType.Chapter => MediaCards.Fill(texts, "calendar.unit.chapter", number),
            WorkUnitType.Track => MediaCards.Fill(texts, "calendar.unit.track", number),
            _ => number,
        };
    }

    private static string Number(decimal n) => n.ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>
/// The calendar: seven days from today (<c>?week=</c> steps a week), the person's own titles (on the watchlist or requested) or everything (<c>?list=all</c>), all media or one (<c>?kind=</c>), as base's <see cref="MediaWeek"/>: a board of seven columns or
/// rows (<c>?v=b</c>). A cover plays or reads what is here and requests what is missing (<see cref="CalendarRequestPage"/>), the title leads to the details, the heart is <see cref="FavoriteHeartPage"/>. The data has days but no times of day, so none is shown.
/// </summary>
// the account, who it is, its profile (the languages) and the releases
[Page(Path, Base.Service.Permissions.Session), Budget(Calls = 4, Trips = 12)]
public sealed class CalendarPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadCalendarV1 read, TextCatalog catalog) : Page
{
    public const string Path = "/calendar";

    private DateOnly _today, _from;
    private CalendarQuery _query = null!;
    private TextSet _texts = TextSet.Empty;
    private string? _first, _second;
    private IReadOnlyList<CalendarEntryV1> _entries = [];

    public override async ValueTask Load(PageContext c)
    {
        var services = c.Request.HttpContext.RequestServices;
        var zone = services.GetService<Zones>()?.For(c.Caller) ?? TimeZoneInfo.Utc;
        _today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime((services.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow(), zone).DateTime);
        _query = CalendarQuery.Read(c);
        _from = _today.AddDays(7 * _query.Week);
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            if (who.ProfileId is not { } id) { c.Fail(Error.Forbidden("no_account")); return; }
            try { var profile = await readProfile.ExecuteAsync<ReadProfileResultV1>(new ReadProfileParametersV1(id), c.Ct); (_first, _second) = (profile.FirstContentLanguage, profile.SecondContentLanguage); }
            catch (SecurityException) { /* no right to the profile: no language flags */ }
            try { _entries = [.. await read.ExecuteAsync<BaseDataList<CalendarEntryV1>>(new ReadCalendarParametersV1(_from, 7), c.Ct)]; }
            catch (SecurityException) { /* the Library or Calendar module is off: nothing comes */ }
        }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    private static bool Is(LibraryKind kind, CalendarEntryV1 e) => kind.Subtype is { } subtype ? e.MediaSubtypeId == subtype : e.MediaSubtypeId is null && e.MediaTypeId == kind.Type;

    public override void Define(PageBody page)
    {
        page.Title("calendar.title");
        page.WithoutHead().Add(new El(Tag.H1, new T("calendar.title")).Class("sr-only"));
        var mine = _entries.Where(e => _query.All || e.IsWatchlisted || e.IsRequested).ToArray();
        // only the media that come in this week, and the chosen one
        var kinds = LibraryKind.All.Where(k => k == _query.Kind || mine.Any(e => Is(k, e))).ToArray();
        string To(LibraryKind? kind) => (_query with { Kind = kind }).Href;
        page.TopBarSlot(new MediaSwitch(MediaCards.Plain(_texts, _query.Kind?.TextKey ?? "calendar.kinds.all"),
        [
            MenuItem.Link("calendar.kinds.all", To(null), Ic.Grid, current: _query.Kind is null),
            .. LibraryKind.All.Select(k => MenuItem.Link(k.TextKey, To(k), MediaCards.KindIcon(k.Type, k.Subtype), current: k == _query.Kind)),
        ]));
        page.Add(new MediaWeekBar(_from, _from.AddDays(6), _query.Step(-1), _query.Step(1))
        {
            LabelKey = "calendar.weeks", PreviousKey = "calendar.week.previous", NextKey = "calendar.week.next", TodayKey = "calendar.week.today", TodayHref = _query.Week == 0 ? null : (_query with { Week = 0 }).Href,
            KindsKey = "calendar.kinds",
            Kinds = [new NavLink(To(null), "calendar.kinds.all", _query.Kind is null, Ic.Grid), .. kinds.Select(k => new NavLink(To(k), k.TextKey, k == _query.Kind, MediaCards.KindIcon(k.Type, k.Subtype)))],
            Only = new NavLink((_query with { All = !_query.All }).Href, "calendar.list.mine", !_query.All, "heart"),
            LooksKey = "calendar.looks",
            Looks = [new NavLink((_query with { Rows = false }).Href, "calendar.look.board", !_query.Rows, Ic.Calendar), new NavLink((_query with { Rows = true }).Href, "calendar.look.rows", _query.Rows, "list")],
        });
        var shown = mine.Where(e => _query.Kind is null || Is(_query.Kind, e)).ToArray();
        if (shown.Length == 0)
        {
            page.Add(_query.Step(1) is { } next ? new EmptyState(Ic.Calendar, "calendar.empty", "calendar.empty_text", next, "calendar.week.next", Ic.Right) : new EmptyState(Ic.Calendar, "calendar.empty", "calendar.empty_text"));
            return;
        }
        page.Add(new MediaWeek("calendar.week_label", _today, [.. Enumerable.Range(0, 7).Select(i => _from.AddDays(i)).Select(day => new MediaWeekDay(day, [.. CalendarRelease.Of(shown.Where(e => e.Day == day)).Select(Card)]))])
        {
            Look = _query.Rows ? MediaWeekLook.Rows : MediaWeekLook.Board, NoneKey = "calendar.empty_day",
        });
    }

    private MediaCard Card(CalendarRelease release)
    {
        var e = release.First;
        var id = "c-" + e.Day.DayNumber.ToString(CultureInfo.InvariantCulture) + "-" + e.WorkId.ToString(CultureInfo.InvariantCulture) + (e.ParentUnitNumber is { } season ? "-" + ((int)season).ToString(CultureInfo.InvariantCulture) : "");
        var back = _query.Href + "#" + id;
        var state = release.State(_today);
        var reads = e.MediaAssetTypeId is MediaAssetType.Ebook or MediaAssetType.Comic;
        var details = MediaCards.DetailsHref(e.WorkId) + "?from=" + Uri.EscapeDataString(_query.Href);
        var asks = state == MediaAvailability.Requestable;
        var posts = asks && e.MediaTypeId != MediaType.Game;
        return new MediaCard(e.Title, details)
        {
            Id = id, Image = MediaCards.Image(e.PosterUrl), Kind = MediaCards.KindWord(_texts, e.MediaTypeId, e.MediaSubtypeId), KindIcon = MediaCards.KindIcon(e.MediaTypeId, e.MediaSubtypeId), KindAsIcon = true,
            Year = release.Unit(_texts) ?? MediaCards.KindWord(_texts, e.MediaTypeId, e.MediaSubtypeId), Languages = MediaCards.Languages(e.AudioLanguages, e.SubtitleLanguages, _first, _second), Availability = state,
            // a game is requested for one of its platforms, which is chosen on its details
            CoverHref = e.MediaAssetId is { } file ? (reads ? "/Read/" : "/Player/") + file.ToString(CultureInfo.InvariantCulture) : asks && !posts ? details : null, OverlayIcon = reads ? Ic.Book : "play",
            CoverPost = posts ? (CalendarRequestPage.Door(e.WorkId), [("back", back)]) : null,
            CoverKey = asks ? "media.cover.request" : "media.cover.play",
            Heart = new MediaHeart(FavoriteHeartPage.Door(e.WorkId), e.IsWatchlisted, ("back", back)),
        };
    }
}

/// <summary>The post door of a cover that is not here: requests the title for the person and returns to the card (<c>back</c>, a path of this server).</summary>
[Page(Start + "{id}", Base.Service.Permissions.Session, MaxBody = 1024, PostOnly = true), Budget(Calls = 3, Trips = 40)]
public sealed class CalendarRequestPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, CreateRequestV1 create) : Page
{
    public const string Start = CalendarPage.Path + "/request/";

    public static string Door(long id) => Start + id.ToString(CultureInfo.InvariantCulture);

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("work_not_found", "No such title."));
        var back = RequestChecks.LocalOrNull(form.Get("back")) is { Length: <= 200 } local ? local : CalendarPage.Path;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            if (who.UiLocaleId is not { } locale) return PageResult.Fail(Error.Forbidden("no_account"));
            await create.ExecuteAsync<CreateRequestResultV1>(new CreateRequestParametersV1(id), new CreateRequestDataV1(locale), c.Ct);
        }
        // the request rules refuse: a medium that is blocked, or too many requests in the rule's days
        catch (DataValidationException e) when (e.Code is "request_limit" or "request_media_blocked") { return PageResult.Redirect(back, "calendar." + e.Code); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("work_not_found", "No such title.")); }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden("module_off", "Requests are off.")); }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }
        return PageResult.Redirect(back, "calendar.requested");
    }

    public override void Define(PageBody page) { }
}
