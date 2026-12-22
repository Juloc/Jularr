namespace Base.Ui;

/// <summary>Where a track of a <see cref="TrackList"/> stands.</summary>
public enum TrackState { None, Heard, Current }

/// <summary>One line of a <see cref="TrackList"/>: its number, its name, what stands at the right (a length, what is left) and the data a script of the app reads.</summary>
public sealed record Track(int Number, string Title, string Time)
{
    public TrackState State { get; init; }

    /// <summary>Extra data attributes of the line (<c>("data-at", "12000")</c>; each name starts with <c>data-</c>).</summary>
    public (string Name, string Value)[]? Data { get; init; }
}

/// <summary>
/// The tracks or chapters of one thing: flat lines of number, name and time, the one that plays in a soft plate with a bar mark, the heard ones quieter. A line is a button that is off until the app's script
/// takes <c>disabled</c> away (it looks the same either way), so a page without script shows the list and nothing that does nothing.
/// </summary>
/// <param name="labelKey">The accessible name of the list.</param>
/// <param name="tracks">The lines; an empty list writes an empty <c>ol</c> a script fills from <see cref="Template"/>.</param>
public sealed class TrackList(string labelKey, IReadOnlyList<Track> tracks) : IComponent
{
    /// <summary>The id of the list, for a script; null: none.</summary>
    public string? Id { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/TrackList.css");
        h.Open(Tag.Ol); h.Class("track-list"u8); if (Id is not null) h.Set(Attr.Id, Id); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var track in tracks) Line(ref h, track);
        h.Close(Tag.Ol);
    }

    /// <summary>One empty line inside a <c>template</c> (id as given): what a script copies to fill a list, so it never builds the markup itself.</summary>
    public static IComponent Template(string id) => new Blank(id);

    private static void Line(ref Html h, Track track)
    {
        h.Open(Tag.Li);
        h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("track"u8);
        if (track.State == TrackState.Heard) h.Class("heard"u8);
        if (track.State == TrackState.Current) { h.Class("current"u8); h.Set(Attr.AriaCurrent, "true"); }
        PartWords.Data(ref h, track.Data);
        h.Flag(Attr.Disabled);
        h.Open(Tag.Span); h.Class("track-number"u8);
        h.Open(Tag.Span); h.Class("track-index"u8); h.Text(track.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Close(Tag.Span);
        Icon.Write(ref h, Ic.Playing);
        h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("track-title"u8); h.Text(track.Title); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("track-time"u8); h.Text(track.Time); h.Close(Tag.Span);
        h.Close(Tag.Button);
        h.Close(Tag.Li);
    }

    private sealed class Blank(string id) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Use("c/TrackList.css");
            h.Open(Tag.Template); h.Set(Attr.Id, id);
            Line(ref h, new Track(0, "", ""));
            h.Close(Tag.Template);
        }
    }
}
