namespace Base.Ui;

/// <summary>
/// The days of a <see cref="Stretch"/> as seven trays side by side with the media cards of the library in them, sorted by the time: the columns of an <see cref="Endless"/> with <c>Sideways</c> and <c>Class = "shelf"</c>. A day's large number stays at the top while the shelves scroll, today's tray is filled in the
/// accent, and the time of a release stands as a tab on the upper edge of its cover. No hours and no lines. On a phone one day fills the view, its cards two beside each other. Each day has the id <c>d-yyyy-MM-dd</c> (<see cref="ReleaseWeek.DayId"/>).
/// </summary>
public sealed class ReleaseShelf(Stretch stretch, DateOnly today, IReadOnlyList<ReleaseShelfDay> days) : IComponent
{
    /// <summary>What a day without a release says.</summary>
    public required string NoneKey { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h); h.Use("c/ReleaseShelf.css");
        for (var i = 0; i < days.Count; i++)
        {
            var d = days[i];
            h.Open(Tag.Section); h.Class("shelf-day"u8); if (d.Day == today) h.Class("today"u8); h.Set(Attr.Id, ReleaseWeek.DayId(d.Day)); stretch.Mark(ref h, first: i == 0);
            ReleaseHead.Write(ref h, d.Day, d.Day == today);
            if (d.Cards.Count == 0) { h.Open(Tag.P); h.Class("shelf-none"u8); h.T(NoneKey); h.Close(Tag.P); }
            h.Open(Tag.Div); h.Class("shelf-cards"u8);
            foreach (var (time, card) in d.Cards)
            {
                h.Open(Tag.Div); h.Class("shelf-card"u8);
                if (time is not null) { h.Open(Tag.B); h.Class("shelf-time"u8); h.Text(time); h.Close(Tag.B); }
                new SwapCard(card).Write(ref h);
                h.Close(Tag.Div);
            }
            h.Close(Tag.Div);
            h.Close(Tag.Section);
        }
    }
}

/// <summary>One day of a <see cref="ReleaseShelf"/>: its cards in the order to show, each with its time ("17:30") when a source names one.</summary>
public sealed record ReleaseShelfDay(DateOnly Day, IReadOnlyList<(string? Time, MediaCard Card)> Cards);
