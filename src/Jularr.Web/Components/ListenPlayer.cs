using Base.Ui;

namespace Jularr.Web.Components;

/// <summary>
/// The player that stands in the frame's bar (<c>BaseAppOptions.FrameBar</c>): the small bar, the big player and its three sheets (chapters, sleep timer, speed). Everything is written here, hidden; the module
/// <c>listen-player.js</c> fills it and plays one <c>audio</c>. It plays a queue of items with a kind, so music uses the same bar later; what differs between the kinds is decided in <c>listen-logic.js</c>.
/// </summary>
public sealed class ListenPlayer : IComponent
{
    public const string ChapterTemplate = "listen-track";

    public void Write(ref Html h)
    {
        h.Use("listen-player.css");
        h.Use("listen-player.js");
        // the bar is what every page has: so a right click on a title opens its menu everywhere
        h.Use("context.css"); h.Use("context.js"); h.Use("c/Menu.js"); h.Use("c/DialogHost.js");
        h.Open(Tag.Div); h.Class("listen"u8); h.Set(Attr.Data("listen-root"), "");
        // the words the script puts together with the data
        foreach (var name in (ReadOnlySpan<string>)["left", "decimal", "chapter", "minutes", "hours", "to_go", "signed_out", "gone", "waking", "failed", "play", "pause", "chapters_of", "sleep_end", "sleep_left", "chapter_end",
            "book", "song", "skipped", "to_album", "to_book", "chapter_back", "chapter_next", "previous", "next", "repeat_off", "repeat_all", "repeat_one", "added", "not_added"])
            h.Set(Attr.Data("t-" + name.Replace('_', '-')), h.Plain("listen.js." + name));

        Bar(ref h);
        Big(ref h);
        Sheet(ref h, "listen-chapters", "listen.tab.chapters", static (ref Html w) =>
        {
            new ListenTrackList("listen.tab.chapters", []) { Id = "listen-chapter-list" }.Write(ref w);
        }, "chapters-sum");
        Sheet(ref h, "listen-sleep", "listen.sleep", static (ref Html w) =>
        {
            w.Open(Tag.Div); w.Class("listen-grid"u8);
            foreach (var minutes in (ReadOnlySpan<int>)[5, 10, 15, 30, 45, 60]) Choice(ref w, "sleep", minutes.ToString(System.Globalization.CultureInfo.InvariantCulture), "listen.sleep.minutes", minutes);
            Choice(ref w, "sleep", "chapter", "listen.sleep.chapter", null, "wide");
            Choice(ref w, "sleep", "off", "listen.sleep.off", null);
            w.Close(Tag.Div);
        });
        Sheet(ref h, "listen-speed", "listen.speed", static (ref Html w) =>
        {
            w.Open(Tag.Div); w.Class("listen-grid"u8);
            foreach (var speed in (ReadOnlySpan<string>)["0.75", "1", "1.2", "1.25", "1.5", "1.75", "2"])
            {
                w.Open(Tag.Button); w.Set(Attr.Type, "button"); w.Class("btn neutral"u8); w.Set(Attr.Data("speed"), speed); w.Set(Attr.Of("aria-pressed"), "false"); w.Text(speed.Replace(".", w.Plain("listen.js.decimal"), StringComparison.Ordinal) + "×"); w.Close(Tag.Button);
            }
            w.Close(Tag.Div);
        });
        Sheet(ref h, "listen-queue", "listen.queue", static (ref Html w) =>
        {
            AddQueueKey(ref w);
            new ListenQueueList("listen.queue") { Id = "listen-queue-list" }.Write(ref w);
        });
        Sheet(ref h, "listen-playlists", "listen.add", static (ref Html w) =>
        {
            w.Open(Tag.Div); w.Class("listen-lists"u8); w.Set(Attr.Id, "listen-playlist-list"); w.Close(Tag.Div);
            w.Open(Tag.Form); w.Class("listen-new"u8); w.Set(Attr.Id, "listen-playlist-new");
            w.Open(Tag.Input); w.Set(Attr.Type, "text"); w.Class("input"u8); w.Set(Attr.Of("name"), "name"); w.Set(Attr.Of("maxlength"), "100"); w.Flag(Attr.Required); w.AttrT(Attr.AriaLabel, "listen.playlist_new"); w.AttrT(Attr.Of("placeholder"), "listen.playlist_new"); w.Close(Tag.Input);
            w.Open(Tag.Button); w.Set(Attr.Type, "submit"); w.Class("btn neutral"u8); w.T("listen.playlist_create"); w.Close(Tag.Button);
            w.Close(Tag.Form);
            w.Open(Tag.P); w.Class("muted"u8); w.Set(Attr.Role, "status"); w.Set(Attr.Data("f"), "added"); w.Close(Tag.P);
        });
        h.Open(Tag.Template); h.Set(Attr.Id, "listen-playlist-line");
        h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("btn neutral listen-list"u8); Icon.Write(ref h, Ic.Music); h.Open(Tag.Span); h.Close(Tag.Span); h.Close(Tag.Button);
        h.Close(Tag.Template);
        ListenTrackList.Template(ChapterTemplate).Write(ref h);
        ListenQueueList.Template("listen-queue-line").Write(ref h);
        h.Close(Tag.Div);
    }

    private static void Bar(ref Html h)
    {
        h.Open(Tag.Div); h.Class("listen-bar"u8);
        h.Open(Tag.Div); h.Class("listen-what"u8);
        h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("listen-open"u8); h.Set(Attr.Data("act"), "open"); h.AttrT(Attr.AriaLabel, "listen.open");
        h.Open(Tag.Span); h.Class("listen-ring"u8); Icon.Write(ref h, Ic.Headphones); h.Open(Tag.Img); h.Set(Attr.Alt, ""); h.Set(Attr.Data("f"), "cover"); h.Flag(Attr.Hidden); h.Close(Tag.Img); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("listen-names"u8);
        Field(ref h, Tag.B, "chapter");
        Field(ref h, Tag.Span, "sub");
        h.Close(Tag.Span);
        h.Close(Tag.Button);
        LikeKey(ref h, "wide-only");
        h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("listen-middle"u8);
        h.Open(Tag.Div); h.Class("listen-keys"u8);
        Key(ref h, "shuffle", "listen.shuffle", Ic.Shuffle, "wide-only", "music");
        Key(ref h, "prev", "listen.chapter_back", Ic.SkipBack, "wide-only");
        Key(ref h, "back", "listen.back15", "rewind-15", null, "audiobook");
        PlayKey(ref h);
        Key(ref h, "forward", "listen.forward30", "forward-30", "wide-only", "audiobook");
        Key(ref h, "next", "listen.chapter_next", "skip-forward", "wide-only");
        RepeatKey(ref h, "wide-only");
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("listen-line"u8);
        Field(ref h, Tag.Span, "elapsed");
        Seek(ref h);
        Field(ref h, Tag.Span, "length");
        h.Close(Tag.Div);
        h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("listen-more"u8);
        SpeedKey(ref h);
        Key(ref h, "sleep", "listen.sleep", Ic.Moon);
        Key(ref h, "chapters", "listen.tab.chapters", Ic.List);
        Key(ref h, "queue", "listen.queue", "listen-queue", null, "music");
        h.Open(Tag.Span); h.Class("listen-volume"u8);
        Icon.Write(ref h, Ic.Volume);
        h.Open(Tag.Input); h.Class("rng"u8); h.Set(Attr.Type, "range"); h.Set(Attr.Min, "0"); h.Set(Attr.Max, "100"); h.Set(Attr.Value, "100"); h.Set(Attr.Data("act"), "volume"); h.AttrT(Attr.AriaLabel, "listen.volume"); h.Close(Tag.Input);
        h.Close(Tag.Span);
        h.Close(Tag.Div);
        ErrorLine(ref h);
        h.Close(Tag.Div);
    }

    private static void Big(ref Html h)
    {
        h.Open(Tag.Dialog); h.Class("listen-big"u8); h.AttrT(Attr.AriaLabel, "listen.title");
        new ListenBackdrop(null, "listen-backdrop").Write(ref h);
        h.Open(Tag.Div); h.Class("listen-top"u8);
        Key(ref h, "close", "listen.close", Ic.Down);
        h.Open(Tag.Span); h.Class("listen-label"u8); h.Set(Attr.Data("f"), "label"); h.T("listen.kind.book"); h.Close(Tag.Span);
        h.Open(Tag.A); h.Class("btn bare listen-book"u8); h.Set(Attr.Href, "/"); h.Set(Attr.Data("act"), "book"); h.AttrT(Attr.AriaLabel, "listen.to_book"); h.Open(Tag.I); h.Set(Attr.Data("only"), "music"); Icon.Write(ref h, Ic.Music); h.Close(Tag.I); h.Open(Tag.I); h.Set(Attr.Data("only"), "audiobook"); Icon.Write(ref h, Ic.Book); h.Close(Tag.I); h.Open(Tag.Span); h.T("listen.to_book"); h.Close(Tag.Span); h.Close(Tag.A);
        h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("listen-stage"u8);
        h.Open(Tag.Div); h.Class("listen-now"u8);
        h.Open(Tag.Span); h.Class("listen-picture"u8); Icon.Write(ref h, Ic.Headphones); h.Open(Tag.Img); h.Set(Attr.Alt, ""); h.Set(Attr.Data("f"), "cover"); h.Flag(Attr.Hidden); h.Close(Tag.Img); h.Close(Tag.Span);    // without a picture the plate and its headphones stay
        h.Open(Tag.Div); h.Class("listen-head"u8);
        h.Open(Tag.Div); h.Class("listen-head-names"u8);
        h.Open(Tag.H2); h.Class("listen-chapter"u8); h.Set(Attr.Data("f"), "chapter"); h.Close(Tag.H2);
        h.Open(Tag.P); h.Class("listen-of"u8); h.Set(Attr.Data("f"), "title"); h.Close(Tag.P);
        h.Close(Tag.Div);
        LikeKey(ref h, "listen-like-big");
        h.Close(Tag.Div);
        Seek(ref h);
        h.Open(Tag.P); h.Class("listen-times"u8); Field(ref h, Tag.Span, "elapsed"); Field(ref h, Tag.Span, "to-go"); Field(ref h, Tag.Span, "remaining"); h.Close(Tag.P);
        h.Open(Tag.Div); h.Class("listen-keys"u8);
        Key(ref h, "shuffle", "listen.shuffle", Ic.Shuffle, null, "music");
        Key(ref h, "prev", "listen.chapter_back", Ic.SkipBack);
        Key(ref h, "back", "listen.back15", "rewind-15", null, "audiobook");
        PlayKey(ref h);
        Key(ref h, "forward", "listen.forward30", "forward-30", null, "audiobook");
        Key(ref h, "next", "listen.chapter_next", "skip-forward");
        RepeatKey(ref h);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("listen-pill"u8);
        SpeedKey(ref h);
        Key(ref h, "sleep", "listen.sleep", Ic.Moon);
        Key(ref h, "chapters", "listen.tab.chapters", Ic.List);
        Key(ref h, "queue", "listen.queue", "listen-queue", null, "music");
        Key(ref h, "add", "listen.add", Ic.Plus, null, "music");
        h.Close(Tag.Div);
        ErrorLine(ref h);
        h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("listen-side"u8);
        h.Open(Tag.Div); h.Class("listen-side-head"u8);
        h.Open(Tag.H2); h.Set(Attr.Data("only"), "audiobook"); h.T("listen.tab.chapters"); h.Close(Tag.H2);
        h.Open(Tag.H2); h.Set(Attr.Data("only"), "music"); h.T("listen.queue"); h.Close(Tag.H2);
        AddQueueKey(ref h);
        SpeedKey(ref h);
        h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("btn bare sm"u8); h.Set(Attr.Data("act"), "sleep"); Icon.Write(ref h, Ic.Moon); h.Open(Tag.Span); h.Set(Attr.Data("f"), "sleep"); h.T("listen.sleep"); h.Close(Tag.Span); h.Close(Tag.Button);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("listen-side-body"u8); h.Set(Attr.Data("only"), "audiobook");
        new ListenTrackList("listen.tab.chapters", []) { Id = "listen-side-list" }.Write(ref h);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("listen-side-body"u8); h.Set(Attr.Data("only"), "music");
        new ListenQueueList("listen.queue") { Id = "listen-side-queue" }.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Dialog);
    }

    private static void LikeKey(ref Html h, string extra)
    {
        h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("btn bare icon-only like-key listen-like"u8); h.Class(extra); h.Set(Attr.Data("act"), "like"); h.Set(Attr.Data("only"), "music");
        h.Set(Attr.Of("aria-pressed"), "false"); h.AttrT(Attr.AriaLabel, "listen.like"); h.AttrT(Attr.Title, "listen.like");
        Icon.Write(ref h, "heart-line"); Icon.Write(ref h, "heart");
        h.Close(Tag.Button);
    }

    private static void AddQueueKey(ref Html h)
    {
        h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("btn neutral sm listen-add-queue"u8); h.Set(Attr.Data("act"), "add-queue"); h.Set(Attr.Data("only"), "music");
        Icon.Write(ref h, Ic.Plus); h.Open(Tag.Span); h.T("listen.playlists"); h.Close(Tag.Span); h.Close(Tag.Button);
    }

    private static void Field(ref Html h, Tag tag, string name)
    {
        h.Open(tag); h.Set(Attr.Data("f"), name); h.Close(tag);
    }

    private static void Seek(ref Html h)
    {
        h.Open(Tag.Input); h.Class("rng"u8); h.Set(Attr.Type, "range"); h.Set(Attr.Min, "0"); h.Set(Attr.Max, "1000"); h.Set(Attr.Value, "0"); h.Set(Attr.Data("act"), "seek"); h.AttrT(Attr.AriaLabel, "listen.seek"); h.Close(Tag.Input);
    }

    private static void RepeatKey(ref Html h, string? extra = null)
    {
        h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("btn bare icon-only listen-repeat"u8); if (extra is not null) h.Class(extra);
        h.Set(Attr.Data("act"), "repeat"); h.Set(Attr.Data("only"), "music"); h.AttrT(Attr.AriaLabel, "listen.js.repeat_off"); Icon.Write(ref h, Ic.Repeat); Icon.Write(ref h, "repeat-one"); h.Close(Tag.Button);
    }

    private static void Key(ref Html h, string act, string labelKey, string icon, string? extra = null, string? only = null)
    {
        h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("btn bare icon-only"u8); if (extra is not null) h.Class(extra); if (only is not null) h.Set(Attr.Data("only"), only);
        h.Set(Attr.Data("act"), act); h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey); Icon.Write(ref h, icon); h.Close(Tag.Button);
    }

    private static void PlayKey(ref Html h)
    {
        h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("btn go icon-only listen-play"u8); h.Set(Attr.Data("act"), "toggle"); h.AttrT(Attr.AriaLabel, "listen.js.play");
        Icon.Write(ref h, "play"); Icon.Write(ref h, Ic.Pause);
        h.Close(Tag.Button);
    }

    private static void SpeedKey(ref Html h)
    {
        h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("btn bare sm listen-speed-key"u8); h.Set(Attr.Data("act"), "speed"); h.AttrT(Attr.AriaLabel, "listen.speed");
        h.Open(Tag.Span); h.Set(Attr.Data("f"), "speed"); h.Text("1×"); h.Close(Tag.Span);
        h.Close(Tag.Button);
    }

    private static void ErrorLine(ref Html h)
    {
        h.Open(Tag.Div); h.Class("listen-error"u8); h.Set(Attr.Role, "alert"); h.Flag(Attr.Hidden);
        Field(ref h, Tag.Span, "error");
        h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("btn neutral sm"u8); h.Set(Attr.Data("act"), "retry"); h.T("listen.retry"); h.Close(Tag.Button);
        h.Close(Tag.Div);
    }

    private static void Choice(ref Html h, string kind, string value, string labelKey, int? minutes, string? extra = null)
    {
        h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("btn neutral"u8); if (extra is not null) h.Class(extra); h.Set(Attr.Data(kind), value); h.Set(Attr.Of("aria-pressed"), "false");
        if (minutes is { } n) h.T(labelKey, ("n", n)); else h.T(labelKey);
        h.Close(Tag.Button);
    }

    private delegate void Body(ref Html h);

    private static void Sheet(ref Html h, string id, string titleKey, Body body, string? sum = null)
    {
        h.Open(Tag.Dialog); h.Class("sheet blocking size-s listen-sheet"u8); h.Set(Attr.Id, id); h.Set(Attr.AriaLabelledBy, id + "-title");
        h.Open(Tag.Div); h.Class("sheet-head"u8);
        // the sum stands at the right of the title's line, and under the title when it does not fit there
        h.Open(Tag.Div); h.Class("listen-titles"u8);
        h.Open(Tag.H2); h.Class("sheet-title"u8); h.Set(Attr.Id, id + "-title"); h.T(titleKey); h.Close(Tag.H2);
        if (sum is not null) { h.Open(Tag.P); h.Class("muted"u8); h.Set(Attr.Data("f"), sum); h.Close(Tag.P); }
        h.Close(Tag.Div);
        Key(ref h, "close-sheet", "listen.close", Ic.X);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("sheet-body"u8); body(ref h); h.Close(Tag.Div);
        h.Close(Tag.Dialog);
    }
}
