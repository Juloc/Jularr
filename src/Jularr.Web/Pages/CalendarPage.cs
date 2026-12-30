using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Calendar.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Calendar.V1;

namespace Jularr.Web.Pages;

/// <summary>The three views of the calendar.</summary>
public enum CalendarView { Week, Day, Month }

/// <summary>What the address of the calendar asks for: the view, the chosen day (none: today), the medium (none: every one, as everywhere the place in the menu) and whether titles that are not the person's own show too.
/// View and "only mine" are kept on this device (<see cref="Cookie"/>), so they stay when one changes the medium in the menu.</summary>
public sealed record CalendarQuery(CalendarView View, DateOnly? Day, LibraryKind? Kind, bool All)
{
    /// <summary>How far the calendar goes from today, in days: a day beyond it is not found.</summary>
    public const int Furthest = 730;

    private const string DayFormat = "yyyy-MM-dd", Cookie = "calendar", Everything = "all";
    private const int MaxSearch = 100;

    /// <summary>Only titles with these words; "" for every title. It runs through every address of the calendar and is not kept on the device.</summary>
    public string Search { get; init; } = "";

    private string SearchPart => Search.Length > 0 ? "&q=" + Uri.EscapeDataString(Search) : "";

    public static string Word(DateOnly day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);

    private static string Word(CalendarView view) => view.ToString().ToLowerInvariant();

    private static CalendarView? ViewOf(string? word) => word is { Length: > 0 } && char.IsAsciiLetter(word[0]) && Enum.TryParse<CalendarView>(word, true, out var view) && Enum.IsDefined(view) ? view : null;

    public static CalendarQuery Read(PageContext c, LibraryKind? kind)
    {
        var kept = (c.Request.Cookies[Cookie] ?? "").Split('.');
        return new(ViewOf(c.Query("view")) ?? ViewOf(kept[0]) ?? CalendarView.Week,
            DateOnly.TryParseExact(c.Query("day"), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null, kind,
            c.Query("list") is { } list ? list == Everything : kept.Contains(Everything))
        {
            Search = new string([.. (c.Query("q") ?? "").Where(x => !char.IsControl(x)).Take(MaxSearch)]).Trim(),
        };
    }

    /// <summary>Notes the view and "only mine" on this device: a choice of the look, nothing of the person.</summary>
    public void Keep(PageContext c) => c.Request.HttpContext.Response.Cookies.Append(Cookie, Word(View) + (All ? "." + Everything : ""),
        new Microsoft.AspNetCore.Http.CookieOptions { Path = "/", HttpOnly = true, SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Lax, Secure = c.Request.IsHttps, MaxAge = TimeSpan.FromDays(365), IsEssential = true });

    public string Path => Kind is null ? CalendarPage.Path : CalendarPage.Path + "/" + Kind.Key;

    // every address says view and list, because what is kept answers for the one it leaves out
    /// <summary>The part with the days around <see cref="Day"/>.</summary>
    public string More => MoreRoute + "?list=" + (All ? Everything : "mine") + (Kind is null ? "" : "&kind=" + Kind.Key) + (Day is { } day ? "&day=" + Word(day) : "") + SearchPart;

    public const string MoreRoute = "/calendar-days";

    public string Href => Path + "?view=" + Word(View) + "&list=" + (All ? Everything : "mine") + (Day is { } day ? "&day=" + Word(day) : "") + SearchPart;

    /// <summary>What the search's form sends along: the view, the list and the day.</summary>
    public (string Name, string Value)[] Kept => [("view", Word(View)), ("list", All ? Everything : "mine"), .. Day is { } day ? new[] { ("day", Word(day)) } : []];

    public bool Finds(string title) => Search.Length == 0 || title.Contains(Search, StringComparison.CurrentCultureIgnoreCase);

    public bool Shows(MediaType type, MediaSubtype? subtype) => Kind is null || LibraryKind.Of(type, subtype) == Kind;
}

/// <summary>The days a view shows around a day: a week from Monday, a month, a day; and the step to the one before or after it.</summary>
public static class CalendarStep
{
    public static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    /// <summary>The first day that is read and how many: a day is read with the three before and after it, a month with the days of its neighbours that fill its first and last week.</summary>
    public static (DateOnly From, int Days) Read(CalendarView view, DateOnly day)
    {
        if (view == CalendarView.Day) return (day.AddDays(-CalendarDayView.Span / 2), CalendarDayView.Span);
        if (view == CalendarView.Week) return (MondayOf(day), 7);
        var first = new DateOnly(day.Year, day.Month, 1);
        var from = MondayOf(first);
        return (from, MondayOf(first.AddMonths(1).AddDays(-1)).AddDays(7).DayNumber - from.DayNumber);
    }

    /// <summary>The chosen day one step back or on: a day, a week (the same weekday) or a month (its first day).</summary>
    public static DateOnly Move(CalendarView view, DateOnly day, int by) => view switch { CalendarView.Month => new DateOnly(day.Year, day.Month, 1).AddMonths(by), CalendarView.Day => day.AddDays(by), _ => day.AddDays(7 * by) };
}

/// <summary>What comes out on one day of one title at one time: one unit, or several of the same season or volume line ("S2 · F1–8").</summary>
public sealed record CalendarRelease(CalendarEntryV1 First, CalendarEntryV1 Last, int Units)
{
    public static IReadOnlyList<CalendarRelease> Of(IEnumerable<CalendarEntryV1> entries) =>
        [.. entries.GroupBy(e => (e.Day, e.WorkId, e.WorkUnitTypeId, e.ParentUnitNumber, e.ReleasedAt)).Select(g => { var all = g.OrderBy(e => e.UnitNumber).ToArray(); return new CalendarRelease(all[0], all[^1], all.Length); })];

    /// <summary>The one state of a release: here, asked for by the person, not out yet, looked for (it is monitored), or out and not here.</summary>
    public MediaAvailability State(DateOnly today, DateTime now) =>
        First.IsAvailable ? MediaAvailability.Have
        : First.IsRequested ? MediaAvailability.Requested
        : (First.ReleasedAt is { } at ? at > now : First.Day > today) ? MediaAvailability.Upcoming
        : First.IsMonitored ? MediaAvailability.Searching : MediaAvailability.Missing;

    public string? Unit(TextSet texts)
    {
        if (MediaCards.UnitText(texts, First.WorkUnitTypeId, First.UnitNumber, First.ParentUnitNumber) is not { } unit) return null;
        // the word joiners keep "F1–7" on one line in a narrow card
        return Units > 1 && Last.UnitNumber is { } to ? unit + "\u2060–\u2060" + to.ToString("0.###", CultureInfo.InvariantCulture) : unit;
    }
}

/// <summary>One read of the calendar for a page: the person's time zone, today and now in it, the chosen day and the releases of the shown days. It is one call of the service.</summary>
public sealed class CalendarBoard
{
    private ILookup<DateOnly, CalendarRelease> _releases = Array.Empty<CalendarRelease>().ToLookup(r => r.First.Day);

    private CalendarBoard(CalendarQuery query, TextSet texts, TimeZoneInfo zone, DateTimeOffset now)
    {
        (Query, Texts, Zone, Now) = (query, texts, zone, now.UtcDateTime);
        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        (Today, Clock) = (DateOnly.FromDateTime(local), TimeOnly.FromDateTime(local));
        Chosen = query.Day ?? Today;
    }

    public CalendarQuery Query { get; }
    public TextSet Texts { get; }
    public TimeZoneInfo Zone { get; }
    public DateTime Now { get; }
    public DateOnly Today { get; }

    /// <summary>The time of day now, in the person's zone.</summary>
    public TimeOnly Clock { get; }

    /// <summary>The day the view is about: the day of a day view, the day pressed in a week or month.</summary>
    public DateOnly Chosen { get; }

    /// <summary>Reads what <paramref name="query"/> asks for. Null when the request was refused (the context says why).</summary>
    public static async Task<CalendarBoard?> ReadAsync(PageContext c, CalendarQuery query, BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadCalendarV1 read, TextCatalog catalog)
    {
        var services = c.Request.HttpContext.RequestServices;
        var zone = services.GetService<Zones>()?.For(c.Caller) ?? TimeZoneInfo.Utc;
        var board = new CalendarBoard(query, catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage), zone, (services.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow());
        if (!board.Reaches(board.Chosen)) { c.Fail(Error.NotFound()); return null; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return null; }
        try
        {
            var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            if (who.ProfileId is null) { c.Fail(Error.Forbidden("no_account")); return null; }
            // the database knows zones by their IANA names; a system that names them otherwise is asked for the other name
            var name = zone.HasIanaId ? zone.Id : TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : "UTC";
            var (from, days) = CalendarStep.Read(query.View, board.Chosen);
            try
            {
                var entries = await read.ExecuteAsync<BaseDataList<CalendarEntryV1>>(new ReadCalendarParametersV1(from, days, name), c.Ct);
                board._releases = CalendarRelease.Of(entries.Where(e => (query.All || e.IsWatchlisted || e.IsRequested) && query.Shows(e.MediaTypeId, e.MediaSubtypeId) && query.Finds(e.Title))).ToLookup(r => r.First.Day);
            }
            catch (SecurityException) { /* the Library or Calendar module is off: nothing comes */ }
            return board;
        }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); return null; }
    }

    /// <summary>A search that finds nothing in the days the view reads.</summary>
    public bool FoundNothing => Query.Search.Length > 0 && _releases.Count == 0;

    /// <summary>Whether the calendar goes as far as a day.</summary>
    public bool Reaches(DateOnly day) => Math.Abs((long)day.DayNumber - Today.DayNumber) <= CalendarQuery.Furthest;

    // ---- the address and the words ----

    /// <summary>The address with <paramref name="day"/> chosen; today names no day.</summary>
    public CalendarQuery At(DateOnly day) => Query with { Day = day == Today ? null : day };

    private string Word(string key) => MediaCards.Plain(Texts, key);
    private string Month(int month, bool brief) => Word((brief ? "period.m" : "day.mon.") + month.ToString(CultureInfo.InvariantCulture));
    private string Year(DateOnly day) => day.Year == Today.Year ? "" : " " + day.Year.ToString(CultureInfo.InvariantCulture);

    /// <summary>The name of what is shown, in the bar: "21. bis 27. Dezember", "Heute, Mittwoch, 23. Dezember", "Dezember 2026"; brief for a phone. A year stands only where it is not this one (a month always says it).</summary>
    public string Title(bool brief)
    {
        if (Query.View == CalendarView.Month) return Month(Chosen.Month, false) + " " + Chosen.Year.ToString(CultureInfo.InvariantCulture);
        if (Query.View == CalendarView.Day) return DayTitle(Chosen, brief);
        var first = CalendarStep.MondayOf(Chosen);
        var last = first.AddDays(6);
        // within one month the whole wording fits a phone too
        return (first.Month == last.Month ? MediaCards.Fill(Texts, "calendar.range.month", first.Day, last.Day, Month(last.Month, false))
            : MediaCards.Fill(Texts, "calendar.range.months", first.Day, Month(first.Month, true), last.Day, Month(last.Month, brief))) + Year(last);
    }

    public string DayTitle(DateOnly day, bool brief)
    {
        var weekday = brief ? Word("fmt.weekday." + (((int)day.DayOfWeek + 6) % 7 + 1).ToString(CultureInfo.InvariantCulture)).TrimEnd('.') : Word("day.wd." + ((int)day.DayOfWeek).ToString(CultureInfo.InvariantCulture));
        var name = MediaCards.Fill(Texts, "calendar.day_title", weekday, day.Day, Month(day.Month, false)) + Year(day);
        var before = brief ? null : day == Today ? "calendar.today" : day == Today.AddDays(1) ? "calendar.tomorrow" : null;
        return before is null ? name : Word(before) + ", " + name;
    }

    // ---- the releases ----

    private TimeOnly? Time(DateTime? at) => at is { } utc ? TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone)) : null;

    private ReleaseCard Card(CalendarRelease release)
    {
        var e = release.First;
        return new(e.Title, MediaCards.DetailsHref(e.WorkId))
        {
            Time = Time(e.ReleasedAt), Image = MediaCards.Image(e.PosterUrl, 250), KindIcon = MediaCards.KindIcon(e.MediaTypeId, e.MediaSubtypeId),
            State = release.State(Today, Now), Line = release.Unit(Texts) ?? MediaCards.KindWord(Texts, e.MediaTypeId, e.MediaSubtypeId),
        };
    }

    // the releases of one time of a day stand by their titles; the parts put those without a time first, then by the time
    public ReleaseDate Date(DateOnly day) => new(day, [.. _releases[day].OrderBy(r => r.First.Title, PersonOrder.Of(Texts)).Select(Card)])
    {
        Href = (At(day) with { View = CalendarView.Day }).Href, PickHref = At(day).Href,
    };

    /// <summary>The week, the day or the month of the page.</summary>
    public IComponent View()
    {
        if (Query.View == CalendarView.Day) return CalendarDayView.Of(this);
        var (from, days) = CalendarStep.Read(Query.View, Chosen);
        ReleaseDate[] dates = [.. Enumerable.Range(0, days).Select(i => Date(from.AddDays(i)))];
        var searched = Query.Search.Length > 0;     // a phone then begins at the top: the search stays in view and no hit lies above it
        return Query.View == CalendarView.Month ? new ReleaseMonthBoard(dates, Today, Chosen) { FromTop = searched } : new ReleaseHours(dates, Today, Chosen) { FromTop = searched };
    }
}

/// <summary>
/// The calendar of releases: a day, a week (the default) or a month (<c>?view=</c>); <c>?day=</c> is the chosen day, whose week or month is shown. One page is one of them, and the arrows are links to the one before and after; the days go on without an end as one scrolls (<see cref="CalendarDayView"/>). The medium is the place in the menu (<c>/calendar/anime</c>), as in the library.
/// The person's own titles (on the watchlist or requested), or with <c>?list=all</c> everything. A release has a time only where a source names one, shown in the person's zone; a card is one link to the title's page. The look is base's release calendar (<see cref="ReleaseHours"/>).
/// </summary>
public abstract class CalendarBase(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadCalendarV1 read, TextCatalog catalog) : Page
{
    private CalendarBoard _board = null!;

    protected async ValueTask LoadKind(PageContext c, LibraryKind? kind)
    {
        var query = CalendarQuery.Read(c, kind);
        if (await CalendarBoard.ReadAsync(c, query, bridge, authentication, read, catalog) is not { } board) return;
        _board = board;
        if (c.Query("view") is not null) query.Keep(c);
    }

    public override void Define(PageBody page)
    {
        var query = _board.Query;
        MediaPages.Head(page, "calendar.title", CalendarPage.Path, query.Kind, _board.Texts, k => (query with { Kind = k }).Href);

        // a phone opens the field with the search key of its top bar, so no row stands in the way
        page.Add(new FilterBar("calendar.search", query.Path, [])
        {
            SearchValue = query.Search, SearchPlaceholderKey = "calendar.search", SearchLabelKey = "calendar.search", Keep = query.Kept, PhoneOnAsk = true,
        });

        static string Key(CalendarView view) => "calendar.view." + view.ToString().ToLowerInvariant();
        CalendarView[] views = [CalendarView.Day, CalendarView.Week, CalendarView.Month];
        string Step(int by) => _board.At(CalendarStep.Move(query.View, _board.Chosen, by)).Href;
        NavLink[] segments = [.. views.Select(v => new NavLink((query with { View = v }).Href, Key(v), v == query.View))];
        page.Add(new CalendarBar((query with { Day = null }).Href, Step(-1), Step(1), _board.Title(false), _board.Title(true), null, Key(query.View))
        {
            Keys = true,
            For = query.View == CalendarView.Day ? CalendarDayView.Id : null,
            Segments = segments,
            Trailing = new CalendarToggle((query with { All = !query.All }).Href, "calendar.list.mine", Ic.HeartLine, !query.All),
        });
        // the message stands in place of the empty days: a phone scrolls to today and would pass it
        page.Add(_board.FoundNothing ? new EmptyState(Ic.Search, "calendar.none-found", actionHref: (query with { Search = "" }).Href, actionKey: "calendar.search-clear", actionIcon: Ic.X) { Compact = true } : _board.View());
    }
}

// the account, who it is and the releases of the shown days
[Page(Path, Base.Service.Permissions.Session), Budget(Calls = 3, Trips = 10)]
public sealed class CalendarPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadCalendarV1 read, TextCatalog catalog) : CalendarBase(bridge, authentication, read, catalog)
{
    public const string Path = "/calendar";

    public override ValueTask Load(PageContext c) => LoadKind(c, null);
}

/// <summary>The calendar of one medium, a place under "Calendar" in the menu.</summary>
[Page(CalendarPage.Path + "/{kind}", Base.Service.Permissions.Session), Budget(Calls = 3, Trips = 10)]
public sealed class CalendarKindPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadCalendarV1 read, TextCatalog catalog) : CalendarBase(bridge, authentication, read, catalog)
{
    public override ValueTask Load(PageContext c)
    {
        if (LibraryKind.TryRead(c.Route("kind"), out var kind)) return LoadKind(c, kind);
        c.Fail(Error.NotFound());
        return ValueTask.CompletedTask;
    }
}
