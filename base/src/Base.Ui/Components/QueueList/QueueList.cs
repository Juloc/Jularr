namespace Base.Ui;

/// <summary>
/// A queue of songs that the app's script fills and the person puts in order: <c>&lt;b-sortable&gt;</c> (the behaviour of <see cref="SortableList"/>: drag by the grip, arrow keys on the grip) around an empty list, and
/// one empty line in a template (<see cref="Template"/>). A line has a small picture, a name and a second line, a mark for the one that plays, a key that takes it out, and the grip. The script sets each line's
/// <c>data-key</c>, the classes <c>current</c> and the words, and listens for <c>sorted</c> (<c>detail.key</c> moved before <c>detail.before</c>, null: to the end). Without script there is nothing to put in order.
/// </summary>
public sealed class QueueList(string labelKey) : IComponent
{
    public string? Id { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/QueueList.css");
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
            h.Use("c/QueueList.css");
            h.Open(Tag.Template); h.Set(Attr.Id, id);
            h.Open(Tag.Li); h.Class("sort-row"u8);
            h.Open(Tag.Div); h.Class("row"u8);
            h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("queue-song"u8);
            h.Open(Tag.Span); h.Class("queue-art"u8); Icon.Write(ref h, Ic.Headphones); h.Open(Tag.Img); h.Set(Attr.Alt, ""); h.Flag(Attr.Hidden); h.Close(Tag.Img); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("queue-names"u8); h.Open(Tag.B); h.Close(Tag.B); h.Open(Tag.Span); h.Close(Tag.Span); h.Close(Tag.Span);
            h.Close(Tag.Button);
            h.Open(Tag.Span); h.Class("queue-now"u8); Icon.Write(ref h, Ic.Playing); h.Open(Tag.Span); h.Class("sr-only"u8); h.T("queue.playing"); h.Close(Tag.Span); h.Close(Tag.Span);
            h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("btn bare icon-only sm queue-remove"u8); h.AttrT(Attr.AriaLabel, "queue.remove"); h.AttrT(Attr.Title, "queue.remove"); Icon.Write(ref h, Ic.X); h.Close(Tag.Button);
            h.Open(Tag.Span); h.Class("sort-grip"u8); h.Set(Attr.Tabindex, "0"); h.Set(Attr.Role, "button"); h.AttrT(Attr.AriaLabel, "queue.move"); h.AttrT(Attr.Title, "queue.move"); Icon.Write(ref h, Ic.Sort); h.Close(Tag.Span);
            h.Close(Tag.Div);
            h.Close(Tag.Li);
            h.Close(Tag.Template);
        }
    }
}
