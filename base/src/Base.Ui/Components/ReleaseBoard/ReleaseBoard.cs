using System.Globalization;

namespace Base.Ui;

/// <summary>
/// The three arrangements of the calendar of releases (drafts to choose from; the owner's words of 23 Dec: seven trays with the library's cards, only arranged better): <c>Stage</c> is a tray for each day with one large card and the others small below it, <c>Board</c> is calm small covers with
/// the words beside them, and <c>Shelf</c> is covers in rows, a day as wide as what comes out on it. One of them stays.
/// </summary>
public enum ReleaseLook { Stage, Board, Shelf }

/// <summary>One release on a board: its part (a <see cref="MediaCard"/>, a <see cref="MediaItem"/> or a <see cref="ReleaseTile"/>) and, for a card with its cover on top, the time ("17:30") that stands as a chip on the upper edge of the cover.</summary>
public readonly record struct ReleaseSlot(IComponent Part, string? Time = null)
{
    internal bool Small => Part is MediaCard { Mini: true };
    internal bool Wide => Part is ReleaseTile;
}

/// <summary>One day of a board: its releases in the order to show, and the address of the view of that day alone, where the head and "+n more" lead.</summary>
public sealed record ReleaseBoardDay(DateOnly Day, string Href, IReadOnlyList<ReleaseSlot> Slots);

/// <summary>
/// One week of releases, a tray for each day, as one <see cref="Stretch"/> of an <see cref="Endless"/> with <c>Sideways</c>, <c>WheelSideways</c> and <c>Class = ReleaseBoard.Class(look, rows)</c>. The week never scrolls down on a computer: a day shows as many releases as the height of the window holds, and
/// "+n more" leads to the view of that day (the numbers for every height are written by the server and the stylesheet shows the right one, so it needs no script). A day's head is its large number, today's in the accent with a light tint of its tray. On a phone the week is one page of days one under the other
/// and a swipe leads to the next week. Each day has the id <c>d-yyyy-MM-dd</c> (<see cref="ReleaseWeek.DayId"/>).
/// </summary>
public sealed class ReleaseBoard(Stretch stretch, DateOnly today, IReadOnlyList<ReleaseBoardDay> days) : IComponent
{
    // how many releases a day may show before "+n": one link is written for each that can apply, ReleaseBoard.css shows the one of the window's height
    private static readonly int[] Cuts = [2, 3, 4, 5, 6, 7, 8, 9, 10];
    internal static readonly Attr DataHeart = Attr.Data("heart");
    private static readonly string[] CutClasses = [.. Cuts.Select(n => "k" + n.ToString(CultureInfo.InvariantCulture))];

    /// <summary>What a day without a release says.</summary>
    public required string NoneKey { get; init; }

    /// <summary>The class of the <see cref="Endless"/> round weeks (and, with <paramref name="view"/> "day" or "month", round <see cref="ReleaseDayBoard"/> and <see cref="ReleaseMonth"/>).</summary>
    public static string Class(ReleaseLook look, bool rows, string view = "week") => "rb rb-" + (view == "day" ? "day-view" : view) + (look switch { ReleaseLook.Stage => " rb-a", ReleaseLook.Board => " rb-b", _ => " rb-c" }) + (rows ? " rb-rows" : " rb-tiles") + " to-foot";

    public void Write(ref Html h)
    {
        Use(ref h);
        h.Open(Tag.Section); h.Class("rb-stretch"u8); if (stretch.Today is not null) h.Class("now"u8); stretch.Mark(ref h, first: true); h.Set(DataHeart, "a"); h.Set(Attr.AriaLabel, stretch.Long);
        foreach (var d in days)
        {
            h.Open(Tag.Section); h.Class("rb-day"u8); if (d.Day == today) h.Class("today"u8); if (d.Slots.Count == 0) h.Class("none"u8); h.Set(Attr.Id, ReleaseWeek.DayId(d.Day));
            Head(ref h, d.Day, d.Href, d.Day == today);
            Cells(ref h, d, NoneKey, cut: true);
            h.Close(Tag.Section);
        }
        h.Close(Tag.Section);
    }

    internal static void Use(ref Html h) { MediaStyles.Use(ref h); h.Use("c/MediaItems.css"); h.Use("c/ReleaseBoard.css"); }

    /// <summary>The head of a day: its number and the weekday, together the link to the view of that day.</summary>
    internal static void Head(ref Html h, DateOnly day, string href, bool today)
    {
        h.Open(Tag.H2); h.Class("rb-head"u8);
        h.Open(Tag.A); h.Class("rb-to"u8); h.Set(Attr.Href, href); if (today) h.Set(Attr.AriaCurrent, "date");
        h.Open(Tag.B); h.Class("rb-n"u8); h.Number(day.Day); h.Close(Tag.B);
        h.Open(Tag.Span); h.Class("rb-w"u8); h.T(ReleaseHead.WeekdayKeys[ReleaseHead.Weekday(day)]); h.Close(Tag.Span);
        h.Close(Tag.A);
        h.Close(Tag.H2);
    }

    internal static void Cells(ref Html h, ReleaseBoardDay d, string noneKey, bool cut)
    {
        if (d.Slots.Count == 0) { h.Open(Tag.P); h.Class("rb-none"u8); h.T(noneKey); h.Close(Tag.P); return; }
        h.Open(Tag.Div); h.Class("rb-cells"u8);
        foreach (var slot in d.Slots) Cell(ref h, slot);
        if (cut)
            for (var i = 0; i < Cuts.Length && Cuts[i] < d.Slots.Count; i++)
            {
                h.Open(Tag.A); h.Class("rb-more"u8); h.Class(CutClasses[i]); h.Set(Attr.Href, d.Href); h.T("releases.more", ("n", d.Slots.Count - Cuts[i])); h.Close(Tag.A);
            }
        h.Close(Tag.Div);
    }

    internal static void Cell(ref Html h, in ReleaseSlot slot)
    {
        h.Open(Tag.Div); h.Class("rb-cell"u8); if (slot.Small) h.Class("small"u8); if (slot.Wide) h.Class("wide"u8);
        if (slot.Time is not null) { h.Open(Tag.B); h.Class("rb-time"u8); h.Text(slot.Time); h.Close(Tag.B); }
        if (slot.Part is MediaCard card) new SwapCard(card).Write(ref h); else if (slot.Part is MediaItem item) Row(ref h, item); else slot.Part.Write(ref h);
        h.Close(Tag.Div);
    }

    // a row whose own forms (a request, the heart) swap this row alone, as SwapCard does for a card
    private static void Row(ref Html h, MediaItem item)
    {
        if (item.Id is not { } id) { item.Write(ref h); return; }
        h.Open(Tag.Div); h.Class("swap-part"u8); h.Set(Swap.PartAttr, id); h.Flag(Swap.GoneAttr);
        Swap.Open(ref h, [id]);
        item.Write(ref h);
        h.Close(Tag.BSwap);
        h.Close(Tag.Div);
    }
}

/// <summary>The releases of a day that come out at one time, for a <see cref="ReleaseDayBoard"/> that parts its day by the time: the time ("17:30"), null for those without one (<see cref="ReleaseDayBoard.UntimedKey"/>).</summary>
public sealed record ReleaseHour(string? Time, IReadOnlyList<ReleaseSlot> Slots);

/// <summary>
/// One day with everything that comes out, as one <see cref="Stretch"/> of an <see cref="Endless"/> that runs down (and, with <see cref="Endless.PhoneSideways"/>, sideways on a phone, one day filling the view): the next day follows below it. Its name stands between the days, so the first one repeats nothing of the
/// bar above it. With <see cref="Hours"/> the releases stand in trays by their time.
/// </summary>
public sealed class ReleaseDayBoard(Stretch stretch, DateOnly today, ReleaseBoardDay day) : IComponent
{
    public required string NoneKey { get; init; }

    /// <summary>The releases by their time; null: all in one (<see cref="ReleaseBoardDay.Slots"/>).</summary>
    public IReadOnlyList<ReleaseHour>? Hours { get; init; }

    /// <summary>The name of the tray of the releases without a time.</summary>
    public string UntimedKey { get; init; } = "releases.untimed";

    public void Write(ref Html h)
    {
        ReleaseBoard.Use(ref h);
        h.Open(Tag.Section); h.Class("rb-stretch"u8); h.Class("rb-one"u8); if (day.Day == today) h.Class("today"u8); if (day.Slots.Count == 0) h.Class("none"u8); h.Set(Attr.Id, ReleaseWeek.DayId(day.Day)); stretch.Mark(ref h, first: true); h.Set(ReleaseBoard.DataHeart, "a");
        h.Open(Tag.H2); h.Class("rb-name"u8); h.Text(stretch.Long); h.Close(Tag.H2);
        if (Hours is null || day.Slots.Count == 0) ReleaseBoard.Cells(ref h, day, NoneKey, cut: false);
        else
        {
            h.Open(Tag.Div); h.Class("rb-hours"u8);
            foreach (var hour in Hours)
            {
                h.Open(Tag.Section); h.Class("rb-hour"u8);
                h.Open(Tag.H3); h.Class("rb-at"u8); if (hour.Time is null) { h.Class("words"u8); h.T(UntimedKey); } else h.Text(hour.Time); h.Close(Tag.H3);
                h.Open(Tag.Div); h.Class("rb-cells"u8); foreach (var slot in hour.Slots) ReleaseBoard.Cell(ref h, slot); h.Close(Tag.Div);
                h.Close(Tag.Section);
            }
            h.Close(Tag.Div);
        }
        h.Close(Tag.Section);
    }
}

/// <summary>A release as a month shows it: one link to its details with the small cover, its time and unit ("17:30", "S1 · F5") and its state as a sign.</summary>
public readonly record struct ReleaseCover(string Title, string Href, string? Image, string KindIcon = Ic.Film, MediaAvailability State = MediaAvailability.None, string? Time = null, string? Unit = null);

/// <summary>One day of a <see cref="ReleaseMonth"/>: everything that comes out, and the address of the view of that day.</summary>
public sealed record ReleaseMonthDay(DateOnly Day, string Href, IReadOnlyList<ReleaseCover> Covers);

/// <summary>
/// One month of releases as one <see cref="Stretch"/> of an <see cref="Endless"/> that runs down: a grid of days with small covers (at most <see cref="Most"/>; "+n" always says what is not shown, and it and the day lead to the view of that day), or, with <c>rows</c>, only the days with releases, each release a compact row.
/// The name of the month stands between the months, not above the first, whose name the bar already says.
/// </summary>
public sealed class ReleaseMonth(Stretch stretch, DateOnly first, DateOnly today, IReadOnlyList<ReleaseMonthDay> days, ReleaseLook look, bool rows) : IComponent
{
    private static readonly string[] Columns = [.. Enumerable.Range(0, 7).Select(i => "from-" + i.ToString(CultureInfo.InvariantCulture))];
    private static readonly string[] MoreClasses = [.. Enumerable.Range(0, 5).Select(i => "m" + i.ToString(CultureInfo.InvariantCulture))];

    /// <summary>The most covers a day of the grid shows; a smaller window shows fewer (ReleaseBoard.css).</summary>
    public static int Most(ReleaseLook look) => look == ReleaseLook.Board ? 3 : 4;

    /// <summary>What a month without a release says in rows.</summary>
    public required string NoneKey { get; init; }

    public void Write(ref Html h)
    {
        ReleaseBoard.Use(ref h);
        h.Open(Tag.Section); h.Class("rb-stretch"u8); stretch.Mark(ref h, first: true); h.Set(Attr.AriaLabel, stretch.Long);
        h.Open(Tag.H2); h.Class("rb-name"u8); h.Text(stretch.Long); h.Close(Tag.H2);
        if (rows) Rows(ref h); else Grid(ref h);
        h.Close(Tag.Section);
    }

    private void Rows(ref Html h)
    {
        if (days.Count == 0) { h.Open(Tag.P); h.Class("rb-none"u8); h.T(NoneKey); h.Close(Tag.P); return; }
        h.Open(Tag.Div); h.Class("rb-lines"u8);
        foreach (var d in days)
        {
            h.Open(Tag.Section); h.Class("rb-line"u8); if (d.Day == today) h.Class("today"u8); h.Set(Attr.Id, ReleaseWeek.DayId(d.Day));
            ReleaseBoard.Head(ref h, d.Day, d.Href, d.Day == today);
            h.Open(Tag.Div); h.Class("rb-line-cells"u8); foreach (var c in d.Covers) Cover(ref h, c); h.Close(Tag.Div);
            h.Close(Tag.Section);
        }
        h.Close(Tag.Div);
    }

    private void Grid(ref Html h)
    {
        var last = first.AddMonths(1).AddDays(-1);
        var byDay = days.ToDictionary(d => d.Day);
        h.Open(Tag.Div); h.Class("rb-wds"u8); h.Set(Attr.AriaHidden, "true");
        for (var i = 1; i <= 7; i++) { h.Open(Tag.Span); h.T(ReleaseHead.WeekdayKeys[i]); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("rb-grid"u8); if (ReleaseHead.Weekday(first) - 1 + last.Day > 35) h.Class("six"u8);
        var most = Most(look);
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            byDay.TryGetValue(day, out var d);
            h.Open(Tag.Section); h.Class("rb-box"u8); if (day == first) h.Class(Columns[ReleaseHead.Weekday(day) - 1]); if (day == today) h.Class("today"u8); if (d is null) h.Class("none"u8);
            h.Open(d is null ? Tag.Span : Tag.A); h.Class("rb-box-n"u8); if (d is not null) h.Set(Attr.Href, d.Href); if (day == today) h.Set(Attr.AriaCurrent, "date");
            h.Open(Tag.B); h.Number(day.Day); h.Close(Tag.B);
            if (d is not null) { h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(" "); h.Plural("month.entries", d.Covers.Count); h.Close(Tag.Span); }
            h.Close(d is null ? Tag.Span : Tag.A);
            if (d is not null)
            {
                h.Open(Tag.Div); h.Class("rb-covers"u8);
                for (var i = 0; i < Math.Min(most, d.Covers.Count); i++) Cover(ref h, d.Covers[i]);
                h.Close(Tag.Div);
                // one "+n" for each number of covers a window can hold; the stylesheet shows the one that fits
                for (var shown = 1; shown <= most && shown < d.Covers.Count; shown++) { h.Open(Tag.A); h.Class("rb-plus"u8); h.Class(MoreClasses[shown]); h.Set(Attr.Href, d.Href); h.T("month.more", ("n", d.Covers.Count - shown)); h.Close(Tag.A); }
            }
            h.Close(Tag.Section);
        }
        h.Close(Tag.Div);
    }

    private static void Cover(ref Html h, in ReleaseCover c)
    {
        h.Open(Tag.A); h.Class("rb-cover"u8); h.Set(Attr.Href, c.Href); h.Set(Attr.Title, string.Join(" · ", new[] { c.Title, c.Unit, c.Time }.OfType<string>()));
        h.Open(Tag.Span); h.Class("rb-pic"u8);
        if (c.Image is not null) { h.Open(Tag.Img); h.Set(Attr.Src, c.Image); h.Set(Attr.Alt, ""); h.Set(Attr.Of("loading"), "lazy"); h.Close(Tag.Img); } else Icon.Write(ref h, c.KindIcon);
        if (c.State is not (MediaAvailability.None or MediaAvailability.Requestable))
        {
            var (cls, icon, _) = MediaState.Look(c.State);
            h.Open(Tag.Span); h.Class("media-mark"u8); h.Class(cls); h.Set(Attr.Role, "img"); MediaState.Name(ref h, c.State, null, null); h.Open(Tag.Span); h.Class("media-mark-ic"u8); MediaCard.WriteSign(ref h, c.State, icon, null, null); h.Close(Tag.Span); h.Close(Tag.Span);
        }
        h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("rb-words"u8);
        h.Open(Tag.Span); h.Class("rb-title"u8); h.Text(c.Title); h.Close(Tag.Span);
        if (c.Time is not null || c.Unit is not null)
        {
            h.Open(Tag.Span); h.Class("rb-what"u8);
            if (c.Time is not null) { h.Open(Tag.B); h.Text(c.Time); h.Close(Tag.B); h.Text(" "); }
            if (c.Unit is not null) h.Text(c.Unit);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Span);
        h.Close(Tag.A);
    }
}
