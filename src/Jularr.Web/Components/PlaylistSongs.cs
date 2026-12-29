using Base.Ui;

namespace Jularr.Web.Components;

/// <summary>One song of a playlist's rows. <paramref name="Key"/> is what the row is moved and removed by.</summary>
public sealed record PlaylistSongRow(long Key, long Unit, string Name, string Line, string? Cover, string? Length, string HeartDoor, bool Liked, MenuItem[] Menu);

/// <summary>
/// The songs of a playlist as raised rows (base's sortable list, as the queue of the player has them): cover, the song as the one key of the row (it plays from there on, by the form <paramref name="playForm"/>), length,
/// heart, menu and, where the order is the person's own (<paramref name="sorted"/>), the grip.
/// </summary>
public sealed class PlaylistSongs(string listId, string playForm, bool sorted, string here, IReadOnlyList<PlaylistSongRow> rows) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/SortableList.js"); h.Use("listen-player.css"); h.Use("context.css"); h.Use("context.js"); h.Use("c/Menu.js"); h.Use("playlist.js");
        h.Open(Tag.BSortable); h.AttrT(Attr.Data("moved"), "sort.moved");
        h.Open(Tag.Ol); h.Class("list sortable"u8); h.Set(Attr.Id, listId); h.AttrT(Attr.AriaLabel, "playlist.songs");
        foreach (var row in rows)
        {
            h.Open(Tag.Li); h.Class("sort-row"u8); h.Set(Attr.Data("key"), row.Key.ToString(System.Globalization.CultureInfo.InvariantCulture));
            // the pager knows a row by its id and adds only those it does not hold
            h.Set(Attr.Id, "s" + row.Key.ToString(System.Globalization.CultureInfo.InvariantCulture));
            h.Open(Tag.Div); h.Class("row"u8);
            (row.Cover is { } cover ? new CoverThumb(cover) { Square = true, Sign = Ic.Music } : CoverThumb.Without(Ic.Music, square: true)).Write(ref h);
            h.Open(Tag.Button); h.Class("g listen-song"u8); h.Set(Attr.Type, "submit"); h.Set(Attr.FormId, playForm); h.Set(Attr.Data("song"), row.Unit.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Set(Attr.NameOf, "start"); h.Set(Attr.Value, row.Unit.ToString(System.Globalization.CultureInfo.InvariantCulture));
            h.Open(Tag.Span); h.Class("rn"u8); h.Text(row.Name); h.Close(Tag.Span); h.Open(Tag.Span); h.Class("rm"u8); h.Text(row.Line); h.Close(Tag.Span);
            h.Close(Tag.Button);
            if (row.Length is not null) new OnlyWide(new Compose((ref Html w) => { w.Open(Tag.Span); w.Class("muted nowrap"u8); w.Text(row.Length); w.Close(Tag.Span); })).Write(ref h);
            // a phone has no room for the heart beside the menu: its menu has it
            new OnlyWide(new PostButton(row.HeartDoor, row.Liked ? "listen.unlike" : "listen.like")
            {
                IconName = row.Liked ? "heart" : Ic.HeartLine, IconOnly = true, Mini = true, Kind = ButtonKind.Neutral, Fields = [(MediaHeart.Field, row.Liked ? "false" : "true"), ("back", here)],
            }).Write(ref h);
            // the key is a button, so the list takes no press on it for a drag
            new OverKey("media.episode.menu", Ic.More) { Data = [("act", "more")] }.Write(ref h);
            if (sorted) { h.Open(Tag.Span); h.Class("sort-grip"u8); h.Set(Attr.Tabindex, "0"); h.Set(Attr.Role, "button"); h.AttrT(Attr.AriaLabel, "queue.move"); h.AttrT(Attr.Title, "queue.move"); Icon.Write(ref h, Ic.Sort); h.Close(Tag.Span); }
            h.Close(Tag.Div);
            new Menu("media.episode.menu", row.Menu).Write(ref h);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ol);
        h.Open(Tag.Span); h.Class("sr-only"u8); h.Set(Attr.Role, "status"); h.Set(Attr.AriaLive, "polite"); h.Close(Tag.Span);
        h.Close(Tag.BSortable);
    }
}
