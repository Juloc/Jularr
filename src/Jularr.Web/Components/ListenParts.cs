using Base.Ui;

namespace Jularr.Web.Components;

// stopgap, base feat/player-parts: TrackList, QueueList and CoverBackdrop as the earlier preview's base had them, until this branch's base has them
/// <summary>Where a track of a <see cref="ListenTrackList"/> stands.</summary>
public enum ListenTrackState { None, Heard, Current }

/// <summary>One line of a <see cref="ListenTrackList"/>: its number, its name, what stands at the right (a length, what is left) and the data a script of the app reads.</summary>
public sealed record ListenTrack(int Number, string Title, string Time)
{
    public ListenTrackState State { get; init; }

    /// <summary>Extra data attributes of the line (<c>("data-at", "12000")</c>; each name starts with <c>data-</c>).</summary>
    public (string Name, string Value)[]? Data { get; init; }
}

/// <summary>
/// The tracks or chapters of one thing: flat lines of number, name and time, the one that plays in a soft plate with a bar mark, the heard ones quieter. A line is a button that is off until the app's script
/// takes <c>disabled</c> away (it looks the same either way), so a page without script shows the list and nothing that does nothing.
/// </summary>
/// <param name="labelKey">The accessible name of the list.</param>
/// <param name="tracks">The lines; an empty list writes an empty <c>ol</c> a script fills from <see cref="Template"/>.</param>
public sealed class ListenTrackList(string labelKey, IReadOnlyList<ListenTrack> tracks) : IComponent
{
    /// <summary>The id of the list, for a script; null: none.</summary>
    public string? Id { get; init; }

    public void Write(ref Html h)
    {
        h.Use("listen-player.css");
        h.Open(Tag.Ol); h.Class("listen-tracks"u8); if (Id is not null) h.Set(Attr.Id, Id); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var track in tracks) Line(ref h, track);
        h.Close(Tag.Ol);
    }

    /// <summary>One empty line inside a <c>template</c> (id as given): what a script copies to fill a list, so it never builds the markup itself.</summary>
    public static IComponent Template(string id) => new Blank(id);

    private static void Line(ref Html h, ListenTrack track)
    {
        h.Open(Tag.Li);
        h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("track"u8);
        if (track.State == ListenTrackState.Heard) h.Class("heard"u8);
        if (track.State == ListenTrackState.Current) { h.Class("current"u8); h.Set(Attr.AriaCurrent, "true"); }
        foreach (var (name, value) in track.Data ?? []) h.Set(Attr.Data(name["data-".Length..]), value);
        h.Flag(Attr.Disabled);
        h.Open(Tag.Span); h.Class("track-number"u8);
        h.Open(Tag.Span); h.Class("track-index"u8); h.Text(track.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Close(Tag.Span);
        Icon.Write(ref h, "playing");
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
            h.Use("listen-player.css");
            h.Open(Tag.Template); h.Set(Attr.Id, id);
            Line(ref h, new ListenTrack(0, "", ""));
            h.Close(Tag.Template);
        }
    }
}

/// <summary>
/// A queue of songs that the app's script fills and the person puts in order: <c>&lt;b-sortable&gt;</c> (the behaviour of <see cref="SortableList"/>: drag by the grip, arrow keys on the grip) around an empty list, and
/// one empty line in a template (<see cref="Template"/>). A line has a small picture, a name and a second line, a mark for the one that plays, a key that takes it out, and the grip. The script sets each line's
/// <c>data-key</c>, the classes <c>current</c> and the words, and listens for <c>sorted</c> (<c>detail.key</c> moved before <c>detail.before</c>, null: to the end). Without script there is nothing to put in order.
/// </summary>
public sealed class ListenQueueList(string labelKey) : IComponent
{
    public string? Id { get; init; }

    public void Write(ref Html h)
    {
        h.Use("listen-player.css");
        h.Use("c/SortableList.js");
        h.Open(Tag.BSortable); h.AttrT(Attr.Data("moved"), "sort.moved");
        h.Open(Tag.Ol); h.Class("list"u8); h.Class("sortable"u8); h.Class("queue"u8); if (Id is not null) h.Set(Attr.Id, Id); h.AttrT(Attr.AriaLabel, labelKey); h.Close(Tag.Ol);
        h.Open(Tag.Span); h.Class("sr-only"u8); h.Set(Attr.Role, "status"); h.Set(Attr.AriaLive, "polite"); h.Close(Tag.Span);
        h.Close(Tag.BSortable);
    }

    /// <summary>One empty line in a <c>&lt;template id="…"&gt;</c>.</summary>
    public static IComponent Template(string id) => new Blank(id);

    private sealed class Blank(string id) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Use("listen-player.css");
            h.Open(Tag.Template); h.Set(Attr.Id, id);
            h.Open(Tag.Li); h.Class("sort-row"u8);
            h.Open(Tag.Div); h.Class("row"u8);
            // base's SortableList.js writes the place number into every row and throws without one; a queue shows none
            h.Open(Tag.Span); h.Class("sort-n"u8); h.Flag(Attr.Hidden); h.Close(Tag.Span);
            h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("queue-song"u8);
            h.Open(Tag.Span); h.Class("queue-art"u8); Icon.Write(ref h, Ic.Headphones); h.Open(Tag.Img); h.Set(Attr.Alt, ""); h.Flag(Attr.Hidden); h.Close(Tag.Img); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("queue-names"u8); h.Open(Tag.B); h.Close(Tag.B); h.Open(Tag.Span); h.Close(Tag.Span); h.Close(Tag.Span);
            h.Close(Tag.Button);
            h.Open(Tag.Span); h.Class("queue-now"u8); Icon.Write(ref h, "playing"); h.Open(Tag.Span); h.Class("sr-only"u8); h.T("queue.playing"); h.Close(Tag.Span); h.Close(Tag.Span);
            h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("btn bare icon-only sm queue-remove"u8); h.AttrT(Attr.AriaLabel, "queue.remove"); h.AttrT(Attr.Title, "queue.remove"); Icon.Write(ref h, Ic.X); h.Close(Tag.Button);
            h.Open(Tag.Span); h.Class("sort-grip"u8); h.Set(Attr.Tabindex, "0"); h.Set(Attr.Role, "button"); h.AttrT(Attr.AriaLabel, "queue.move"); h.AttrT(Attr.Title, "queue.move"); Icon.Write(ref h, Ic.Sort); h.Close(Tag.Span);
            h.Close(Tag.Div);
            h.Close(Tag.Li);
            h.Close(Tag.Template);
        }
    }
}

public sealed class ListenBackdrop(string? picture, string? id = null) : IComponent
{
    public void Write(ref Html h) => Write(ref h, picture, id);

    private static void Write(ref Html h, string? picture, string? id = null)
    {
        h.Use("listen-player.css");
        h.Open(Tag.Div); h.Class("cover-backdrop"u8); h.Set(Attr.AriaHidden, "true"); if (id is not null) h.Set(Attr.Id, id);
        h.Open(Tag.Img); if (picture is not null) h.Set(Attr.Src, picture); else h.Flag(Attr.Hidden); h.Set(Attr.Alt, ""); h.Close(Tag.Img);
        h.Close(Tag.Div);
    }
}
