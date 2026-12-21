using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Calendar.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Calendar.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// Calendar (stage 2, user page "Meins"): the coming releases of one week, read-only. Two lists as tabs (<c>?list=</c>: the person's own titles, the default, or everything the service shows: also titles that are only in the library),
/// this week or next (<c>?week=1</c>), the week from Monday as a <see cref="WeekStrip"/> with a dot on each day with releases, <c>?day=</c> to choose a day (its week is shown; it keeps the list), and the releases of that day as a <see cref="DayList{TRow}"/>.
/// The data is <see cref="ReadCalendarV1"/> as the account the base admin maps to (<see cref="BaseSessionBridge"/>); "today" and the week are the person's own time zone. The data has days but no times of day, so no time is shown.
/// Open to every signed-in role: the page asks only for a session, the backend checks its own right (<c>profile.media.read</c>) for the mapped account, and a person without one gets "no account", as on the work page.
/// </summary>
// three trips with room: the mapped account, the calendar
[Page(Path, Base.Service.Permissions.Session), Budget(Trips = 3)]
public sealed class CalendarPage(BaseSessionBridge bridge, ReadCalendarV1 read) : Page
{
    public const string Path = "/calendar";

    private const string DayFormat = "yyyy-MM-dd";

    private DateOnly _today, _monday, _day;
    private int _week;
    private bool _all;
    private IReadOnlyList<CalendarEntryV1> _entries = [];

    /// <summary>The Monday of the week of <paramref name="day"/> (the week starts on Monday).</summary>
    public static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    /// <summary>The chosen day and its Monday from the query: a valid <c>day</c> (its week wins), else today (week 0) or the Monday of next week (<c>week=1</c>).</summary>
    public static (DateOnly Monday, DateOnly Day, int Week) Choose(DateOnly today, string? day, int? week)
    {
        if (day is not null && DateOnly.TryParseExact(day, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var chosen) && chosen.Year is >= 2000 and <= 2100)
        {
            var monday = MondayOf(chosen);
            return (monday, chosen, (monday.DayNumber - MondayOf(today).DayNumber) / 7 == 1 ? 1 : 0);
        }
        return week == 1 ? (MondayOf(today).AddDays(7), MondayOf(today).AddDays(7), 1) : (MondayOf(today), today, 0);
    }

    public override async ValueTask Load(PageContext c)
    {
        var services = c.Request.HttpContext.RequestServices;
        var zone = services.GetService<Zones>()?.For(c.Caller) ?? TimeZoneInfo.Utc;
        _today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime((services.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow(), zone).DateTime);
        (_monday, _day, _week) = Choose(_today, c.Query("day"), c.QueryInt("week"));
        _all = c.Query("list") == "all";
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _entries = [.. await read.ExecuteAsync<BaseDataList<CalendarEntryV1>>(new ReadCalendarParametersV1(_monday, 7), c.Ct)]; }
        catch (SecurityException) { /* the Library or Calendar module is off: nothing comes */ }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    // "Mine": titles on the person's watchlist or requested by them (the service also lists titles that are only in the library)
    private IEnumerable<CalendarEntryV1> Shown => _all ? _entries : _entries.Where(entry => entry.IsWatchlisted || entry.IsRequested);

    private static string Query(bool all, DateOnly? day, int week)
    {
        var parts = new List<string>();
        if (all) parts.Add("list=all");
        if (day is { } d) parts.Add("day=" + d.ToString(DayFormat, CultureInfo.InvariantCulture));
        else if (week == 1) parts.Add("week=1");
        return parts.Count == 0 ? Path : Path + "?" + string.Join('&', parts);
    }

    public override void Define(PageBody page)
    {
        page.Title("calendar.title");
        var shown = Shown.ToArray();
        // the tabs keep the chosen day only when the address named one: the week is then the same
        page.Add(new Tabs("calendar.lists",
            new NavLink(Query(false, null, _week), "calendar.list.mine", !_all),
            new NavLink(Query(true, null, _week), "calendar.list.all", _all)));
        page.Add(new Tabs("calendar.weeks", new NavLink(Query(_all, null, 0), "calendar.week.this", _week == 0), new NavLink(Query(_all, null, 1), "calendar.week.next", _week == 1)) { Small = true });
        page.Add(new WeekStrip("calendar.week_label", [.. Enumerable.Range(0, 7).Select(i => _monday.AddDays(i)).Select(day =>
            new StripDay(new DayHead(((int)day.DayOfWeek + 6) % 7 + 1, day.Day, day == _today), shown.Count(entry => entry.Day == day), day == _day, Query(_all, day, _week)))]));
        if (shown.Length == 0) { page.Add(new EmptyState(Ic.Calendar, "calendar.empty", "calendar.empty_text")); return; }
        page.Add(new DayList<CalendarEntryV1>([.. shown.Where(entry => entry.Day == _day)], entry => entry.Day, "calendar.list_label", static (ref Html h, CalendarEntryV1 e) => h.Text(e.Title))
        {
            Today = _today,
            Square = true,
            Lead = static (ref Html h, CalendarEntryV1 e) =>
                new Avatar(e.Title) { Square = true, Image = e.PosterUrl is { } url && url.StartsWith("/api/v1/covers/", StringComparison.Ordinal) ? url : null }.Write(ref h),
            Sub = static (ref Html h, CalendarEntryV1 e) => { var sub = SubOf(ref h, e); h.Text(sub); },
            Amount = static (ref Html h, CalendarEntryV1 e) => StateOf(e)?.Write(ref h),
            Link = static (ref Html h, CalendarEntryV1 e) => h.Set(Attr.Href, "/Details/" + e.WorkId.ToString(CultureInfo.InvariantCulture)),
            Empty = new EmptyState(Ic.Calendar, "calendar.empty_day") { Compact = true },
        });
    }

    // "Series · S1 · F2": the kind, then the unit when the release is one (an episode, a volume, a chapter, a track)
    private static string SubOf(ref Html h, CalendarEntryV1 e)
    {
        var parts = new List<string> { h.Plain(e.MediaTypeId switch
        {
            MediaType.Movie => "work.kind.movie", MediaType.Series => "work.kind.series", MediaType.Book => "work.kind.book", MediaType.Music => "work.kind.music", _ => "work.kind.game",
        }) };
        if (e is { WorkUnitTypeId: { } type, UnitNumber: { } number })
        {
            var n = number.ToString("0.###", CultureInfo.InvariantCulture);
            parts.Add(type switch
            {
                WorkUnitType.Episode when e.ParentUnitNumber is { } season => h.Plain("calendar.unit.episode_of").Replace("{0}", season.ToString("0.###", CultureInfo.InvariantCulture), StringComparison.Ordinal).Replace("{1}", n, StringComparison.Ordinal),
                WorkUnitType.Episode => h.Plain("calendar.unit.episode").Replace("{0}", n, StringComparison.Ordinal),
                WorkUnitType.Volume => h.Plain("calendar.unit.volume").Replace("{0}", n, StringComparison.Ordinal),
                WorkUnitType.Chapter => h.Plain("calendar.unit.chapter").Replace("{0}", n, StringComparison.Ordinal),
                WorkUnitType.Track => h.Plain("calendar.unit.track").Replace("{0}", n, StringComparison.Ordinal),
                _ => n,
            });
        }
        return string.Join(" · ", parts);
    }

    // the state the data has: already in the library, requested by the person, or on their watchlist
    private static Badge? StateOf(CalendarEntryV1 e) => e.IsAvailable ? Badge.Ok("calendar.state.library") : e.IsRequested ? Badge.Wait("calendar.state.requested") : e.IsWatchlisted ? Badge.Info("calendar.state.watchlist") : null;
}
