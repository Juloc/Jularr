using System.Globalization;
using Base.Ui;
using Jularr.Web.Pages;

namespace Jularr.Web.Components;

/// <summary>
/// The player of music and audiobooks: the small bar in the frame of every page (<c>BaseAppOptions.FrameBar</c>), the big one (<see cref="Stage"/>, the page <c>/listen</c>) and the panels in which one chooses (<see cref="OverPanel"/>, as over a video and a book).
/// Everything is written here, hidden; the module <c>listen-player.js</c> fills it and plays one <c>audio</c>. It plays a queue of items with a kind; what differs between the kinds is decided in <c>listen-logic.js</c>, and a part that only one
/// kind has says so (<c>data-only</c>).
/// </summary>
public sealed class ListenPlayer : IComponent
{
    private const string ChaptersId = "listen-chapters", QueueId = "listen-queue", SpeedId = "listen-speed", SleepId = "listen-sleep";
    private const string Music = "music", Audiobook = "audiobook";
    private static readonly string[] Speeds = ["0.75", "1", "1.2", "1.25", "1.5", "1.75", "2"];
    private static readonly string[] Words = ["left", "decimal", "chapter", "minutes", "hours", "to_go", "signed_out", "gone", "waking", "failed", "play", "pause", "chapters_of", "sleep_end", "sleep_left", "chapter_end",
        "book", "song", "skipped", "to_album", "to_book", "chapter_back", "chapter_next", "previous", "next", "removed", "go_to", "loading", "repeat_off", "repeat_all", "repeat_one", "not_added", "not_saved"];

    public void Write(ref Html h)
    {
        h.Use("listen-player.css");
        h.Use("listen-player.js");
        h.Use("heart.js");     // the bar's heart and the hearts of a page are painted by one place
        // the bar is what every page has: so a right click on a title opens its menu everywhere
        h.Use("context.css"); h.Use("context.js"); h.Use("c/Menu.js"); h.Use("c/DialogHost.js");
        h.Use("kit.js");      // the filled part of the sliders follows the knob
        h.Open(Tag.Div); h.Class("listen"u8); h.Set(Attr.Data("listen-root"), "");
        // the words the script puts together with the data
        foreach (var name in Words) h.Set(Attr.Data("t-" + name.Replace('_', '-')), h.Plain("listen.js." + name));

        var point = h.Plain("listen.js.decimal");
        Bar(ref h);
        // a panel that another one opens is written after it
        new OverPanel(ChaptersId, "listen.tab.chapters", new Line("muted", "chapters-sum"), new Lines("listen.tab.chapters", "chapters")).Write(ref h);
        new OverPanel(QueueId, "listen.queue", new Compose(static (ref Html w) => SaveQueue(ref w)), new ListenQueue("listen.queue")).Write(ref h);
        new OverPanel(SpeedId, "listen.speed", new OverPicks("listen-speed", "listen.speed", [.. Speeds.Select(speed => new OverPick(speed) { Text = speed.Replace(".", point, StringComparison.Ordinal) + "×", Chosen = speed == "1" })])).Write(ref h);
        new OverPanel(SleepId, "listen.sleep", new OverPicks("listen-sleep", "listen.sleep",
            [new OverPick("off", "listen.sleep.off") { Chosen = true }, new OverPick("chapter", "listen.sleep.chapter"), .. Minutes(h.Plain("listen.sleep.minutes"))])).Write(ref h);

        // what the script copies to fill the lists, so it never builds the markup itself
        h.Open(Tag.Template); h.Set(Attr.Id, "listen-line"); new OverAct("listen.tab.chapters") { Text = "", Note = "" }.Write(ref h); h.Close(Tag.Template);
        ListenQueue.Template("listen-song").Write(ref h);
        Removed(ref h);
        h.Close(Tag.Div);
    }

    private static IEnumerable<OverPick> Minutes(string pattern) =>
        new[] { 5, 10, 15, 30, 45, 60 }.Select(minutes => minutes.ToString(CultureInfo.InvariantCulture)).Select(minutes => new OverPick(minutes) { Text = pattern.Replace("{n}", minutes, StringComparison.Ordinal) });

    // ---- the small bar ----

    private static void Bar(ref Html h)
    {
        h.Open(Tag.Div); h.Class("listen-bar"u8);
        h.Open(Tag.Div); h.Class("listen-row"u8);
        h.Open(Tag.Div); h.Class("listen-open"u8);
        // a phone has no room for more: one tap anywhere on the cover and the names opens the big one
        h.Open(Tag.A); h.Class("listen-tap"u8); h.Set(Attr.Href, ListenPage.Path); h.AttrT(Attr.AriaLabel, "listen.open"); h.Close(Tag.A);
        Cover(ref h, "listen-ring");
        h.Open(Tag.Div); h.Class("g"u8);
        h.Open(Tag.B); h.Class("rn"u8); h.Open(Tag.A); h.Set(Attr.Href, ListenPage.Path); h.Set(Attr.Data("act"), "album"); h.Set(Attr.Data("f"), "chapter"); h.Close(Tag.A); h.Close(Tag.B);
        h.Open(Tag.Span); h.Class("rm"u8); h.Set(Attr.Data("f"), "sub"); h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("listen-keys"u8);
        Keys(ref h, OverKeySize.Usual);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("listen-line muted"u8); Field(ref h, Tag.Span, "elapsed"); Seek(ref h); Field(ref h, Tag.Span, "length"); h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("listen-more"u8);
        Like(ref h);
        Key("listen.speed", Ic.Gauge, "speed", Audiobook, SpeedId).Write(ref h);
        Key("listen.sleep", Ic.Moon, "sleep", Audiobook, SleepId).Write(ref h);
        Key("listen.tab.chapters", Ic.List, "chapters", Audiobook, ChaptersId).Write(ref h);
        Key("listen.queue", "listen-queue", "queue", Music, QueueId).Write(ref h);
        Volume(ref h);
        h.Open(Tag.Span); h.Class("listen-big-key"u8); new OverTool("listen.big", Ic.Expand) { Href = ListenPage.Path }.Write(ref h); h.Close(Tag.Span);
        h.Close(Tag.Div);
        Failed(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    // ---- the big one: the page /listen over the whole window, the cover colouring its ground ----

    /// <summary>The big player, written by the page <see cref="ListenPage"/>. The program of the bar fills it (it finds it by <c>data-listen-page</c>) and plays on; until then, and with nothing to play, it says so.</summary>
    public sealed class Stage : IComponent
    {
        public void Write(ref Html h)
        {
            h.Use("listen-player.css");
            h.Use("listen-player.js");
            h.Open(Tag.Div); h.Class("full-window listen listen-page"u8); h.Set(Attr.Data("listen-page"), ""); h.Set(Attr.Tabindex, "-1"); h.Set(Attr.Role, "region"); h.AttrT(Attr.AriaLabel, "listen.title");
            h.Open(Tag.Div); h.Class("listen-backdrop"u8); h.Set(Attr.AriaHidden, "true"); Picture(ref h); h.Close(Tag.Div);
            h.Open(Tag.Div); h.Class("row listen-top"u8);
            new OverTool("listen.small", Ic.Collapse) { Href = "/", Data = [("back", ""), ("act", "small")] }.Write(ref h);
            h.Open(Tag.Span); h.Class("g center rn muted"u8); h.Set(Attr.Data("f"), "label"); h.Close(Tag.Span);
            new OverTool("listen.to_book", Ic.Info) { Href = "/", Data = [("act", "book")] }.Write(ref h);
            h.Close(Tag.Div);

            h.Open(Tag.Div); h.Class("listen-none"u8); new EmptyState(Ic.Headphones, "listen.none", "listen.none_text", "/library", "listen.none_go", Ic.Library) { Compact = true }.Write(ref h); h.Close(Tag.Div);

            h.Open(Tag.Div); h.Class("listen-stage"u8);
            h.Open(Tag.Div); h.Class("listen-now"u8);
            Cover(ref h, "listen-picture");
            h.Open(Tag.Div); h.Class("row"u8);
            h.Open(Tag.Div); h.Class("g"u8); Field(ref h, Tag.H2, "chapter"); h.Open(Tag.P); h.Class("muted"u8); h.Set(Attr.Data("f"), "title"); h.Close(Tag.P); h.Close(Tag.Div);
            Like(ref h);
            h.Close(Tag.Div);
            h.Close(Tag.Div);

            // the line and all keys: on a wide window one bar over the whole width, as the small bar is
            h.Open(Tag.Div); h.Class("listen-dock"u8);
            Seek(ref h, "rng thick");
            h.Open(Tag.P); h.Class("cluster between muted"u8); Field(ref h, Tag.Span, "elapsed"); Field(ref h, Tag.Span, "to-go"); Field(ref h, Tag.Span, "remaining"); h.Close(Tag.P);
            // three groups: what one does with the song, the way through the songs in the very middle, what comes next and how loud
            h.Open(Tag.Div); h.Class("listen-keys"u8);
            h.Open(Tag.Div); h.Class("cluster listen-group"u8);
            Like(ref h);
            new OverKey("listen.add", Ic.Plus) { Data = [("act", "add"), ("only", Music)] }.Write(ref h);
            Tool("listen.speed", Ic.Gauge, "speed", Audiobook, SpeedId, "speed").Write(ref h);
            Tool("listen.sleep", Ic.Moon, "sleep", Audiobook, SleepId, "sleep").Write(ref h);
            h.Close(Tag.Div);
            h.Open(Tag.Div); h.Class("cluster listen-group"u8); Keys(ref h, OverKeySize.Large); h.Close(Tag.Div);
            h.Open(Tag.Div); h.Class("cluster listen-group"u8);
            Tool("listen.tab.chapters", Ic.List, "chapters", Audiobook, ChaptersId).Write(ref h);
            Tool("listen.queue", "listen-queue", "queue", Music, QueueId).Write(ref h);
            Volume(ref h);
            h.Close(Tag.Div);
            h.Close(Tag.Div);
            Failed(ref h);
            h.Close(Tag.Div);

            // a wide window has the chapters or the queue beside the cover: the kit's panel, held in its place
            Side(ref h, Audiobook, "listen-side-chapters", "listen.tab.chapters", new Lines("listen.tab.chapters", "chapters"));
            Side(ref h, Music, "listen-side-queue", "listen.queue", new Compose(static (ref Html w) => SaveQueue(ref w)), new ListenQueue("listen.queue"));
            h.Close(Tag.Div);
            h.Close(Tag.Div);
        }
    }

    // ---- what both have ----

    private static void Side(ref Html h, string only, string id, string titleKey, params IComponent[] body)
    {
        h.Open(Tag.Div); h.Class("listen-side"u8); h.Set(Attr.Data("only"), only);
        new OverPanel(id, titleKey, body) { Held = true }.Write(ref h);
        h.Close(Tag.Div);
    }

    // the toast of a removed song, filled and shown by the program; its key takes the removal back
    private static void Removed(ref Html h)
    {
        h.Open(Tag.Template); h.Set(Attr.Id, "listen-removed");
        new Toast(new Compose(static (ref Html w) => { w.Open(Tag.Span); w.Set(Attr.Data("f"), "removed"); w.Close(Tag.Span); }), new HintAction(ListenPage.Path, "listen.undo", Post: true)).Write(ref h);
        h.Close(Tag.Template);
    }

    private static void Keys(ref Html h, OverKeySize size)
    {
        Key("listen.shuffle", Ic.Shuffle, "shuffle", Music, pressed: false).Write(ref h);
        Key("listen.chapter_back", Ic.SkipBack, "prev", size: size).Write(ref h);
        Key("listen.back15", "rewind-15", "back", Audiobook, size: size).Write(ref h);
        new OverKey("listen.js.play", "play") { OtherIcon = Ic.Pause, Size = size == OverKeySize.Usual ? OverKeySize.MainInBar : OverKeySize.Main, Data = [("act", "toggle")] }.Write(ref h);
        Key("listen.forward30", "forward-30", "forward", Audiobook, size: size).Write(ref h);
        Key("listen.chapter_next", "skip-forward", "next", size: size).Write(ref h);
        new OverKey("listen.js.repeat_off", Ic.Repeat) { OtherIcon = "repeat-one", Pressed = false, Data = [("act", "repeat"), ("only", Music)] }.Write(ref h);
    }

    private static OverKey Key(string text, string icon, string act, string? only = null, string? opens = null, OverKeySize size = OverKeySize.Usual, bool? pressed = null) =>
        new(text, icon) { Size = size, Opens = opens, Pressed = pressed, Data = only is null ? [("act", act)] : [("act", act), ("only", only)] };

    private static OverTool Tool(string text, string icon, string act, string only, string opens, string? shows = null) =>
        new(text, icon) { Opens = opens, Data = [("act", act), ("only", only)], TextData = shows is null ? [] : [("f", shows)] };

    private static void Like(ref Html h) => new OverKey("listen.like", "heart-line") { OtherIcon = "heart", Pressed = false, Data = [("act", "like"), ("only", Music)] }.Write(ref h);

    private static void Volume(ref Html h)
    {
        h.Open(Tag.Label); h.Class("row listen-volume"u8);
        Icon.Write(ref h, Ic.Volume);
        h.Open(Tag.Input); h.Class("rng"u8); PercentClass.Write(ref h, 100); h.Set(Attr.Type, "range"); h.Set(Attr.Min, "0"); h.Set(Attr.Max, "100"); h.Set(Attr.Value, "100"); h.Set(Attr.Data("act"), "volume"); h.AttrT(Attr.AriaLabel, "listen.volume"); h.Close(Tag.Input);
        h.Close(Tag.Label);
    }

    private static void SaveQueue(ref Html h) => new LinkButton(PlaylistAddPage.Queue(ListenPage.Path), "listen.save_queue", ButtonKind.Neutral) { IconName = Ic.Plus, Dialog = true }.Write(ref h);

    private static void Field(ref Html h, Tag tag, string name) { h.Open(tag); h.Set(Attr.Data("f"), name); h.Close(tag); }

    // the picture lies over the headphones; without one they are to be seen
    private static void Cover(ref Html h, string name) { h.Open(Tag.Span); h.Class(name); Icon.Write(ref h, Ic.Headphones); Picture(ref h); h.Close(Tag.Span); }

    private static void Picture(ref Html h) { h.Open(Tag.Img); h.Set(Attr.Alt, ""); h.Set(Attr.Data("f"), "cover"); h.Flag(Attr.Hidden); h.Close(Tag.Img); }

    private static void Seek(ref Html h, string look = "rng")
    {
        h.Open(Tag.Input); h.Class(look); h.Set(Attr.Type, "range"); h.Set(Attr.Min, "0"); h.Set(Attr.Max, "1000"); h.Set(Attr.Value, "0"); h.Set(Attr.Data("act"), "seek"); h.AttrT(Attr.AriaLabel, "listen.seek"); h.Close(Tag.Input);
    }

    private static void Failed(ref Html h)
    {
        h.Open(Tag.Div); h.Class("listen-error"u8); h.Flag(Attr.Hidden);
        Notice.Danger(new Compose(static (ref Html w) => Field(ref w, Tag.Span, "error")), new OverTool("listen.retry", Ic.Refresh) { Data = [("act", "retry")] }).Write(ref h);
        h.Close(Tag.Div);
    }

    // a line of words the script fills
    private sealed class Line(string name, string field) : IComponent
    {
        public void Write(ref Html h) { h.Open(Tag.P); h.Class(name); h.Set(Attr.Data("f"), field); h.Close(Tag.P); }
    }

    // an empty list the script fills from the template of a line
    private sealed class Lines(string labelKey, string list) : IComponent
    {
        public void Write(ref Html h) { h.Open(Tag.Div); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey); h.Set(Attr.Data("list"), list); h.Close(Tag.Div); }
    }
}
