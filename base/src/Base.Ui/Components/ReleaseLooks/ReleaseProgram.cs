using System.Globalization;

namespace Base.Ui;

/// <summary>One day of a <see cref="ReleaseProgram"/> with its releases in the order to show.</summary>
public sealed record ReleaseProgramDay(DateOnly Day, IReadOnlyList<ReleaseItem> Items);

/// <summary>
/// The days of a stretch one under the other, each a wide row like the programme of a cinema: the day large at the left, right of it wide tiles (<see cref="ReleaseTile"/>) that scroll sideways; the row of today is larger. It stands in an <see cref="EndlessItem"/> of an <see cref="Endless"/> that runs down.
/// Each day has the id <c>d-yyyy-MM-dd</c> (<see cref="ReleaseWeek.DayId"/>).
/// </summary>
public sealed class ReleaseProgram(DateOnly today, IReadOnlyList<ReleaseProgramDay> days) : IComponent
{
    private static readonly string[] WeekdayKeys = [.. Enumerable.Range(0, 7).Select(i => "day.wd." + i.ToString(CultureInfo.InvariantCulture))];
    private static readonly string[] MonthKeys = [.. Enumerable.Range(0, 13).Select(i => "day.mon." + i.ToString(CultureInfo.InvariantCulture))];

    /// <summary>What a day without a release says.</summary>
    public required string NoneKey { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h); h.Use("c/ReleaseProgram.css"); h.Use("c/MediaRow.js"); h.Use("c/Swipe.js");
        h.Open(Tag.Div); h.Class("prog"u8);
        foreach (var d in days)
        {
            var isToday = d.Day == today;
            h.Open(Tag.Section); h.Class("prog-day"u8); if (isToday) h.Class("today"u8); if (d.Items.Count == 0) h.Class("none"u8); h.Set(Attr.Id, ReleaseWeek.DayId(d.Day));
            h.Open(Tag.Div); h.Class("prog-side"u8);
            h.Open(Tag.H2); h.Class("prog-head"u8); if (isToday) h.Set(Attr.AriaCurrent, "date");
            h.Open(Tag.Span); h.Class("prog-w"u8); h.T(WeekdayKeys[(int)d.Day.DayOfWeek]); h.Close(Tag.Span);
            h.Open(Tag.B); h.Class("prog-n"u8); h.Number(d.Day.Day); h.Close(Tag.B);
            h.Open(Tag.Span); h.Class("prog-m"u8); h.T(MonthKeys[d.Day.Month]); h.Close(Tag.Span);
            h.Close(Tag.H2);
            if (d.Items.Count > 1)
            {
                h.Open(Tag.Div); h.Class("cluster"u8); h.Class("media-row-tools"u8);
                MediaRow.WriteArrow(ref h, "media.row.previous", Ic.Left, "-1"); MediaRow.WriteArrow(ref h, "media.row.next", Ic.Right, "1");
                h.Close(Tag.Div);
            }
            h.Close(Tag.Div);
            if (d.Items.Count == 0) { h.Open(Tag.P); h.Class("prog-none"u8); h.T(NoneKey); h.Close(Tag.P); }
            else
            {
                h.Open(Tag.Div); h.Class("swipe"u8); h.Class("media-scroll"u8);
                h.Open(Tag.Ul); h.Class("prog-tiles"u8);
                foreach (var item in d.Items) { h.Open(Tag.Li); new ReleaseTile(item).Write(ref h); h.Close(Tag.Li); }
                h.Close(Tag.Ul);
                h.Open(Tag.BSwipe); h.Close(Tag.BSwipe);
                h.Close(Tag.Div);
                h.Open(Tag.BRowScroll); h.Close(Tag.BRowScroll);
            }
            h.Close(Tag.Section);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>
/// A release as a wide tile, a small banner: the picture fills it, darkened towards the words, on it the medium, the time and the title in large type, what comes out, whether it is there, the main key and the heart. The title's link lies over the whole tile and leads to the details.
/// Without a wide picture of the title its cover, out of focus, is the ground and the cover itself stands at the right, turned a little as on the <see cref="MediaHero"/>.
/// </summary>
public sealed class ReleaseTile(ReleaseItem item) : IComponent
{
    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h); h.Use("c/ReleaseTile.css"); h.Use("c/ReleaseItem.css"); h.Use("c/ReleaseKeys.css");
        item.BeginSwap(ref h, "rl-tile-part");
        h.Open(Tag.Section); h.Class("rl-tile"u8); if (item.Backdrop is null) h.Class("no-wide"u8);
        h.Open(Tag.Div); h.Class("media-bg"u8); h.Set(Attr.AriaHidden, "true");
        if (item.Backdrop is { } wide) MediaPicture.Write(ref h, wide, item.Load, item.BackdropSources, "(max-width: 599px) 84vw, 440px");
        else if (item.Cover is { } cover) MediaPicture.Write(ref h, cover, item.Load, [], "250px");
        h.Close(Tag.Div);
        if (item.Backdrop is null) item.WriteCover(ref h, "(max-width: 599px) 110px, 150px");
        h.Open(Tag.Div); h.Class("rl-tile-words"u8);
        h.Open(Tag.P); h.Class("rl-tile-top"u8); item.WriteKind(ref h); h.Open(Tag.B); h.Class(item.Time is null ? "rl-tile-kind"u8 : "rl-tile-time"u8); h.Text(item.Time ?? item.Kind); h.Close(Tag.B); h.Close(Tag.P);
        h.Open(Tag.H3); h.Class("rl-tile-title"u8); h.Open(Tag.A); h.Class("rl-link"u8); h.Set(Attr.Href, item.Href); h.Set(Attr.Title, item.Title); h.Text(item.Title); h.Close(Tag.A); h.Close(Tag.H3);
        h.Open(Tag.Div); h.Class("rl-facts"u8);
        if (item.Unit is { } unit) { h.Open(Tag.Span); h.Class("rl-unit"u8); h.Text(unit); h.Close(Tag.Span); }
        if (item.Availability != MediaAvailability.None) MediaState.Write(ref h, item.Availability, null, null);
        h.Close(Tag.Div);
        item.WriteKeys(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Section);
        ReleaseItem.EndSwap(ref h);
    }
}
