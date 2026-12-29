using Base.Ui;

namespace Jularr.Web.Components;

/// <summary>
/// The songs that come next, in the order the person gives them: the rows of a <see cref="SortableList"/> that the player's program fills (a row in <see cref="Template"/>) and hears about (<c>sorted</c>: <c>detail.key</c> moved before
/// <c>detail.before</c>, null: to the end). A row is a card as a track of an album: the cover, the song and its artist as one key that plays it, its length, its "⋯" (also the right click and the long press) and the grip.
/// </summary>
public sealed class ListenQueue(string labelKey) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/SortableList.js");
        h.Use("c/CoverThumb.css");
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
        h.Open(Tag.Span); h.Class("cover-thumb"u8); h.Set(Attr.AriaHidden, "true"); h.Open(Tag.Img); h.Class("cover-img"u8); h.Set(Attr.Alt, ""); h.Close(Tag.Img); h.Close(Tag.Span);
        h.Open(Tag.Button); h.Class("g listen-song"u8); h.Set(Attr.Type, "button");
        h.Open(Tag.Span); h.Class("rn"u8); h.Close(Tag.Span); h.Open(Tag.Span); h.Class("rm"u8); h.Close(Tag.Span);
        h.Close(Tag.Button);
        h.Open(Tag.Span); h.Class("muted nowrap"u8); h.Close(Tag.Span);
        // the key is a button, so the list takes no press on it for a drag; it opens the row's menu as the right click does (context.js)
        new OverKey("media.episode.menu", Ic.More) { Data = [("act", "more")] }.Write(ref h);
        h.Open(Tag.Span); h.Class("sort-grip"u8); h.Set(Attr.Tabindex, "0"); h.Set(Attr.Role, "button"); h.AttrT(Attr.AriaLabel, "queue.move"); h.AttrT(Attr.Title, "queue.move"); Icon.Write(ref h, Ic.Sort); h.Close(Tag.Span);
        h.Close(Tag.Div);
        // the menu stands beside the row, not in it: context.js then takes it, not the menu of the album its link names
        new Menu("media.episode.menu",
            MenuItem.Link("listen.to_album", "/", Ic.Music),
            MenuItem.Link("listen.add", Jularr.Web.Pages.PlaylistAddPage.Path, Ic.Plus, dialog: true),
            MenuItem.Submit("queue.remove", "queue-act", "remove", Ic.X)).Write(ref h);
        h.Close(Tag.Li);
        h.Close(Tag.Template);
    });
}
