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
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Calendar.V1;
using Jularr.Backend.Service.User.Profile.V1;

namespace Jularr.Web.Pages;

/// <summary>The three views of the calendar; each as tiles and as a list (<see cref="CalendarQuery.Rows"/>).</summary>
public enum CalendarView { Week, Day, Month }

/// <summary>What the address of the calendar asks for: the view, a day in the stretch it shows (none: today), the medium (none: every one, as everywhere the place in the menu), whether it is a list, and whether titles that are not the person's own show too.
/// View, form and "only mine" are kept on this device (<see cref="Cookie"/>), so they stay when one changes the medium in the menu.</summary>
public sealed record CalendarQuery(CalendarView View, DateOnly? Day, LibraryKind? Kind, bool Rows, bool All)
{
    /// <summary>DRAFT: which of the three looks.</summary>
    public ReleaseLook Look { get; init; }

    /// <summary>How far the calendar goes from today, in days: a stretch beyond it has no neighbour.</summary>
    public const int Furthest = 730;

    private const string DayFormat = "yyyy-MM-dd", Cookie = "calendar", List = "list", Everything = "all";

    public static string Word(DateOnly day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);

    private static string Word(CalendarView view) => view.ToString().ToLowerInvariant();

    private static CalendarView? ViewOf(string? word) => word is { Length: > 0 } && char.IsAsciiLetter(word[0]) && Enum.TryParse<CalendarView>(word, true, out var view) && Enum.IsDefined(view) ? view : null;

    public static CalendarQuery Read(PageContext c, LibraryKind? kind)
    {
        var kept = (c.Request.Cookies[Cookie] ?? "").Split('.');
        return new(ViewOf(c.Query("view")) ?? ViewOf(kept[0]) ?? CalendarView.Week,
            DateOnly.TryParseExact(c.Query("day"), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null, kind,
            c.Query("form") is { } form ? form == List : kept.Contains(List), c.Query("list") is { } list ? list == Everything : kept.Contains(Everything))
        {
            Look = (ReleaseLook)(DraftOf(c)["cal"] - 'a'),
        };
    }

    public static DraftChoice DraftOf(PageContext c) => DraftChoice.Read(c, ("cal", "Kalender", 3));

    /// <summary>Notes the view, the form and "only mine" on this device: a choice of the look, nothing of the person.</summary>
    public void Keep(PageContext c) => c.Request.HttpContext.Response.Cookies.Append(Cookie, Word(View) + (Rows ? "." + List : "") + (All ? "." + Everything : ""),
        new Microsoft.AspNetCore.Http.CookieOptions { Path = "/", HttpOnly = true, SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Lax, Secure = c.Request.IsHttps, MaxAge = TimeSpan.FromDays(365), IsEssential = true });

    // every address says all three, because what is kept answers for the one it leaves out
    private string Pairs => "view=" + Word(View) + "&form=" + (Rows ? List : "tiles") + "&list=" + (All ? Everything : "mine") + (Day is { } day ? "&day=" + Word(day) : "");

    public string Path => Kind is null ? CalendarPage.Path : CalendarPage.Path + "/" + Kind.Key;
    public string Href => Path + "?" + Pairs;
    public string Part(bool before) => CalendarStretch.Route + "?" + Pairs + (Kind is null ? "" : "&kind=" + Kind.Key) + (Look == ReleaseLook.Stage ? "" : "&d_cal=" + (char)('a' + (int)Look)) + (before ? "&side=before" : "&side=after");

    /// <summary>The view of one day alone.</summary>
    public string DayHref(DateOnly day) => (this with { View = CalendarView.Day, Day = day }).Href;

    public bool Shows(MediaType type, MediaSubtype? subtype) => Kind is null || LibraryKind.Of(type, subtype) == Kind;
}

/// <summary>The first day of what a view shows around a day, and the steps from one to the next: a week from Monday, a month, a day.</summary>
public static class CalendarStep
{
    public static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    public static DateOnly First(CalendarView view, DateOnly day) => view switch { CalendarView.Month => new(day.Year, day.Month, 1), CalendarView.Day => day, _ => MondayOf(day) };

    public static DateOnly Move(CalendarView view, DateOnly first, int by) => view switch { CalendarView.Month => first.AddMonths(by), CalendarView.Day => first.AddDays(by), _ => first.AddDays(7 * by) };

    /// <summary>What one read of a view takes, from its first day on: its week or month; a day the rest of its week, so its neighbours are there when one goes on.</summary>
    public static int Days(CalendarView view, DateOnly first) => view == CalendarView.Month ? first.AddMonths(1).DayNumber - first.DayNumber : MondayOf(first).AddDays(7).DayNumber - first.DayNumber;
}

/// <summary>What comes out on one day of one title at one time: one unit, or several of the same season or volume line ("S2 · F1–8").</summary>
public sealed record CalendarRelease(CalendarEntryV1 First, CalendarEntryV1 Last, int Units)
{
    public static IReadOnlyList<CalendarRelease> Of(IEnumerable<CalendarEntryV1> entries) =>
        [.. entries.GroupBy(e => (e.WorkId, e.WorkUnitTypeId, e.ParentUnitNumber, e.ReleasedAt)).Select(g => { var all = g.OrderBy(e => e.UnitNumber).ToArray(); return new CalendarRelease(all[0], all[^1], all.Length); })];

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

/// <summary>One read of the calendar for a page or a part: the person's time zone, today and now in it, the person's languages and the releases of a stretch (of the days of one week in the view of a day). It is one call of the service.</summary>
public sealed class CalendarBoard
{
    private string? _first, _second;
    private ILookup<DateOnly, CalendarRelease> _releases = Array.Empty<CalendarRelease>().ToLookup(r => r.First.Day);

    // the pictures a person sees when the page opens: the first two of every day of a week, those of the day itself
    private const int FirstSeen = 2;

    private CalendarBoard(CalendarQuery query, TextSet texts, TimeZoneInfo zone, DateTimeOffset now)
    {
        (Query, Texts, Zone, Now) = (query, texts, zone, now.UtcDateTime);
        Today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        Start = CalendarStep.First(query.View, query.Day ?? Today);
        End = Start.AddDays(CalendarStep.Days(query.View, Start));
    }

    public CalendarQuery Query { get; }
    public TextSet Texts { get; }
    public TimeZoneInfo Zone { get; }
    public DateTime Now { get; }
    public DateOnly Today { get; }

    /// <summary>The first day that is shown.</summary>
    public DateOnly Start { get; private set; }

    /// <summary>The day after the last one that was read.</summary>
    public DateOnly End { get; private set; }

    /// <summary>Reads what <paramref name="query"/> asks for; <paramref name="by"/> is what stands beside it (a part): -1 before, 1 after. Null when the request was refused (the context says why).</summary>
    public static async Task<CalendarBoard?> ReadAsync(PageContext c, CalendarQuery query, BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadCalendarV1 read, TextCatalog catalog, int by = 0)
    {
        var services = c.Request.HttpContext.RequestServices;
        var zone = services.GetService<Zones>()?.For(c.Caller) ?? TimeZoneInfo.Utc;
        var board = new CalendarBoard(query, catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage), zone, (services.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow());
        if (Math.Abs(board.Start.DayNumber - board.Today.DayNumber) > CalendarQuery.Furthest + 100) { c.Fail(Error.NotFound()); return null; }
        if (by != 0) board.MoveBeside(by);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return null; }
        try
        {
            var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            if (who.ProfileId is not { } id) { c.Fail(Error.Forbidden("no_account")); return null; }
            // the two reads need nothing of each other, so the page waits for the slower one only
            await Task.WhenAll(ReadLanguagesAsync(), ReadReleasesAsync());

            async Task ReadLanguagesAsync()
            {
                try { var profile = await readProfile.ExecuteAsync<ReadProfileResultV1>(new ReadProfileParametersV1(id), c.Ct); (board._first, board._second) = (profile.FirstContentLanguage, profile.SecondContentLanguage); }
                catch (SecurityException) { /* no right to the profile: no language flags */ }
            }

            async Task ReadReleasesAsync()
            {
                // the database knows zones by their IANA names; a system that names them otherwise is asked for the other name
                var name = zone.HasIanaId ? zone.Id : TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : "UTC";
                // the view of a day also counts the days of its week for the strip above it
                var from = query.View == CalendarView.Day ? CalendarStep.MondayOf(board.Start) : board.Start;
                try
                {
                    var entries = await read.ExecuteAsync<BaseDataList<CalendarEntryV1>>(new ReadCalendarParametersV1(from, board.End.DayNumber - from.DayNumber, name), c.Ct);
                    board._releases = CalendarRelease.Of(entries.Where(e => (query.All || e.IsWatchlisted || e.IsRequested) && query.Shows(e.MediaTypeId, e.MediaSubtypeId))).ToLookup(r => r.First.Day);
                }
                catch (SecurityException) { /* the Library or Calendar module is off: nothing comes */ }
            }

            return board;
        }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); return null; }
    }

    // before a day come the days of its week that the page left out, else the week before; after it the next week
    private void MoveBeside(int by)
    {
        if (Query.View != CalendarView.Day) { Start = CalendarStep.Move(Query.View, Start, by); End = Start.AddDays(CalendarStep.Days(Query.View, Start)); return; }
        var monday = CalendarStep.MondayOf(Start);
        (Start, End) = by > 0 ? (monday.AddDays(7), monday.AddDays(14)) : Start == monday ? (monday.AddDays(-7), monday) : (monday, Start);
    }

    // ---- the words of a stretch ----

    private string Word(string key) => MediaCards.Plain(Texts, key);
    private string Month(int month, bool brief) => Word((brief ? "period.m" : "day.mon.") + month.ToString(CultureInfo.InvariantCulture));
    private static string Year(DateOnly day) => " " + day.Year.ToString(CultureInfo.InvariantCulture);

    /// <summary>The name of the stretch from <paramref name="first"/>: "21.–27. Dezember 2026 · KW 52", "Dezember 2026", "Mittwoch, 23. Dezember 2026"; brief for a phone.</summary>
    public string Range(DateOnly first, bool brief)
    {
        if (Query.View == CalendarView.Month) return Month(first.Month, brief) + Year(first);
        if (Query.View == CalendarView.Day)
        {
            var weekday = Word(brief ? "fmt.weekday." + (((int)first.DayOfWeek + 6) % 7 + 1).ToString(CultureInfo.InvariantCulture) : "day.wd." + ((int)first.DayOfWeek).ToString(CultureInfo.InvariantCulture));
            return MediaCards.Fill(Texts, "calendar.day_title", weekday, first.Day, Month(first.Month, brief)) + (brief ? "" : Year(first));
        }
        var last = first.AddDays(6);
        var days = first.Month == last.Month ? MediaCards.Fill(Texts, "calendar.range.month", first.Day, last.Day, Month(last.Month, brief)) : MediaCards.Fill(Texts, "calendar.range.months", first.Day, Month(first.Month, brief), last.Day, Month(last.Month, brief));
        return brief ? days : days + Year(last) + " · " + MediaCards.Fill(Texts, "calendar.week_no", ISOWeek.GetWeekOfYear(first));
    }

    /// <summary>The address of the stretch from <paramref name="first"/>; the one with today names no day.</summary>
    public CalendarQuery At(DateOnly first) => Query with { Day = first == CalendarStep.First(Query.View, Today) ? null : first };

    private Stretch StretchOf(DateOnly first) => new(CalendarQuery.Word(first), Range(first, false), Range(first, true), At(first).Href) { Today = first == CalendarStep.First(Query.View, Today) ? CalendarQuery.Word(Today) : null };

    /// <summary>The address of the part with what stands on one side; null where the calendar ends.</summary>
    public string? Beside(bool before) =>
        Math.Abs((before ? Start.AddDays(-1) : End).DayNumber - Today.DayNumber) > CalendarQuery.Furthest ? null : (Query with { Day = before ? Start : End.AddDays(-1) }).Part(before);

    // ---- the releases ----

    // by the time; what has none stands after them
    private IEnumerable<CalendarRelease> On(DateOnly day) => _releases[day].OrderBy(r => r.First.ReleasedAt is null).ThenBy(r => r.First.ReleasedAt).ThenBy(r => r.First.Title, StringComparer.CurrentCulture);

    // the large one of a day comes first: what can be watched or read now, then what has a time, then the others; those after it stay in the order of the time
    private IEnumerable<CalendarRelease> TopFirst(DateOnly day)
    {
        var all = On(day).ToArray();
        return all.OrderBy(r => r.First.MediaAssetId is null).ThenBy(r => r.First.ReleasedAt is null).Take(1) is var top && all.Length > 0 ? top.Concat(all.Except(top)) : [];
    }

    private string? Clock(DateTime? at) => at is { } utc ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone).ToString("HH:mm", CultureInfo.InvariantCulture) : null;

    private static string Id(CalendarEntryV1 e) => "c-" + e.Day.DayNumber.ToString(CultureInfo.InvariantCulture) + "-" + e.WorkId.ToString(CultureInfo.InvariantCulture)
        + (e.UnitNumber is { } unit ? "-" + ((int)(e.ParentUnitNumber ?? 0)).ToString(CultureInfo.InvariantCulture) + "-" + ((int)unit).ToString(CultureInfo.InvariantCulture) : "");

    private static bool Reads(CalendarEntryV1 e) => e.MediaAssetTypeId is MediaAssetType.Ebook or MediaAssetType.Comic;
    private static string File(long asset, bool reads) => (reads ? "/Read/" : "/Player/") + asset.ToString(CultureInfo.InvariantCulture);

    // whether the title can be requested, and whether that is one post: a game is requested for one of its platforms, which is chosen on its details
    private static (bool Asks, bool Posts) Asks(CalendarEntryV1 e, MediaAvailability state)
    {
        var asks = state is MediaAvailability.Upcoming or MediaAvailability.Missing && !e.IsMonitored;
        return (asks, asks && e.MediaTypeId != MediaType.Game);
    }

    // with "only mine" every title is a favourite or asked for, so a heart on each would only repeat it
    private MediaHeart? Heart(CalendarEntryV1 e, string back) => Query.All ? FavoriteHearts.Of(e.WorkId, e.IsWatchlisted, back) : null;

    private LanguageFlag[] Flags(CalendarEntryV1 e) => MediaCards.Languages(e.AudioLanguages, e.SubtitleLanguages, _first, _second);

    /// <summary>The card of a release as in the library: the cover plays or reads what is here and requests what is missing, the title leads to the details; its time is the chip on the cover. <paramref name="mini"/> is the small form, the cover beside the words.</summary>
    private ReleaseSlot Card(CalendarRelease release, string back, bool mini, bool seen)
    {
        var e = release.First;
        var state = release.State(Today, Now);
        var reads = Reads(e);
        var details = MediaCards.DetailsHref(e.WorkId);
        var (asks, posts) = Asks(e, state);
        var time = Clock(e.ReleasedAt);
        return new(new MediaCard(e.Title, details)
        {
            Id = Id(e), Mini = mini, Load = seen ? MediaLoad.Eager : null, Image = MediaCards.Image(e.PosterUrl, mini ? 250 : MediaCards.PosterWidth), Sources = mini ? [] : MediaCards.Sources(e.PosterUrl, MediaCards.PosterWidth),
            Kind = MediaCards.KindWord(Texts, e.MediaTypeId, e.MediaSubtypeId), KindIcon = MediaCards.KindIcon(e.MediaTypeId, e.MediaSubtypeId), KindAsIcon = true,
            When = mini ? time : null, Year = release.Unit(Texts), Languages = mini ? null : Flags(e), Availability = state,
            CoverHref = e.MediaAssetId is { } file ? File(file, reads) : asks && !posts ? details : null, OverlayIcon = reads ? Ic.Book : "play",
            CoverPost = posts ? new MediaPost(TitleRequest.Door(e.WorkId), TitleRequest.Fields(back)) : null, CoverKey = asks ? "media.cover.request" : "media.cover.play",
            Heart = mini ? null : Heart(e, back),
        }, mini ? null : time);
    }

    /// <summary>The release as a row of the library's list view with its time before the facts; <paramref name="flags"/> also has the languages (a day alone, which has the room).</summary>
    private ReleaseSlot Row(CalendarRelease release, string back, bool seen, bool flags = false)
    {
        var e = release.First;
        var state = release.State(Today, Now);
        var reads = Reads(e);
        var (asks, posts) = Asks(e, state);
        return new(new MediaItem(e.Title, MediaCards.DetailsHref(e.WorkId))
        {
            Id = Id(e), Load = seen ? MediaLoad.Eager : null, Image = MediaCards.Image(e.PosterUrl, 250), When = Clock(e.ReleasedAt), Kind = MediaCards.KindWord(Texts, e.MediaTypeId, e.MediaSubtypeId), KindIcon = MediaCards.KindIcon(e.MediaTypeId, e.MediaSubtypeId), KindAsIcon = true,
            Year = release.Unit(Texts), Availability = state, Languages = flags ? Flags(e) : null,
            Primary = e.MediaAssetId is { } file ? new LinkButton(File(file, reads), reads ? "card.action.read" : "card.action.play", ButtonKind.Primary) { IconName = reads ? Ic.Book : "play" }
                : asks && !posts ? new LinkButton(MediaCards.DetailsHref(e.WorkId), "card.action.request", ButtonKind.Primary) { IconName = Ic.Plus } : null,
            PrimaryPost = e.MediaAssetId is null && posts ? new MediaPost(TitleRequest.Door(e.WorkId), TitleRequest.Fields(back)) : null, PrimaryPostKey = posts ? "card.action.request" : null, PrimaryPostIcon = posts ? Ic.Plus : null,
            Heart = Heart(e, back),
        });
    }

    /// <summary>The release as a small banner, the first of a day alone in the look "stage".</summary>
    private ReleaseSlot Banner(CalendarRelease release, string back, bool seen)
    {
        var e = release.First;
        var state = release.State(Today, Now);
        var reads = Reads(e);
        var (asks, posts) = Asks(e, state);
        // a cover kept as the wide picture is none: it would show a strip of itself
        var wide = e.BackdropUrl is { } picture && picture != e.PosterUrl && !picture.Contains("/poster", StringComparison.Ordinal) ? picture : null;
        return new(new ReleaseTile(new ReleaseItem(e.Title, MediaCards.DetailsHref(e.WorkId))
        {
            Id = Id(e), Load = seen ? MediaLoad.Eager : MediaLoad.Lazy, Kind = MediaCards.KindWord(Texts, e.MediaTypeId, e.MediaSubtypeId), KindIcon = MediaCards.KindIcon(e.MediaTypeId, e.MediaSubtypeId),
            Cover = MediaCards.Image(e.PosterUrl, 250), CoverSources = MediaCards.Sources(e.PosterUrl, MediaCards.PosterWidth), Backdrop = MediaCards.Image(wide, MediaCards.BannerWidth), BackdropSources = MediaCards.Sources(wide, MediaCards.BannerWidth),
            Unit = release.Unit(Texts), Time = Clock(e.ReleasedAt), Availability = state, Languages = Flags(e),
            Primary = e.MediaAssetId is { } file ? new LinkButton(File(file, reads), reads ? "card.action.read" : "card.action.play", ButtonKind.Primary) { IconName = reads ? Ic.Book : "play" }
                : asks && !posts ? new LinkButton(MediaCards.DetailsHref(e.WorkId), "card.action.request", ButtonKind.Primary) { IconName = Ic.Plus } : null,
            PrimaryPost = e.MediaAssetId is null && posts ? new PostButton(TitleRequest.Door(e.WorkId), "card.action.request") { Kind = ButtonKind.Primary, Mini = false, IconName = Ic.Plus, Fields = TitleRequest.Fields(back) } : null,
            Heart = Heart(e, back),
        }));
    }

    private IEnumerable<DateOnly> Days => Enumerable.Range(0, End.DayNumber - Start.DayNumber).Select(i => Start.AddDays(i));

    private IComponent Week()
    {
        var back = At(Start).Href;
        return new ReleaseBoard(StretchOf(Start), Today, [.. Days.Select(day => new ReleaseBoardDay(day, Query.DayHref(day), Query.Rows ? [.. On(day).Select((r, i) => Row(r, back, i < FirstSeen))]
            : Query.Look switch
            {
                ReleaseLook.Stage => [.. TopFirst(day).Select((r, i) => Card(r, back, mini: i > 0, i < FirstSeen))],
                ReleaseLook.Board => [.. On(day).Select((r, i) => Card(r, back, mini: true, i < FirstSeen))],
                _ => (IReadOnlyList<ReleaseSlot>)[.. On(day).Select((r, i) => Card(r, back, mini: false, i < FirstSeen))],
            }))]) { NoneKey = "calendar.empty_day" };
    }

    private ReleaseDayBoard Day(DateOnly day)
    {
        var back = At(day).Href;
        var seen = day == Start;
        ReleaseHour[]? hours = null;
        IReadOnlyList<ReleaseSlot> slots;
        if (Query.Look == ReleaseLook.Board)
        {
            hours = [.. On(day).GroupBy(r => Clock(r.First.ReleasedAt)).Select(g => new ReleaseHour(g.Key, [.. g.Select(r => Query.Rows ? Row(r, back, seen, flags: true) : Card(r, back, mini: true, seen))]))];
            slots = [.. hours.SelectMany(h => h.Slots)];
        }
        else if (Query.Rows) slots = [.. On(day).Select(r => Row(r, back, seen, flags: true))];
        else if (Query.Look == ReleaseLook.Stage) slots = [.. TopFirst(day).Select((r, i) => i == 0 ? Banner(r, back, seen) : Card(r, back, mini: false, seen))];
        else slots = [.. On(day).Select(r => Card(r, back, mini: false, seen))];
        return new ReleaseDayBoard(StretchOf(day), Today, new ReleaseBoardDay(day, Query.DayHref(day), slots)) { NoneKey = "calendar.empty_day", Hours = hours };
    }

    private ReleaseMonth Month() => new(StretchOf(Start), Start, Today, [.. Days.Where(day => _releases[day].Any()).Select(day => new ReleaseMonthDay(day, Query.DayHref(day), [.. (Query.Look == ReleaseLook.Stage ? TopFirst(day) : On(day)).Select(Cover)]))], Query.Look, Query.Rows)
        { NoneKey = "calendar.empty.month" };

    private ReleaseCover Cover(CalendarRelease r) => new(r.First.Title, MediaCards.DetailsHref(r.First.WorkId), MediaCards.Image(r.First.PosterUrl, 250), MediaCards.KindIcon(r.First.MediaTypeId, r.First.MediaSubtypeId), r.State(Today, Now), Clock(r.First.ReleasedAt), r.Unit(Texts));

    /// <summary>The days of the week above the view of a day: a press goes to that day; null for a part that brings days of a week whose strip is there already. Only the page has a chosen day (<paramref name="chosen"/>): in a week that comes in later none is, until one goes there.</summary>
    public WeekStrip? Strip(bool chosen)
    {
        if (Query.View != CalendarView.Day) return null;
        var monday = CalendarStep.MondayOf(Start);
        return new("calendar.week_label", [.. Enumerable.Range(0, 7).Select(i => monday.AddDays(i)).Select(day =>
            new StripDay(new DayHead(((int)day.DayOfWeek + 6) % 7 + 1, day.Day, day == Today), _releases[day].Count(), chosen && day == Start, Query.DayHref(day) + "#" + ReleaseWeek.DayId(day)))]) { DueKey = "calendar.releases", Numbers = true };
    }

    /// <summary>The stretch, or the days of the view of a day, as the page and the part write them.</summary>
    public IComponent[] Items() => Query.View switch { CalendarView.Month => [Month()], CalendarView.Day => [.. Days.Select(Day)], _ => [Week()] };
}

/// <summary>
/// The calendar of releases: a day, a week (the default) or a month (<c>?view=</c>), each as tiles or as a list (<c>?form=</c>); <c>?day=</c> is a day of what it shows. The medium is the place in the menu (<c>/calendar/anime</c>), as in the library. The person's own titles (on the watchlist or requested), or with
/// <c>?list=all</c> everything. Every view goes on without an end in both directions (base's <see cref="Endless"/> with <see cref="CalendarStretch"/>): the week sideways, also with the mouse wheel; days and months down. What a day of a week or a month has no room for stands behind "+n more", which opens the view of that day.
/// A release has a time only where a source names one, shown in the person's zone. A cover plays or reads what is here and requests what is missing (<see cref="TitleRequest"/>), the title leads to the details; hearts (<see cref="FavoriteHearts"/>) stand only where not every title is the person's own.
/// DRAFT: the looks a, b and c (<see cref="DraftChoice"/>, <c>?d_cal=</c>); one of them stays.
/// </summary>
public abstract class CalendarBase(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadCalendarV1 read, TextCatalog catalog) : Page
{
    private const string ViewId = "calendar";

    private CalendarBoard _board = null!;
    private DraftChoice _draft = null!;

    protected async ValueTask LoadKind(PageContext c, LibraryKind? kind)
    {
        var query = CalendarQuery.Read(c, kind);
        _draft = CalendarQuery.DraftOf(c);
        if (await CalendarBoard.ReadAsync(c, query, bridge, authentication, readProfile, read, catalog) is not { } board) return;
        _board = board;
        if (c.Query("view") is not null) query.Keep(c);
    }

    public override void Define(PageBody page)
    {
        var query = _board.Query;
        page.Title("calendar.title").Add(_draft.Panel());
        if (query.All) page.Add(FavoriteHearts.Script);
        page.Place(LibraryKind.PlaceOf(CalendarPage.Path, query.Kind));
        // a phone says in its top bar where one is and which medium, and changes it there
        var title = MediaCards.Plain(_board.Texts, "calendar.title");
        page.TopBarSlot(new MediaSwitch(query.Kind is { } kind ? title + " · " + MediaCards.Plain(_board.Texts, kind.TextKey) : title,
            [MenuItem.Link("mylibrary.all", (query with { Kind = null }).Href, Ic.Grid, current: query.Kind is null), .. LibraryKind.Shown.Select(k => MenuItem.Link(k.TextKey, (query with { Kind = k }).Href, MediaCards.KindIcon(k.Type, k.Subtype), current: query.Kind == k))]));

        var start = _board.Start;
        string Key(CalendarView view) => "calendar.view." + view.ToString().ToLowerInvariant();
        CalendarView[] views = [CalendarView.Day, CalendarView.Week, CalendarView.Month];
        var mine = (query with { All = !query.All }).Href;
        page.Add(new CalendarBar((query with { Day = null }).Href, _board.At(CalendarStep.Move(query.View, start, -1)).Href, _board.At(CalendarStep.Move(query.View, start, 1)).Href, _board.Range(start, false), _board.Range(start, true), null, Key(query.View),
            [.. views.Select(v => MenuItem.Link(Key(v), (query with { View = v }).Href, current: v == query.View)), MenuItem.Separator(), MenuItem.Link("calendar.list.mine", mine, "heart", current: !query.All)])
        {
            For = ViewId, PhoneSwipes = true,
            Segments = [.. views.Select(v => new NavLink((query with { View = v }).Href, Key(v), v == query.View))],
            Forms = [new NavLink((query with { Rows = false }).Href, "media.view.tiles", !query.Rows, Ic.Grid), new NavLink((query with { Rows = true }).Href, "media.view.list", query.Rows, Ic.List)],
            Trailing = new ToggleChip(mine, "calendar.list.mine", !query.All) { IconName = "heart" },
        });
        var week = query.View == CalendarView.Week;
        page.Add(new Endless(ViewId, Key(query.View), _board.Items())
        {
            Sideways = week, WheelSideways = week, PhoneSideways = query.View == CalendarView.Day, Class = ReleaseBoard.Class(query.Look, query.Rows, query.View.ToString().ToLowerInvariant()),
            Strip = _board.Strip(chosen: true), Before = _board.Beside(true), After = _board.Beside(false),
        });
    }
}

// the account, who it is, its profile (the languages) and the releases of the stretch
[Page(Path, Base.Service.Permissions.Session), Budget(Calls = 4, Trips = 12)]
public sealed class CalendarPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadCalendarV1 read, TextCatalog catalog) : CalendarBase(bridge, authentication, readProfile, read, catalog)
{
    public const string Path = "/calendar";

    public override ValueTask Load(PageContext c) => LoadKind(c, null);
}

/// <summary>The calendar of one medium, a place under "Calendar" in the menu.</summary>
[Page(CalendarPage.Path + "/{kind}", Base.Service.Permissions.Session), Budget(Calls = 4, Trips = 12)]
public sealed class CalendarKindPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadCalendarV1 read, TextCatalog catalog) : CalendarBase(bridge, authentication, readProfile, read, catalog)
{
    public override ValueTask Load(PageContext c)
    {
        if (LibraryKind.TryRead(c.Route("kind"), out var kind)) return LoadKind(c, kind);
        c.Fail(Error.NotFound());
        return ValueTask.CompletedTask;
    }
}

/// <summary>What stands before or after a day (<c>?side=before</c> or <c>after</c>), for the endless scrolling of the calendar: the next week or month; in the view of a day the days before it in its week, then whole weeks.</summary>
[Part(Route, Base.Service.Permissions.Session), Budget(Calls = 4, Trips = 12)]
public sealed class CalendarStretch(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadCalendarV1 read, TextCatalog catalog) : Part
{
    public const string Route = "/calendar-stretch";

    private CalendarBoard _board = null!;
    private bool _before;

    public override async ValueTask Load(PageContext c)
    {
        _before = c.Query("side") == "before";
        if (await CalendarBoard.ReadAsync(c, CalendarQuery.Read(c, LibraryKind.All.FirstOrDefault(k => k.Key == c.Query("kind"))), bridge, authentication, readProfile, read, catalog, _before ? -1 : 1) is { } board) _board = board;
    }

    // the days of a week come with its strip, but the rest of a week that is there already does not
    public override IComponent Define() => new EndlessMore(_board.Items())
    {
        Strip = _before && _board.End.DayOfWeek != DayOfWeek.Monday ? null : _board.Strip(chosen: false), Before = _before ? _board.Beside(true) : null, After = _before ? null : _board.Beside(false),
    };
}
