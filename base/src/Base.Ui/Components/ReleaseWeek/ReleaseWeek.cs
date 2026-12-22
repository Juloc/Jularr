using System.Globalization;

namespace Base.Ui;

/// <summary>One release of a day: its card and, when a source names it, the minute of the day it comes out in the person's own time zone. Without a minute it stands in the all-day line: a time is never invented.</summary>
public readonly record struct Release(MediaCard Card, int? Minute = null);

/// <summary>One day of a <see cref="ReleaseWeek"/>.</summary>
public sealed record ReleaseDay(DateOnly Day, IReadOnlyList<Release> Releases);

/// <summary>
/// The days of a <see cref="Stretch"/> as columns with an hour axis, for things that come out at a moment and have no length (episodes, films, books): the columns of an <see cref="Endless"/> with <c>Sideways</c>, <c>Class = "rw"</c>, <see cref="Hours"/> as its rail and <see cref="OpenAll"/> as its lead.
/// It has the head, the all-day line and the line of now of the <see cref="WeekGrid"/>; the all-day line shows two cards a day and "+n", which opens the whole line (a check box, no script), so the hours stay on the screen. A row is an hour and as high as its fullest day, so the cards of one hour stand one below the other in the order of their minutes and can all be read; an hour without a release
/// on any day is folded to a thin line. As many days as the room of the view gives 130 px each (three, four, five or seven), the others scroll sideways; on a phone one day fills the view and scrolls by itself. Server markup and style only; each day has the id <c>d-yyyy-MM-dd</c>.
/// </summary>
public sealed class ReleaseWeek(Stretch stretch, DateOnly today, IReadOnlyList<ReleaseDay> days) : IComponent
{
    private static readonly string[] WeekdayKeys = ["", "fmt.weekday.1", "fmt.weekday.2", "fmt.weekday.3", "fmt.weekday.4", "fmt.weekday.5", "fmt.weekday.6", "fmt.weekday.7"];
    private static readonly string[] HourClasses = [.. Enumerable.Range(0, 24).Select(i => "rh-" + i.ToString(CultureInfo.InvariantCulture))];

    // how many cards without a time a day shows before "+n" (the rule is in ReleaseWeek.css), and the check box that opens them all
    private const int InLine = 2;
    private const string OpenId = "rw-all-open";

    /// <summary>The minute of the day to mark in today's column; null for none.</summary>
    public int? Now { get; init; }

    /// <summary>What a day without a release says on a phone, where it fills the view.</summary>
    public required string NoneKey { get; init; }

    public static string DayId(DateOnly day) => "d-" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The hours at the left of the days.</summary>
    public static IComponent Hours { get; } = new HourRail();

    /// <summary>The check box behind "all day" and "+n": ticked, the all-day line shows every card.</summary>
    public static IComponent OpenAll { get; } = new OpenBox();

    public void Write(ref Html h)
    {
        h.Use("c/ReleaseWeek.css");
        for (var i = 0; i < days.Count; i++)
        {
            var d = days[i];
            var isToday = d.Day == today;
            h.Open(Tag.Section); h.Class("rw-day"u8); if (isToday) h.Class("today"u8); h.Set(Attr.Id, DayId(d.Day)); stretch.Mark(ref h, first: i == 0);
            h.Open(Tag.H2); h.Class("gd"u8); if (isToday) { h.Class("today"u8); h.Set(Attr.AriaCurrent, "date"); }
            h.Open(Tag.Span); h.Class("gd-w"u8); h.T(WeekdayKeys[((int)d.Day.DayOfWeek + 6) % 7 + 1]); h.Close(Tag.Span);
            h.Open(Tag.B); h.Class("gd-n"u8); h.Number(d.Day.Day); h.Close(Tag.B);
            h.Close(Tag.H2);
            h.Open(Tag.Div); h.Class("rw-all"u8);
            foreach (var r in d.Releases) if (r.Minute is null) new SwapCard(r.Card).Write(ref h);
            var untimed = d.Releases.Count(r => r.Minute is null);
            if (untimed > InLine) { h.Open(Tag.Label); h.Class("rw-plus"u8); h.Set(Attr.For, OpenId); h.T("month.more", ("n", untimed - InLine)); h.Close(Tag.Label); }
            if (d.Releases.Count == 0) { h.Open(Tag.P); h.Class("rw-none"u8); h.T(NoneKey); h.Close(Tag.P); }
            h.Close(Tag.Div);
            var timed = d.Releases.Where(r => r.Minute is not null).OrderBy(r => r.Minute).ToArray();
            var at = 0;
            for (var hour = 0; hour < 24; hour++)
            {
                var now = isToday && Now is { } minute && minute / 60 == hour ? Now : null;
                var any = now is not null || at < timed.Length && timed[at].Minute < (hour + 1) * 60;
                h.Open(Tag.Div); h.Class("rh"u8); h.Class(HourClasses[hour]); if (any) h.Class("on"u8);
                for (; at < timed.Length && timed[at].Minute < (hour + 1) * 60; at++)
                {
                    if (now <= timed[at].Minute) { NowLine(ref h); now = null; }
                    new SwapCard(timed[at].Card).Write(ref h);
                }
                if (now is not null) NowLine(ref h);
                h.Close(Tag.Div);
            }
            h.Close(Tag.Section);
        }
    }

    private static void NowLine(ref Html h) { h.Open(Tag.Div); h.Class("tg-now"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Div); }

    private sealed class OpenBox : IComponent
    {
        public void Write(ref Html h) { h.Open(Tag.Input); h.Class("rw-open"u8); h.Class("sr-only"u8); h.Set(Attr.Type, "checkbox"); h.Set(Attr.Id, OpenId); h.AttrT(Attr.AriaLabel, "releases.all"); h.Close(Tag.Input); }
    }

    private sealed class HourRail : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Div); h.Class("rw-hours"u8);
            h.Open(Tag.Span); h.Close(Tag.Span);
            h.Open(Tag.Label); h.Class("ad-label"u8); h.Set(Attr.For, OpenId);
            h.Open(Tag.Span); h.T("time.allday"); h.Close(Tag.Span); Icon.Write(ref h, Ic.Down); h.Close(Tag.Label);
            for (var hour = 0; hour < 24; hour++) { h.Open(Tag.Span); h.Set(Attr.AriaHidden, "true"); h.Class("rh"u8); h.Class(HourClasses[hour]); h.Text(TimeGrid.Clock(hour * 60)); h.Close(Tag.Span); }
            h.Close(Tag.Div);
        }
    }
}

/// <summary>A <see cref="MediaCard"/> whose own forms (the heart, a request) post in the background and swap this card alone (<see cref="Swap"/>), so a long view keeps its place. The card's <see cref="MediaCard.Id"/> is the name of the part: at most 40 characters, the same on every load; a card without one is written as it is.
/// A card the page no longer shows after the post (a title taken off the list) leaves with it.</summary>
public sealed class SwapCard(MediaCard card) : IComponent
{
    public void Write(ref Html h) => WriteIn(ref h, MediaLoad.Lazy, MediaPicture.CardRoom(null, grid: false));

    /// <summary>The card in a row, as <see cref="MediaCard.WriteIn"/>.</summary>
    internal void WriteIn(ref Html h, MediaLoad load, string room)
    {
        if (card.Id is not { } id) { card.WriteIn(ref h, load, room); return; }
        h.Open(Tag.Div); h.Class("swap-part"u8); h.Set(Swap.PartAttr, id); h.Flag(Swap.GoneAttr);
        Swap.Open(ref h, [id]);
        card.WriteIn(ref h, load, room);
        h.Close(Tag.BSwap);
        h.Close(Tag.Div);
    }
}

/// <summary>Cards of releases in columns over the whole width (the releases of one day): as many as fit.</summary>
public sealed class ReleaseCards(params MediaCard[] cards) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("se-cards"u8);
        foreach (var c in cards) c.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>The titles of a season under the day of the week they come out on: each a <see cref="MediaRow"/> that wraps; on a wide screen two or three days stand side by side, so a day with few titles leaves no empty line.</summary>
public sealed class ReleaseDays(params MediaRow[] days) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/ReleaseWeek.css");
        h.Open(Tag.Div); h.Class("release-days"u8);
        foreach (var d in days) d.Write(ref h);
        h.Close(Tag.Div);
    }
}
