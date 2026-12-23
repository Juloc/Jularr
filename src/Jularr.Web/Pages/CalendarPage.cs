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

public enum CalendarView { Week, Month, Season, List }

/// <summary>Drafts to choose from (the owner looks at them side by side): A coloured plates on an hour axis like the Calendar app, B trays with the library's cards, C a programme of wide tiles. One of them stays.</summary>
public enum CalendarLook { A, B, C }

/// <summary>What the address of the calendar asks for: the view, a day in the stretch it shows (none: today), the media (none: all) and whether titles that are not the person's own show too.</summary>
public sealed record CalendarQuery(CalendarView View, DateOnly? Day, IReadOnlyList<LibraryKind> Kinds, bool All)
{
    public CalendarLook Look { get; init; }

    /// <summary>How far the calendar goes from today, in days: a stretch beyond it has no neighbour.</summary>
    public const int Furthest = 730;

    private const string DayFormat = "yyyy-MM-dd";

    public static string Word(DateOnly day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);

    public static CalendarQuery Read(PageContext c)
    {
        var named = (c.Query("kind") ?? "").Split(',');
        return new(Enum.TryParse<CalendarView>(c.Query("view"), true, out var view) && Enum.IsDefined(view) ? view : CalendarView.Week,
            DateOnly.TryParseExact(c.Query("day"), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null, [.. LibraryKind.All.Where(k => named.Contains(k.Key))], c.Query("list") == "all")
        {
            Look = Enum.TryParse<CalendarLook>(c.Query("look"), true, out var look) && Enum.IsDefined(look) ? look : CalendarLook.A,
        };
    }

    private string Pairs
    {
        get
        {
            var pairs = new List<string>(5);
            if (Look != CalendarLook.A) pairs.Add("look=" + Look.ToString().ToLowerInvariant());
            if (View != CalendarView.Week) pairs.Add("view=" + View.ToString().ToLowerInvariant());
            if (Day is { } day) pairs.Add("day=" + Word(day));
            if (Kinds.Count > 0) pairs.Add("kind=" + string.Join(',', Kinds.Select(k => k.Key)));
            if (All) pairs.Add("list=all");
            return string.Join('&', pairs);
        }
    }

    private static string Address(string path, string pairs) => pairs.Length == 0 ? path : path + "?" + pairs;

    public string Href => Address(CalendarPage.Path, Pairs);
    public string DayHref => Address(CalendarDayPage.Path, Pairs);
    public string Part(bool before) => CalendarStretch.Route + "?" + Pairs + (before ? "&side=before" : "&side=after");

    /// <summary>The address with one medium added or taken away.</summary>
    public CalendarQuery Flip(LibraryKind kind) => this with { Kinds = Kinds.Contains(kind) ? [.. Kinds.Where(k => k != kind)] : [.. LibraryKind.All.Where(k => k == kind || Kinds.Contains(k))] };

    public bool Shows(MediaType type, MediaSubtype? subtype) => Kinds.Count == 0 || Kinds.Any(k => k.Subtype is { } only ? subtype == only : subtype is null && type == k.Type);
}

/// <summary>The first day of what a view shows around a day, and the steps from one to the next: a week from Monday, a month, a season of the year (winter January to March, spring, summer, autumn, as anime seasons are counted).</summary>
public static class CalendarStep
{
    public static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    public static DateOnly First(CalendarView view, DateOnly day) => view switch
    {
        CalendarView.Month => new(day.Year, day.Month, 1),
        CalendarView.Season => new(day.Year, (day.Month - 1) / 3 * 3 + 1, 1),
        _ => MondayOf(day),
    };

    public static DateOnly Move(CalendarView view, DateOnly first, int by) => view switch { CalendarView.Month => first.AddMonths(by), CalendarView.Season => first.AddMonths(3 * by), _ => first.AddDays(7 * by) };

    public static int Days(CalendarView view, DateOnly first) => Move(view, first, 1).DayNumber - first.DayNumber;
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

/// <summary>One read of the calendar for a page or a part: the person's time zone, today and now in it, the person's languages and the releases of a stretch or the titles of a season. Every stretch is one call of the service for its days.</summary>
public sealed class CalendarBoard
{
    private string? _first, _second;
    private IReadOnlyList<CalendarEntryV1> _entries = [];
    private IReadOnlyList<CalendarSeasonTitleV1> _season = [];

    private CalendarBoard(CalendarQuery query, TextSet texts, TimeZoneInfo zone, DateTimeOffset now)
    {
        (Query, Texts, Zone, Now) = (query, texts, zone, now.UtcDateTime);
        Local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        Start = CalendarStep.First(query.View, query.Day ?? Today);
    }

    public CalendarQuery Query { get; }
    public TextSet Texts { get; }
    public TimeZoneInfo Zone { get; }
    public DateTime Now { get; }
    public DateTime Local { get; }
    public DateOnly Today => DateOnly.FromDateTime(Local);

    /// <summary>The first day of the stretch that is shown.</summary>
    public DateOnly Start { get; private set; }

    /// <summary>Reads what <paramref name="query"/> asks for; <paramref name="by"/> is the stretch beside it (a part), <paramref name="day"/> one day alone. Null when the request was refused (the context says why).</summary>
    public static async Task<CalendarBoard?> ReadAsync(PageContext c, CalendarQuery query, BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadCalendarV1 read, ReadCalendarSeasonV1? readSeason, TextCatalog catalog, int by = 0, bool day = false)
    {
        var services = c.Request.HttpContext.RequestServices;
        var zone = services.GetService<Zones>()?.For(c.Caller) ?? TimeZoneInfo.Utc;
        var board = new CalendarBoard(query, catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage), zone, (services.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow());
        if (Math.Abs(board.Start.DayNumber - board.Today.DayNumber) > CalendarQuery.Furthest + 100) { c.Fail(Error.NotFound()); return null; }
        board.Start = day ? query.Day ?? board.Today : CalendarStep.Move(query.View, board.Start, by);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return null; }
        try
        {
            var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            if (who.ProfileId is not { } id) { c.Fail(Error.Forbidden("no_account")); return null; }
            try { var profile = await readProfile.ExecuteAsync<ReadProfileResultV1>(new ReadProfileParametersV1(id), c.Ct); (board._first, board._second) = (profile.FirstContentLanguage, profile.SecondContentLanguage); }
            catch (SecurityException) { /* no right to the profile: no language flags */ }
            // the database knows zones by their IANA names; a system that names them otherwise is asked for the other name
            var name = zone.HasIanaId ? zone.Id : TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : "UTC";
            try
            {
                if (query.View == CalendarView.Season && !day)
                    board._season = [.. await readSeason!.ExecuteAsync<BaseDataList<CalendarSeasonTitleV1>>(new ReadCalendarSeasonParametersV1(board.Start, CalendarStep.Days(query.View, board.Start), query.All, name), c.Ct)];
                else
                    board._entries = [.. await read.ExecuteAsync<BaseDataList<CalendarEntryV1>>(new ReadCalendarParametersV1(board.Start, day ? 1 : CalendarStep.Days(query.View, board.Start), name), c.Ct)];
            }
            catch (SecurityException) { /* the Library or Calendar module is off: nothing comes */ }
            return board;
        }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); return null; }
    }

    // ---- the words of a stretch ----

    private string Word(string key) => MediaCards.Plain(Texts, key);
    private string Month(int month, bool brief) => Word((brief ? "period.m" : "day.mon.") + month.ToString(CultureInfo.InvariantCulture));
    public string DayName(DateOnly day) => MediaCards.Fill(Texts, "calendar.day_title", Word("day.wd." + ((int)day.DayOfWeek).ToString(CultureInfo.InvariantCulture)), day.Day, Month(day.Month, false));

    public string Range(DateOnly first, bool brief)
    {
        switch (Query.View)
        {
            case CalendarView.Month: return Month(first.Month, brief) + " " + first.Year.ToString(CultureInfo.InvariantCulture);
            case CalendarView.Season: return Word("calendar.season." + ((first.Month - 1) / 3).ToString(CultureInfo.InvariantCulture)) + " " + first.Year.ToString(CultureInfo.InvariantCulture);
        }
        var last = first.AddDays(6);
        var days = first.Month == last.Month ? MediaCards.Fill(Texts, "calendar.range.month", first.Day, last.Day, Month(last.Month, brief)) : MediaCards.Fill(Texts, "calendar.range.months", first.Day, Month(first.Month, brief), last.Day, Month(last.Month, brief));
        return brief ? days : days + " " + last.Year.ToString(CultureInfo.InvariantCulture) + " · " + MediaCards.Fill(Texts, "calendar.week_no", ISOWeek.GetWeekOfYear(first));
    }

    /// <summary>The address of the stretch from <paramref name="first"/>; the one with today is the plain address.</summary>
    public CalendarQuery At(DateOnly first) => Query with { Day = first == CalendarStep.First(Query.View, Today) ? null : first };

    public Stretch Stretch => new(CalendarQuery.Word(Start), Range(Start, false), Range(Start, true), At(Start).Href) { Today = Start == CalendarStep.First(Query.View, Today) ? CalendarQuery.Word(Today) : null };

    /// <summary>The address of the part with the stretch on one side of this one; null where the calendar ends.</summary>
    public string? Beside(bool before) => Math.Abs(CalendarStep.Move(Query.View, Start, before ? -1 : 1).DayNumber - Today.DayNumber) > CalendarQuery.Furthest ? null : (Query with { Day = Start }).Part(before);

    // ---- the releases ----

    private IEnumerable<CalendarEntryV1> Shown => _entries.Where(e => (Query.All || e.IsWatchlisted || e.IsRequested) && Query.Shows(e.MediaTypeId, e.MediaSubtypeId));

    private IReadOnlyList<CalendarRelease> On(DateOnly day) => CalendarRelease.Of(Shown.Where(e => e.Day == day));

    private string? Clock(DateTime? at) => at is { } utc ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone).ToString("HH:mm", CultureInfo.InvariantCulture) : null;

    private int? Minute(DateTime? at) => at is { } utc && TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone) is var local ? local.Hour * 60 + local.Minute : null;

    private static string Id(CalendarEntryV1 e) => "c-" + e.Day.DayNumber.ToString(CultureInfo.InvariantCulture) + "-" + e.WorkId.ToString(CultureInfo.InvariantCulture)
        + (e.UnitNumber is { } unit ? "-" + ((int)(e.ParentUnitNumber ?? 0)).ToString(CultureInfo.InvariantCulture) + "-" + ((int)unit).ToString(CultureInfo.InvariantCulture) : "");

    /// <summary>The card of a release as in the library: the cover plays or reads what is here and requests what is missing, the title leads to the details. <paramref name="slim"/> is the compact form of the list and of a day, with its keys always there (<see cref="MediaCard.Corners"/>).
    /// <paramref name="back"/> is the page its forms lead back to.</summary>
    private MediaCard Card(CalendarRelease release, string back, bool slim = true)
    {
        var e = release.First;
        var state = release.State(Today, Now);
        var reads = Reads(e);
        var details = MediaCards.DetailsHref(e.WorkId);
        var (asks, posts) = Asks(e, state);
        return new MediaCard(e.Title, details)
        {
            Id = Id(e), Corners = slim, Slim = slim, Image = MediaCards.Image(e.PosterUrl, slim ? 250 : MediaCards.PosterWidth), Sources = slim ? [] : MediaCards.Sources(e.PosterUrl, MediaCards.PosterWidth), Kind = MediaCards.KindWord(Texts, e.MediaTypeId, e.MediaSubtypeId), KindIcon = MediaCards.KindIcon(e.MediaTypeId, e.MediaSubtypeId), KindAsIcon = true,
            When = slim ? Clock(e.ReleasedAt) : null, Year = release.Unit(Texts), Languages = MediaCards.Languages(e.AudioLanguages, e.SubtitleLanguages, _first, _second), Availability = state,
            CoverHref = e.MediaAssetId is { } file ? File(file, reads) : asks && !posts ? details : null, OverlayIcon = reads ? Ic.Book : "play",
            CoverPost = posts ? new MediaPost(TitleRequest.Door(e.WorkId), TitleRequest.Fields(back)) : null, CoverKey = asks ? "media.cover.request" : "media.cover.play",
            Heart = FavoriteHearts.Of(e.WorkId, e.IsWatchlisted, back),
        };
    }

    private static bool Reads(CalendarEntryV1 e) => e.MediaAssetTypeId is MediaAssetType.Ebook or MediaAssetType.Comic;
    private static string File(long asset, bool reads) => (reads ? "/Read/" : "/Player/") + asset.ToString(CultureInfo.InvariantCulture);

    // whether the title can be requested, and whether that is one post: a game is requested for one of its platforms, which is chosen on its details
    private static (bool Asks, bool Posts) Asks(CalendarEntryV1 e, MediaAvailability state)
    {
        var asks = state is MediaAvailability.Upcoming or MediaAvailability.Missing && !e.IsMonitored;
        return (asks, asks && e.MediaTypeId != MediaType.Game);
    }

    /// <summary>The same release for the plates (A) and the wide tiles (C).</summary>
    private ReleaseItem Item(CalendarRelease release, string back)
    {
        var e = release.First;
        var state = release.State(Today, Now);
        var reads = Reads(e);
        var (asks, posts) = Asks(e, state);
        // a cover kept as the wide picture is none: it would show a strip of itself
        var wide = e.BackdropUrl is { } picture && picture != e.PosterUrl && !picture.Contains("/poster", StringComparison.Ordinal) ? picture : null;
        return new ReleaseItem(e.Title, MediaCards.DetailsHref(e.WorkId))
        {
            Id = Id(e), Kind = MediaCards.KindWord(Texts, e.MediaTypeId, e.MediaSubtypeId), KindIcon = MediaCards.KindIcon(e.MediaTypeId, e.MediaSubtypeId), Cat = Colour(e),
            Cover = MediaCards.Image(e.PosterUrl, 250), CoverSources = MediaCards.Sources(e.PosterUrl, MediaCards.PosterWidth), Backdrop = MediaCards.Image(wide, MediaCards.BannerWidth), BackdropSources = MediaCards.Sources(wide, MediaCards.BannerWidth),
            Unit = release.Unit(Texts), Time = Clock(e.ReleasedAt), DayWords = DayName(e.Day), Availability = state, Languages = MediaCards.Languages(e.AudioLanguages, e.SubtitleLanguages, _first, _second),
            Primary = e.MediaAssetId is { } file ? new LinkButton(File(file, reads), reads ? "card.action.read" : "card.action.play", ButtonKind.Primary) { IconName = reads ? Ic.Book : "play" }
                : asks && !posts ? new LinkButton(MediaCards.DetailsHref(e.WorkId), "card.action.request", ButtonKind.Primary) { IconName = Ic.Plus } : null,
            PrimaryPost = e.MediaAssetId is null && posts ? new PostButton(TitleRequest.Door(e.WorkId), "card.action.request") { Kind = ButtonKind.Primary, Mini = false, IconName = Ic.Plus, Fields = TitleRequest.Fields(back) } : null,
            Heart = FavoriteHearts.Of(e.WorkId, e.IsWatchlisted, back),
        };
    }

    private IEnumerable<DateOnly> Days => Enumerable.Range(0, 7).Select(i => Start.AddDays(i));

    // by the time; what has none stands after them
    private IEnumerable<CalendarRelease> ByTime(DateOnly day) => On(day).OrderBy(r => r.First.ReleasedAt is null).ThenBy(r => r.First.ReleasedAt);

    public IComponent Week()
    {
        var back = At(Start).Href;
        return Query.Look switch
        {
            CalendarLook.B => new ReleaseShelf(Stretch, Today, [.. Days.Select(day => new ReleaseShelfDay(day, [.. ByTime(day).Select(r => (Clock(r.First.ReleasedAt), Card(r, back, slim: false)))]))]) { NoneKey = "calendar.empty_day" },
            CalendarLook.C => new EndlessItem(Stretch, new ReleaseProgram(Today, [.. Days.Select(day => new ReleaseProgramDay(day, [.. ByTime(day).Select(r => Item(r, back))]))]) { NoneKey = "calendar.empty_day" }),
            _ => new ReleaseWeek(Stretch, Today, [.. Days.Select(day => new ReleaseDay(day, [.. On(day).Select(r => new Release(new ReleasePlate(Item(r, back)), Minute(r.First.ReleasedAt)))]))])
            {
                Plates = true, Now = Local.Hour * 60 + Local.Minute, NoneKey = "calendar.empty_day",
            },
        };
    }

    /// <summary>The week as a strip for a phone: a press on a day goes to its column.</summary>
    public WeekStrip Strip() => new("calendar.week_label", [.. Days.Select(day =>
        new StripDay(new DayHead(((int)day.DayOfWeek + 6) % 7 + 1, day.Day, day == Today), On(day).Count, day == Today, "#" + ReleaseWeek.DayId(day)))]) { DueKey = "calendar.releases" };

    public EndlessItem Month()
    {
        const int Covers = 3, Chips = 4;
        var plates = Query.Look == CalendarLook.A;
        var days = new Dictionary<DateOnly, MonthDay>();
        var agenda = new List<AgendaDay>();
        var last = CalendarStep.Move(CalendarView.Month, Start, 1).AddDays(-1);
        for (var day = Start; day <= last; day = day.AddDays(1))
        {
            var releases = On(day);
            if (releases.Count == 0) continue;
            var href = (Query with { Day = day }).DayHref;
            days[day] = plates ? new MonthDay(releases.Count, [.. releases.Take(Chips).Select(r => new MonthChip(r.First.Title, Cat: Colour(r.First)))], href) : new MonthDay(releases.Count, [], href)
            {
                Covers = [.. releases.Take(Covers).Select(r => new MonthCover(string.Join(" · ", new[] { r.First.Title, r.Unit(Texts), Clock(r.First.ReleasedAt) }.OfType<string>()), MediaCards.DetailsHref(r.First.WorkId), MediaCards.Image(r.First.PosterUrl, 250),
                    MediaCards.KindIcon(r.First.MediaTypeId, r.First.MediaSubtypeId), r.State(Today, Now)))],
            };
            agenda.Add(new AgendaDay(day, [.. releases.Select(r => new AgendaEntry(r.First.Title, string.Join(" · ", new[] { Clock(r.First.ReleasedAt), r.Unit(Texts), MediaCards.KindWord(Texts, r.First.MediaTypeId, r.First.MediaSubtypeId) }.OfType<string>()),
                Colour(r.First), MediaCards.DetailsHref(r.First.WorkId), MediaCards.KindIcon(r.First.MediaTypeId, r.First.MediaSubtypeId), r.First.IsAvailable ? BlockState.Done : BlockState.Normal))], href));
        }
        var grid = new MonthGrid("calendar.month_label", new Period(PeriodKind.Month, Start, last), Today, days) { DayDialog = true, MaxChips = Chips };
        return new EndlessItem(Stretch, new El(Tag.H2, new Text(Range(Start, false))), plates ? new Card(null, grid) : grid, new Agenda("calendar.list_label", Today, agenda) { Title = "", NoneKey = "calendar.empty.month" });
    }

    // every medium has one colour
    private static int Colour(CalendarEntryV1 e) => LibraryKind.Of(e.MediaTypeId, e.MediaSubtypeId)?.Cat ?? 0;

    public EndlessItem List()
    {
        var back = At(Start).Href;
        var days = new List<AgendaDay>();
        for (var i = 0; i < 7; i++)
        {
            var day = Start.AddDays(i);
            var releases = On(day);
            if (releases.Count > 0 || day == Today) days.Add(new AgendaDay(day, []) { Cards = [.. releases.Select(r => Query.Look == CalendarLook.A ? (IComponent)new ReleasePlate(Item(r, back)) : new SwapCard(Card(r, back)))], NoneKey = "calendar.empty_day" });
        }
        return new EndlessItem(Stretch, new Agenda("calendar.list_label", Today, days) { Title = Range(Start, false), NoneKey = "calendar.empty.week" });
    }

    /// <summary>The releases of the one day of <see cref="Start"/>, for the day of a month.</summary>
    public IComponent Day(string back)
    {
        var releases = On(Start);
        return releases.Count == 0 ? new EmptyState(Ic.Calendar, "calendar.empty_day") { Compact = true } : new ReleaseCards([.. releases.Select(r => Card(r, back))]);
    }

    /// <summary>The titles of the season under the weekday they come out on, each a card.</summary>
    public IComponent Season()
    {
        var back = At(Start).Href;
        var titles = _season.Where(t => (Query.All || t.IsWatchlisted || t.IsRequested) && Query.Shows(MediaType.Series, t.MediaSubtypeId)).ToArray();
        if (titles.Length == 0) return new EmptyState(Ic.Calendar, "calendar.empty.season", Query.All ? "calendar.empty.season_all_text" : "calendar.empty.season_text");
        return new ReleaseDays([.. Enumerable.Range(1, 7).Select(i => (DayOfWeek)(i % 7)).Select(weekday => (Weekday: weekday, Titles: titles.Where(t => t.Day.DayOfWeek == weekday).OrderBy(t => Clock(t.ReleasedAt) ?? "~").ToArray())).Where(g => g.Titles.Length > 0)
            .Select(g => new MediaRow([.. g.Titles.Select(t => SeasonCard(t, back))]) { TitleKey = "day.wd." + ((int)g.Weekday).ToString(CultureInfo.InvariantCulture), Wrap = true, SwapCards = true })]);
    }

    private MediaCard SeasonCard(CalendarSeasonTitleV1 t, string back)
    {
        var state = t.AvailableReleases > 0 ? t.AvailableReleases >= t.OutReleases ? MediaAvailability.Have : MediaAvailability.Partial : t.IsRequested ? MediaAvailability.Requested : t.Day > Today ? MediaAvailability.Upcoming : t.IsMonitored ? MediaAvailability.Searching : MediaAvailability.Missing;
        var asks = t.AvailableReleases == 0 && !t.IsRequested && !t.IsMonitored;
        return new MediaCard(t.Title, MediaCards.DetailsHref(t.WorkId))
        {
            Id = "t-" + t.WorkId.ToString(CultureInfo.InvariantCulture), Corners = true, Image = MediaCards.Image(t.PosterUrl, MediaCards.PosterWidth), Sources = MediaCards.Sources(t.PosterUrl, MediaCards.PosterWidth), Kind = MediaCards.KindWord(Texts, MediaType.Series, t.MediaSubtypeId), KindIcon = MediaCards.KindIcon(MediaType.Series, t.MediaSubtypeId), KindAsIcon = true,
            When = Clock(t.ReleasedAt), Year = t.Releases switch { 0 => null, 1 => MediaCards.Fill(Texts, "calendar.episode", 1), var n => MediaCards.Fill(Texts, "card.fact.episodes", n) }, Availability = state,
            AvailabilityCount = state == MediaAvailability.Partial ? (t.AvailableReleases, t.Releases) : null,
            CoverPost = asks ? new MediaPost(TitleRequest.Door(t.WorkId), TitleRequest.Fields(back)) : null, CoverKey = "media.cover.request",
            Heart = FavoriteHearts.Of(t.WorkId, t.IsWatchlisted, back),
        };
    }

    /// <summary>The stretches stand side by side: a week, unless it is the programme.</summary>
    public bool Sideways => Query.View == CalendarView.Week && Query.Look != CalendarLook.C;

    /// <summary>The one stretch of the view, as the page and the part write it.</summary>
    public IComponent Item() => Query.View switch { CalendarView.Month => Month(), CalendarView.List => List(), _ => Week() };
}

/// <summary>
/// The calendar of releases, like a calendar app: a week with an hour axis (the default), a month, a season of the year or a list, <c>?view=</c>; <c>?day=</c> is a day of the stretch it shows. The person's own titles (on the watchlist or requested), or with <c>?list=all</c> everything;
/// all media or some (<c>?kind=anime,serien</c>). Week, month and list go on without an end in both directions (base's <see cref="Endless"/> with <see cref="CalendarStretch"/>). A release has a time only where a source names one (AniList's schedule for anime), shown in the person's zone; the others
/// stand in the all-day line. A cover plays or reads what is here and requests what is missing (<see cref="TitleRequest"/>), the title leads to the details, the heart is the one of every page (<see cref="FavoriteHearts"/>).
/// </summary>
// the account, who it is, its profile (the languages) and the releases of the stretch
[Page(Path, Base.Service.Permissions.Session), Budget(Calls = 4, Trips = 12)]
public sealed class CalendarPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadCalendarV1 read, ReadCalendarSeasonV1 readSeason, TextCatalog catalog) : Page
{
    public const string Path = "/calendar";
    private const string ViewId = "calendar";

    private CalendarBoard _board = null!;

    public override async ValueTask Load(PageContext c)
    {
        if (await CalendarBoard.ReadAsync(c, CalendarQuery.Read(c), bridge, authentication, readProfile, read, readSeason, catalog) is { } board) _board = board;
    }

    public override void Define(PageBody page)
    {
        page.Title("calendar.title").Add(FavoriteHearts.Script);
        var query = _board.Query;
        MenuItem[] kinds = [MenuItem.Link("calendar.kinds.all", (query with { Kinds = [] }).Href, Ic.Grid, current: query.Kinds.Count == 0),
            .. LibraryKind.Shown.Select(k => MenuItem.Link(k.TextKey, query.Flip(k).Href, MediaCards.KindIcon(k.Type, k.Subtype), current: query.Kinds.Contains(k)))];
        var named = query.Kinds.Count == 0 ? MediaCards.Plain(_board.Texts, "calendar.kinds.all") : string.Join(", ", query.Kinds.Take(2).Select(k => MediaCards.Plain(_board.Texts, k.TextKey))) + (query.Kinds.Count > 2 ? " +" + (query.Kinds.Count - 2).ToString(CultureInfo.InvariantCulture) : "");
        var other = (query with { All = !query.All }).Href;
        page.Add(new Capsule("calendar.looks", [.. Enum.GetValues<CalendarLook>().Select(look => new NavLink((query with { Look = look }).Href, "calendar.looks", look == query.Look) { Text = MediaCards.Fill(_board.Texts, "calendar.look", look) })]));
        // a phone has the media and "only mine" in its top bar
        page.TopBarSlot(new MediaSwitch(named, [.. kinds, MenuItem.Separator(), MenuItem.Link("calendar.list.mine", other, "heart", current: !query.All)]));
        string View(CalendarView view) => (query with { View = view }).Href;
        CalendarView[] views = [CalendarView.Week, CalendarView.Month, CalendarView.Season, CalendarView.List];
        string Key(CalendarView view) => "calendar.view." + view.ToString().ToLowerInvariant();
        var start = _board.Start;
        page.Add(new CalendarBar((query with { Day = null }).Href, _board.At(CalendarStep.Move(query.View, start, -1)).Href, _board.At(CalendarStep.Move(query.View, start, 1)).Href, _board.Range(start, false), _board.Range(start, true), null, Key(query.View),
            [.. views.Select(v => MenuItem.Link(Key(v), View(v), current: v == query.View))])
        {
            For = query.View == CalendarView.Season ? null : ViewId,
            Segments = [.. views.Select(v => new NavLink(View(v), Key(v), v == query.View))],
            Trailing = new Compose((ref Html h) => { new MediaSwitch(named, kinds) { Everywhere = true }.Write(ref h); new ToggleChip(other, "calendar.list.mine", !query.All) { IconName = "heart" }.Write(ref h); }),
        });
        if (query.View == CalendarView.Season)
        {
            page.Add(new Capsule("calendar.seasons", [.. Enumerable.Range(-1, 4).Select(i => CalendarStep.Move(CalendarView.Season, start, i)).Select(first => new NavLink(_board.At(first).Href, "calendar.seasons", first == start) { Text = _board.Range(first, true) })]));
            page.Add(_board.Season());
            return;
        }
        var week = query.View == CalendarView.Week;
        var hours = week && query.Look == CalendarLook.A;
        page.Add(new Endless(ViewId, Key(query.View), _board.Item()) { Sideways = _board.Sideways, Class = hours ? "rw plates lower" : week && query.Look == CalendarLook.B ? "shelf to-foot lower" : "to-foot lower", Rail = hours ? ReleaseWeek.Hours : null, Lead = hours ? ReleaseWeek.OpenAll : null, Strip = _board.Sideways ? _board.Strip() : null, Before = _board.Beside(true), After = _board.Beside(false) });
    }
}

/// <summary>The stretch before or after a day's (<c>?side=before</c> or <c>after</c>), for the endless scrolling of the calendar's week, month and list.</summary>
[Part(Route, Base.Service.Permissions.Session), Budget(Calls = 4, Trips = 12)]
public sealed class CalendarStretch(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadCalendarV1 read, TextCatalog catalog) : Part
{
    public const string Route = "/calendar-stretch";

    private CalendarBoard _board = null!;
    private bool _before;

    public override async ValueTask Load(PageContext c)
    {
        var query = CalendarQuery.Read(c);
        _before = c.Query("side") == "before";
        if (query.View == CalendarView.Season) { c.Fail(Error.NotFound()); return; }
        if (await CalendarBoard.ReadAsync(c, query, bridge, authentication, readProfile, read, null, catalog, _before ? -1 : 1) is { } board) _board = board;
    }

    public override IComponent Define() => new EndlessMore(_board.Item())
    {
        Strip = _board.Sideways ? _board.Strip() : null, Before = _before ? _board.Beside(true) : null, After = _before ? null : _board.Beside(false),
    };
}

/// <summary>One day with all its releases, opened over the month (a dialog; without script a page).</summary>
[Page(Path, Base.Service.Permissions.Session), Budget(Calls = 4, Trips = 12)]
public sealed class CalendarDayPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadCalendarV1 read, TextCatalog catalog) : Page
{
    public const string Path = CalendarPage.Path + "/day";

    private CalendarBoard _board = null!;

    public override async ValueTask Load(PageContext c)
    {
        if (await CalendarBoard.ReadAsync(c, CalendarQuery.Read(c), bridge, authentication, readProfile, read, null, catalog, day: true) is { } board) _board = board;
    }

    public override void Define(PageBody page) => page.Title("calendar.title").AddDialog(new DialogCard("calendar.day_dialog", _board.Query.Href, [_board.Day(_board.Query.DayHref)], [], [], 'l') { TitleValues = [("day", _board.DayName(_board.Start))] });
}
