using Base.Ui;

namespace Jularr.Web.Components;

/// <summary>
/// The songs that come next, in the order the person gives them: the rows of a <see cref="SortableList"/> that the player's program fills (a row in <see cref="Template"/>) and hears about (<c>sorted</c>: <c>detail.key</c> moved before
/// <c>detail.before</c>, null: to the end). A row has the cover, the song and its artist as one key that plays it, a key that takes it out, and the grip.
/// </summary>
public sealed class ListenQueue(string labelKey) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/SortableList.js");
        h.Open(Tag.BSortable); h.AttrT(Attr.Data("moved"), "sort.moved");
        h.Open(Tag.Ol); h.Class("list sortable"u8); h.Set(Attr.Data("list"), "queue"); h.AttrT(Attr.AriaLabel, labelKey); h.Close(Tag.Ol);
        h.Open(Tag.Span); h.Class("sr-only"u8); h.Set(Attr.Role, "status"); h.Set(Attr.AriaLive, "polite"); h.Close(Tag.Span);
        h.Close(Tag.BSortable);
    }

    public static IComponent Template(string id) => new Compose((ref Html h) =>
    {
        h.Open(Tag.Template); h.Set(Attr.Id, id);
        h.Open(Tag.Li); h.Class("sort-row"u8);
        h.Open(Tag.Div); h.Class("row"u8);
        h.Open(Tag.Button); h.Class("g listen-song"u8); h.Set(Attr.Type, "button");
        h.Open(Tag.Span); h.Class("listen-art"u8); Icon.Write(ref h, Ic.Headphones); h.Open(Tag.Img); h.Set(Attr.Alt, ""); h.Flag(Attr.Hidden); h.Close(Tag.Img); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("listen-names"u8); h.Open(Tag.B); h.Close(Tag.B); h.Open(Tag.Span); h.Close(Tag.Span); h.Close(Tag.Span);
        h.Close(Tag.Button);
        new OverKey("queue.remove", Ic.X) { Data = [("act", "remove")] }.Write(ref h);
        h.Open(Tag.Span); h.Class("sort-grip"u8); h.Set(Attr.Tabindex, "0"); h.Set(Attr.Role, "button"); h.AttrT(Attr.AriaLabel, "queue.move"); h.AttrT(Attr.Title, "queue.move"); Icon.Write(ref h, Ic.Sort); h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Close(Tag.Li);
        h.Close(Tag.Template);
    });
}
