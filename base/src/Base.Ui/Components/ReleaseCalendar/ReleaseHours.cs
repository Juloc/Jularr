using System.Globalization;

namespace Base.Ui;

/// <summary>
/// A week of releases as a board: a column for each day (today's tinted), the releases without a time in the first row, then one row for every hour in which anything comes out on any day, so the same hour stands at the same height on all days.
/// A cell shows at most <see cref="Most"/> cards, else one fewer and "+n more", which opens the day. Where the calendar has less than 900 px (a phone, a tablet beside a wide menu) the board gives way to the strip of the seven days and the chosen day (<see cref="ReleaseStrip"/>, <see cref="ReleaseDay"/>).
/// One page is one week: server markup and style only, no script.
/// </summary>
public sealed class ReleaseHours(IReadOnlyList<ReleaseDate> week, DateOnly today, DateOnly chosen) : IComponent
{
    public const int Most = 3;

    /// <summary>The time now in the person's zone, for today's line on a phone; null: no line.</summary>
    public TimeOnly? Now { get; init; }

    // the head row, the row without a time and its line, the 24 hours and the row that takes what is left: 28 at most
    private static readonly string[] Rows = [.. Enumerable.Range(0, 29).Select(i => "rc-r" + i.ToString(CultureInfo.InvariantCulture))];
    private static readonly string[] Totals = [.. Enumerable.Range(0, 29).Select(i => "rc-n" + i.ToString(CultureInfo.InvariantCulture))];

    public void Write(ref Html h)
    {
        ReleaseParts.Use(ref h);
        h.Open(Tag.Div); h.Class("rc"u8); h.Class("rc-week"u8);
        Board(ref h);
        h.Open(Tag.Div); h.Class("rc-phone"u8);
        new ReleaseStrip(week, chosen, today).Write(ref h);
        foreach (var d in week) if (d.Day == chosen) ReleaseDay.Body(ref h, d, today, Now);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private void Board(ref Html h)
    {
        var days = week.Select(d => d.Ordered()).ToList();
        var hours = days.SelectMany(d => d).Where(r => r.Time is not null).Select(r => r.Time!.Value.Hour).Distinct().Order().ToList();
        var untimed = days.Any(d => d.Any(r => r.Time is null));
        var empty = !untimed && hours.Count == 0;
        var total = 1 + (untimed ? 2 : 0) + hours.Count + (empty ? 1 : 0) + 1;

        h.Open(Tag.Div); h.Class("rc-wo"u8); h.Class(Totals[total]);
        for (var i = 0; i < week.Count; i++) { h.Open(Tag.Span); h.Class("rc-sp"u8); h.Class(ReleaseParts.Columns[i + 2]); if (week[i].Day == today) h.Class("today"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span); }
        for (var i = 0; i < week.Count; i++)
        {
            h.Open(Tag.H2); h.Class("rc-head"u8); h.Class(ReleaseParts.Columns[i + 2]); h.Class(Rows[1]); if (week[i].Day == today) h.Set(Attr.AriaCurrent, "date");
            ReleaseParts.Number(ref h, week[i].Day, week[i].Day == today);
            h.Open(Tag.Span); h.Class("rc-wt"u8); h.Class("rc-long"u8); h.T(ReleaseParts.LongWeekday(week[i].Day)); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("rc-wt"u8); h.Class("rc-short"u8); ReleaseParts.ShortWeekdayWord(ref h, week[i].Day); h.Close(Tag.Span);
            h.Close(Tag.H2);
        }
        var row = 2;
        if (untimed)
        {
            h.Open(Tag.Div); h.Class("rc-oz"u8); h.Class(Rows[row]); h.T("releases.untimed"); h.Close(Tag.Div);
            Cells(ref h, days, row++, null);
            h.Open(Tag.Div); h.Class("rc-li"u8); h.Class(Rows[row++]); h.Close(Tag.Div);
        }
        foreach (var hour in hours)
        {
            h.Open(Tag.Div); h.Class("rc-hour"u8); h.Class(Rows[row]); h.Text(hour.ToString("00", CultureInfo.InvariantCulture) + ":00"); h.Close(Tag.Div);
            Cells(ref h, days, row++, hour);
        }
        if (empty) ReleaseParts.None(ref h, "releases.none_week", Rows[row]);
        h.Close(Tag.Div);
    }

    // the cells of one row; hour null: the releases without a time
    private void Cells(ref Html h, List<List<ReleaseCard>> days, int row, int? hour)
    {
        for (var i = 0; i < week.Count; i++)
        {
            var cards = days[i].Where(r => r.Time?.Hour == hour).ToList();
            if (cards.Count == 0) continue;
            var shown = cards.Count > Most ? Most - 1 : cards.Count;
            h.Open(Tag.Div); h.Class("rc-ze"u8); h.Class(ReleaseParts.Columns[i + 2]); h.Class(Rows[row]);
            for (var c = 0; c < shown; c++) cards[c].Write(ref h, time: true);
            if (cards.Count > shown) ReleaseParts.More(ref h, cards.Count - shown, week[i].Href);
            h.Close(Tag.Div);
        }
    }
}
