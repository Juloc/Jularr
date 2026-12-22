using System.Globalization;

namespace Base.Ui;

/// <summary>One day of a <see cref="MediaWeek"/> and its cards, in the order to show.</summary>
public sealed record MediaWeekDay(DateOnly Day, IReadOnlyList<MediaCard> Cards);

/// <summary>How a <see cref="MediaWeek"/> lays its days out on a wide screen: <c>Board</c> (the days side by side) or <c>Rows</c> (one day under the other, its cards in columns over the whole width).</summary>
public enum MediaWeekLook { Board, Rows }

/// <summary>
/// The releases of some days (a week) as <see cref="MediaCard"/>s. From 760 px of its own width it is a board (one column per day, each in a hollow, today with the accent) or rows (the day at the left, equal cards over the rest of the width);
/// on a phone both are the days one below the other with three small cards in a line. A day without a card says so in one quiet line. Each day has the id <c>d-yyyy-MM-dd</c>. Server markup and style only.
/// </summary>
public sealed class MediaWeek(string labelKey, DateOnly today, IReadOnlyList<MediaWeekDay> days) : IComponent
{
    private static readonly string[] WeekdayKeys = ["day.wd.0", "day.wd.1", "day.wd.2", "day.wd.3", "day.wd.4", "day.wd.5", "day.wd.6"];
    private static readonly string[] MonthKeys = ["", .. Enumerable.Range(1, 12).Select(i => "period.m" + i.ToString(CultureInfo.InvariantCulture))];

    public MediaWeekLook Look { get; init; }

    /// <summary>The text of a day without a card.</summary>
    public required string NoneKey { get; init; }

    public static string DayId(DateOnly day) => "d-" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public void Write(ref Html h)
    {
        h.Use("c/MediaBack.js");
        h.Open(Tag.Section); h.Class("mweek"u8); h.Class(Look == MediaWeekLook.Board ? "mweek-board"u8 : "mweek-rows"u8); h.AttrT(Attr.AriaLabel, labelKey);
        h.Open(Tag.Div); h.Class("mweek-days"u8);
        foreach (var d in days)
        {
            var isToday = d.Day == today;
            h.Open(Tag.Section); h.Class("mweek-day"u8); if (isToday) h.Class("today"u8); if (d.Cards.Count == 0) h.Class("none"u8); h.Set(Attr.Id, DayId(d.Day));
            h.Open(Tag.H2); h.Class("mweek-head"u8); if (isToday) h.Set(Attr.AriaCurrent, "date");
            h.Open(Tag.Span); h.Class("mweek-name"u8); h.T(isToday ? "day.today" : WeekdayKeys[(int)d.Day.DayOfWeek]); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("mweek-date"u8); h.Number(d.Day.Day); h.Text(". "); h.T(MonthKeys[d.Day.Month]); h.Close(Tag.Span);
            h.Close(Tag.H2);
            if (d.Cards.Count == 0) { h.Open(Tag.P); h.Class("mweek-none"u8); h.T(NoneKey); h.Close(Tag.P); }
            else
            {
                h.Open(Tag.Ul); h.Class("mweek-list"u8);
                foreach (var c in d.Cards) { h.Open(Tag.Li); c.Write(ref h); h.Close(Tag.Li); }
                h.Close(Tag.Ul);
            }
            h.Close(Tag.Section);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Section);
    }
}

/// <summary>
/// The one line over a <see cref="MediaWeek"/>: the step through the weeks (an arrow either side of the days' name; the name leads back to today while another week shows), the kinds as one segmented track (it scrolls sideways when the line is
/// narrow; hidden on a phone, where the page has a <see cref="MediaSwitch"/> in the top bar), one key that is on or off (<see cref="Only"/>) and the two looks as icon keys (hidden on a phone, where both looks are the same). Links only.
/// </summary>
public sealed class MediaWeekBar(DateOnly from, DateOnly to, string? previousHref, string? nextHref) : IComponent
{
    private static readonly string[] MonthKeys = ["", .. Enumerable.Range(1, 12).Select(i => "period.m" + i.ToString(CultureInfo.InvariantCulture))];

    /// <summary>Where the days' name leads (back to today); null while today's week shows.</summary>
    public string? TodayHref { get; init; }

    public required string LabelKey { get; init; }
    public required string PreviousKey { get; init; }
    public required string NextKey { get; init; }
    public string? TodayKey { get; init; }

    public string? KindsKey { get; init; }
    public NavLink[] Kinds { get; init; } = [];

    /// <summary>A key that is on (<see cref="NavLink.Current"/>) or off; its address asks for the other state.</summary>
    public NavLink? Only { get; init; }

    public string? LooksKey { get; init; }
    public NavLink[] Looks { get; init; } = [];

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("mweek-bar"u8);
        h.Open(Tag.Div); h.Class("step"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, LabelKey);
        Arrow(ref h, previousHref, PreviousKey, Ic.Left);
        h.Open(TodayHref is null ? Tag.Span : Tag.A); h.Class("period-name"u8);
        if (TodayHref is not null) { h.Set(Attr.Href, TodayHref); if (TodayKey is not null) h.AttrT(Attr.Title, TodayKey); }
        h.Open(Tag.Span); h.Class("period-text"u8);
        h.Number(from.Day); h.Text(".");
        if (from.Month != to.Month) { h.Text(" "); h.T(MonthKeys[from.Month]); }
        h.Text(" – "); h.Number(to.Day); h.Text(". "); h.T(MonthKeys[to.Month]);
        h.Close(Tag.Span);
        h.Close(TodayHref is null ? Tag.Span : Tag.A);
        Arrow(ref h, nextHref, NextKey, Ic.Right);
        h.Close(Tag.Div);
        if (Kinds.Length > 0) { h.Open(Tag.Div); h.Class("mweek-kinds"u8); new Capsule(KindsKey ?? LabelKey, Kinds).Write(ref h); h.Close(Tag.Div); }
        if (Only is { } only)
        {
            h.Open(Tag.A); ButtonLook.Classes(ref h, ButtonKind.Neutral, iconOnly: false, wide: false); h.Class("mweek-only"u8); if (only.Current) h.Class("on"u8);
            h.Set(Attr.Href, only.Href); h.AttrT(Attr.Title, only.TextKey); if (only.Current) h.Set(Attr.AriaCurrent, "true");
            if (only.IconName is not null) Icon.Write(ref h, only.IconName);
            h.Open(Tag.Span); h.T(only.TextKey); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        if (Looks.Length > 0)
        {
            h.Open(Tag.Nav); h.Class("capsule"u8); h.Class("mweek-looks"u8); h.AttrT(Attr.AriaLabel, LooksKey ?? LabelKey);
            foreach (var look in Looks)
            {
                h.Open(Tag.A); h.Class("capsule-item"u8); h.Set(Attr.Href, look.Href); if (look.Current) h.Set(Attr.AriaCurrent, "page"); h.AttrT(Attr.Title, look.TextKey);
                if (look.IconName is not null) Icon.Write(ref h, look.IconName);
                h.Open(Tag.Span); h.Class("sr-only"u8); h.T(look.TextKey); h.Close(Tag.Span);
                h.Close(Tag.A);
            }
            h.Close(Tag.Nav);
        }
        h.Close(Tag.Div);
    }

    private static void Arrow(ref Html h, string? href, string key, string icon)
    {
        if (href is null) { h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Quiet, iconOnly: true, wide: false); h.Set(Attr.Type, "button"); h.Flag(Attr.Disabled); h.AttrT(Attr.AriaLabel, key); Icon.Write(ref h, icon); h.Close(Tag.Button); return; }
        h.Open(Tag.A); ButtonLook.Classes(ref h, ButtonKind.Quiet, iconOnly: true, wide: false); h.Set(Attr.Href, href); h.AttrT(Attr.AriaLabel, key); h.AttrT(Attr.Title, key); Icon.Write(ref h, icon); h.Close(Tag.A);
    }
}
