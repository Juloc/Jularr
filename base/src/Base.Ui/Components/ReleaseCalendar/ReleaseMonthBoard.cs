namespace Base.Ui;

/// <summary>
/// A month of releases: raised days on a set-in board. Wide, a day shows its number (to the view of that day) and up to <see cref="Most"/> small tiles with cover, title, the sign of the state, the time and what comes out, each a link to the title; "+n more" in its head counts the rest. Where the calendar has less than 900 px (a phone, a tablet beside a wide menu) a day shows its first
/// cover and "+n", a press chooses it (<see cref="ReleaseDate.PickHref"/>), and the chosen day stands below (<see cref="ReleaseDay"/>). <paramref name="month"/> holds every day of the month, also an empty one.
/// </summary>
public sealed class ReleaseMonthBoard(IReadOnlyList<ReleaseDate> month, DateOnly today, DateOnly chosen) : IComponent
{
    public const int Most = 3;

    /// <summary>The time now in the person's zone, for today's line on a phone; null: no line.</summary>
    public TimeOnly? Now { get; init; }

    public void Write(ref Html h)
    {
        ReleaseParts.Use(ref h);
        h.Open(Tag.Div); h.Class("rc"u8); h.Class("rc-month"u8);
        h.Open(Tag.Div); h.Class("rc-mon"u8);
        var monday = month[0].Day.AddDays(1 - ReleaseParts.Weekday(month[0].Day));
        for (var i = 0; i < 7; i++) { h.Open(Tag.Span); h.Class("rc-wd"u8); h.Set(Attr.AriaHidden, "true"); ReleaseParts.ShortWeekdayWord(ref h, monday.AddDays(i)); h.Close(Tag.Span); }
        foreach (var d in month) Cell(ref h, d);
        h.Close(Tag.Div);
        if (month.All(d => d.Releases.Count == 0)) ReleaseParts.None(ref h, "releases.none_month", "rc-wide");
        h.Open(Tag.Div); h.Class("rc-phone"u8);
        foreach (var d in month) if (d.Day == chosen) ReleaseDay.Body(ref h, d, today, Now);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private void Cell(ref Html h, ReleaseDate d)
    {
        var cards = d.Ordered();
        var isToday = d.Day == today;
        h.Open(Tag.Section); h.Class("rc-ta"u8); if (isToday) h.Class("today"u8); if (d.Day == chosen) h.Class("chosen"u8); if (d.Day.Day == 1) h.Class(ReleaseParts.Columns[ReleaseParts.Weekday(d.Day)]);

        h.Open(Tag.A); h.Class("rc-k"u8); h.Set(Attr.Href, d.Href); if (isToday) h.Set(Attr.AriaCurrent, "date");
        ReleaseParts.Number(ref h, d.Day, isToday);
        if (cards.Count > Most) { h.Open(Tag.Small); h.T("releases.more", ("n", cards.Count - Most)); h.Close(Tag.Small); }
        h.Close(Tag.A);

        foreach (var c in cards.Take(Most))
        {
            h.Open(Tag.A); h.Class("rc-tz"u8); h.Set(Attr.Href, c.Href); h.Set(Attr.Title, c.Title);
            ReleaseParts.Picture(ref h, c.Image, c.KindIcon, lazy: true);
            h.Open(Tag.Span); h.Class("rc-words"u8);
            h.Open(Tag.B); h.Class("rc-name"u8); h.Text(c.Title); h.Close(Tag.B);
            c.Under(ref h, time: true);
            h.Close(Tag.Span);
            h.Close(Tag.A);
        }

        h.Open(Tag.A); h.Class("rc-pick"u8); h.Set(Attr.Href, d.PickHref); if (d.Day == chosen) h.Set(Attr.AriaCurrent, "date");
        ReleaseParts.Number(ref h, d.Day, isToday);
        if (cards.Count > 0) ReleaseParts.Picture(ref h, cards[0].Image, cards[0].KindIcon, lazy: true);
        if (cards.Count > 1) { h.Open(Tag.Small); h.T("month.more", ("n", cards.Count - 1)); h.Close(Tag.Small); }
        if (cards.Count > 0) { h.Open(Tag.Span); h.Class("sr-only"u8); h.Plural("releases.count", cards.Count); h.Close(Tag.Span); }
        h.Close(Tag.A);

        h.Close(Tag.Section);
    }
}
