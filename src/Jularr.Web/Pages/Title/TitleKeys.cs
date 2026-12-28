using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>
/// The keys of a title's head as the room allows (<c>Assets/title-page.css</c>): a wide head shows them all, the strong one and the one that asks each with an arrow that folds out other ways to do the same; a narrow one has the strong key, what stands beside it and "More" with the rest.
/// Base's <see cref="MediaHero"/> has one set of keys for every width and no split key, so this is its one action.
/// </summary>
internal sealed class HeadKeys(string name) : IComponent
{
    /// <summary>The strong key and what else its arrow folds out; without a key the one that asks is the strong one.</summary>
    public IComponent? Main { get; init; }
    public MenuItem[] MainWays { get; init; } = [];

    /// <summary>What stands beside the strong key at every width (the trailer, the shuffle key of an album).</summary>
    public IComponent[] Second { get; init; } = [];

    public MediaAsk? Ask { get; init; }
    public MenuItem[] AskWays { get; init; } = [];

    /// <summary>Keys of a wide head.</summary>
    public MenuItem[] Direct { get; init; } = [];

    /// <summary>Keys only a very wide head has the room for; the wide one has them in "More".</summary>
    public MenuItem[] Rest { get; init; } = [];

    /// <summary>The last one: the way to the administration.</summary>
    public MenuItem? Manage { get; init; }

    public void Write(ref Html h)
    {
        var strongAsk = Main is null && Ask is not null;
        if (Main is not null) Split(ref h, Main, MainWays, ButtonKind.Primary, "key-main");
        else if (strongAsk) Split(ref h, new AskKey(Ask!), AskWays, Ask!.Done ? ButtonKind.Neutral : ButtonKind.Primary, "key-main");
        More(ref h, "narrow", [.. MainWays, .. AskWays, .. Direct, .. Rest, .. Manage is { } last ? new[] { last } : []]);
        if (!strongAsk && Ask is { } ask) Split(ref h, new AskKey(ask), AskWays, ButtonKind.Neutral, "key-ask");
        foreach (var key in Second) { h.Open(Tag.Div); h.Class("key-beside"u8); key.Write(ref h); h.Close(Tag.Div); }
        foreach (var line in Direct) Key(ref h, line, "key-direct");
        foreach (var line in Rest) Key(ref h, line, "key-rest");
        if (Manage is { } manage) Key(ref h, manage, "key-direct");
        More(ref h, "wide", Rest);
    }

    private void More(ref Html h, string width, MenuItem[] lines)
    {
        if (lines.Length == 0) return;
        h.Open(Tag.Div); h.Class("row-more"u8); h.Class(width);      // the list opens in the top layer, on a phone as a sheet
        new Menu("media.more", lines) { Kind = ButtonKind.Neutral, AlignStart = true, RowName = name }.Write(ref h);
        h.Close(Tag.Div);
    }

    private static void Key(ref Html h, MenuItem line, string place) { h.Open(Tag.Div); h.Class(place); KeyOf(line, ButtonKind.Neutral).Write(ref h); h.Close(Tag.Div); }

    // a line of the menu as a key
    private static IComponent KeyOf(MenuItem line, ButtonKind kind) => line.Kind == MenuKind.Link ? new LinkButton(line.Target!, line.TextKey!, kind) { IconName = line.IconName, NewTab = line.NewTab, Dialog = line.Dialog }
        : new PostButton(line.Target!, line.TextKey!) { Kind = kind, Mini = false, IconName = line.IconName, Fields = line.Fields ?? [] };

    // base's SplitButton with keys that are links, dialogs and posts of their own; the same markup, so its style and its script (Menu.js) hold
    private static void Split(ref Html h, IComponent main, MenuItem[] ways, ButtonKind kind, string place)
    {
        h.Open(Tag.Div); h.Class(place);
        if (ways.Length == 0) { main.Write(ref h); h.Close(Tag.Div); return; }
        h.Use("c/Menu.js");
        h.Open(Tag.BMenu);
        h.Open(Tag.Div); h.Class("btn-split"u8); h.Class("below"u8);
        main.Write(ref h);
        h.Open(Tag.Details); h.Class("split-wrap"u8);
        h.Open(Tag.Summary); h.Class("btn"u8); h.Class(kind == ButtonKind.Primary ? "go"u8 : "neutral"u8); h.Class("split-more"u8); h.AttrT(Attr.AriaLabel, "common.more_choices"); h.AttrT(Attr.Title, "common.more_choices");
        Icon.WriteSmall(ref h, Ic.Down);
        h.Close(Tag.Summary);
        h.Open(Tag.Div); h.Class("split-pop"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "common.more_choices");
        h.Open(Tag.Div); h.Class("split-lines"u8);
        foreach (var way in ways) KeyOf(way, ButtonKind.Quiet).Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Details);
        h.Close(Tag.Div);
        h.Close(Tag.BMenu);
        h.Close(Tag.Div);
    }
}

/// <summary>The key that asks for a title or for what is missing of it, as base's <see cref="MediaAsk"/> writes it in its own head: after the click it stays, pressed in and as wide as it was.</summary>
internal sealed class AskKey(MediaAsk ask) : IComponent
{
    /// <summary>The words of a title that is looked for now; they have the turning sign its episodes have.</summary>
    public const string Searching = "media.state.searching";

    private static void Sign(ref Html h, string words)
    {
        if (words != Searching) { Icon.WriteSmall(ref h, Ic.Check); return; }
        h.Open(Tag.Span); h.Class("key-search"u8); Icon.WriteSmall(ref h, Ic.Search); h.Close(Tag.Span);
    }

    public void Write(ref Html h)
    {
        var kind = ask.Main ? ButtonKind.Primary : ButtonKind.Neutral;
        if (ask.Done)
        {
            h.Open(Tag.Span); h.Class("btn"u8); h.Class("neutral"u8); h.Class("title-asked"u8); if (ask.Main) h.Class("main"u8);
            h.Open(Tag.Span); Sign(ref h, ask.DoneKey); h.Open(Tag.Span); h.T(ask.DoneKey); h.Close(Tag.Span); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Set(Attr.AriaHidden, "true"); Icon.WriteSmall(ref h, Ic.Plus); h.Open(Tag.Span); h.T(ask.LabelKey); h.Close(Tag.Span); h.Close(Tag.Span);
            h.Close(Tag.Span);
        }
        else if (ask.Href is { } href) new LinkButton(href, ask.LabelKey, kind) { IconName = Ic.Plus, Dialog = true }.Write(ref h);
        else if (ask.Post is { } post) new PostButton(post.Action, ask.LabelKey) { Kind = kind, Mini = false, IconName = Ic.Plus, Fields = post.Fields }.Write(ref h);
    }
}

/// <summary>The head of a title with the styles its keys need.</summary>
internal sealed class TitleKeys(MediaHero hero) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("title-page.css");
        h.Open(Tag.Div); h.Class("title-keys"u8);
        hero.Write(ref h);
        h.Close(Tag.Div);
    }
}
