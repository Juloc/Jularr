namespace Base.Ui;

/// <summary>
/// A release as a coloured plate in the colour of its medium, the block of a calendar: a small cover, the title in bold (two lines), under it what comes out and the time. The plate is one button and holds no other; a press opens its <see cref="ReleaseWindow"/> beside it.
/// The window is the browser's popover, placed by the plate (its invoker is its anchor), so it opens without script.
/// </summary>
public sealed class ReleasePlate(ReleaseItem item) : IComponent
{
    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h); h.Use("c/ReleasePlate.css"); h.Use("c/ReleaseItem.css"); h.Use("c/ReleaseKeys.css");
        var window = "w-" + item.Id;
        h.Open(Tag.Div); h.Class("rl-box"u8);
        h.Open(Tag.Button); h.Class("rl-plate"u8); h.Class(PartWords.Category(item.Cat ?? 0)); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, window); h.Set(Attr.Title, item.Title);
        item.WriteCover(ref h, "60px");
        h.Open(Tag.Span); h.Class("rl-words"u8);
        h.Open(Tag.B); h.Class("rl-title"u8); h.Text(item.Title); h.Close(Tag.B);
        h.Open(Tag.Span); h.Class("rl-line"u8);
        h.Open(Tag.Span); h.Class("rl-unit"u8); h.Text(item.Unit ?? item.Kind); h.Close(Tag.Span);
        if (item.Time is { } time) { h.Open(Tag.Span); h.Class("rl-at"u8); h.Text(time); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        h.Close(Tag.Span);
        h.Close(Tag.Button);
        new ReleaseWindow(item, window).Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>The small window of a release beside its <see cref="ReleasePlate"/>: the large cover, the medium, the title, the day and the time, whether it is there, the main key, the heart and the details. On a phone it is a sheet from below.</summary>
internal sealed class ReleaseWindow(ReleaseItem item, string id) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("rl-window"u8); h.Set(Attr.Id, id); h.Set(Attr.Popover, "auto"); h.Set(Attr.Role, "dialog"); h.Set(Attr.AriaLabel, item.Title);
        item.BeginSwap(ref h, "rl-in");
        item.WriteCover(ref h, "160px");
        h.Open(Tag.Div); h.Class("rl-about"u8);
        h.Open(Tag.P); h.Class("rl-of"u8); item.WriteKind(ref h); h.Open(Tag.Span); h.Text(item.Unit is null ? item.Kind : item.Kind + " \u00b7 " + item.Unit); h.Close(Tag.Span); h.Close(Tag.P);
        h.Open(Tag.H3); h.Class("rl-name"u8); h.Text(item.Title); h.Close(Tag.H3);
        h.Open(Tag.P); h.Class("rl-day"u8); if (item.DayWords is { } day) h.Text(day); if (item.Time is { } time) { h.Open(Tag.B); h.Text(time); h.Close(Tag.B); } h.Close(Tag.P);
        h.Open(Tag.Div); h.Class("rl-facts"u8);
        if (item.Availability != MediaAvailability.None) MediaState.Write(ref h, item.Availability, null, null);
        if (item.Languages.Length > 0) new LanguageFlags(item.Languages).Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        item.WriteKeys(ref h, new LinkButton(item.Href, "release.details", ButtonKind.Neutral));
        ReleaseItem.EndSwap(ref h);
        h.Close(Tag.Div);
    }
}
