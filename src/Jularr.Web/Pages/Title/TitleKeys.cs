using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>
/// The head of a title with its keys as the room allows: a wide head shows the trailer, the mark and, last, the way to the administration at once, a narrow one keeps them in "More" (<c>Assets/title-page.css</c>). Base's <see cref="MediaHero"/> has one set of keys for every width.
/// </summary>
/// <param name="direct">How many of the menu's first lines a wide head shows itself, as a key or behind the arrow of one.</param>
/// <param name="manages">The menu's last line is the way to the administration, a key too.</param>
internal sealed class TitleKeys(MediaHero hero, int direct, bool manages) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("title-page.css");
        h.Open(Tag.Div); h.Class("title-keys"u8); h.Class("direct-" + direct.ToString(System.Globalization.CultureInfo.InvariantCulture)); if (manages) h.Class("manages"u8);
        if (hero.MenuItems.Length == direct + (manages ? 1 : 0)) h.Class("all-direct"u8);
        foreach (var arrow in hero.Actions.OfType<KeyArrow>()) h.Class(arrow.OfAsk ? "ask-split"u8 : "main-split"u8);
        hero.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>The keys a wide head shows beside the strong one; <paramref name="place"/>: "rest" for the ones only a very wide head has the room for, "manage" for the last one.</summary>
internal sealed class DirectKeys(IComponent[] keys, string? place = null) : IComponent
{
    public void Write(ref Html h)
    {
        if (keys.Length == 0) return;
        h.Open(Tag.Div); h.Class("title-direct"u8); if (place is not null) h.Class(place);
        foreach (var key in keys) key.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>The arrow joined to a key of a wide head, with other ways to do the same: from the start beside "Continue", with wishes or by hand beside "Request". A narrow head has the lines in "More".</summary>
/// <param name="ofAsk">It belongs to the quiet key that asks for what is missing, else to the strong one.</param>
internal sealed class KeyArrow(MenuItem[] lines, bool ofAsk) : IComponent
{
    public bool OfAsk => ofAsk;

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("title-arrow"u8); if (ofAsk) h.Class("of-ask"u8);
        new Menu("common.more_choices", lines) { IconName = Ic.Down, Kind = ofAsk ? ButtonKind.Neutral : ButtonKind.Primary, AlignStart = true }.Write(ref h);
        h.Close(Tag.Div);
    }
}
