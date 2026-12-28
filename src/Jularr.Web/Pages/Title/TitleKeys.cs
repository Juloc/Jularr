using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>
/// The head of a title with its keys as the room allows: a wide head shows the trailer, the mark and the way to the administration at once, a narrow one keeps them in "More" (<c>Assets/title-page.css</c>). Base's <see cref="MediaHero"/> has one set of keys for every width.
/// </summary>
/// <param name="look">DRAFT: which of the three looks the owner chooses from.</param>
/// <param name="direct">How many of the menu's first lines stand as keys too.</param>
internal sealed class TitleKeys(MediaHero hero, char look, int direct) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("title-page.css");
        h.Open(Tag.Div); h.Class("title-keys"u8); h.Class("look-" + look); h.Class("direct-" + direct.ToString(System.Globalization.CultureInfo.InvariantCulture)); if (hero.MenuItems.Length == direct) h.Class("all-direct"u8);
        hero.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>The keys a wide head shows beside the strong one; <paramref name="rest"/>: the ones only a very wide one has the room for.</summary>
internal sealed class DirectKeys(IComponent[] keys, bool rest = false) : IComponent
{
    public void Write(ref Html h)
    {
        if (keys.Length == 0) return;
        h.Open(Tag.Div); h.Class("title-direct"u8); if (rest) h.Class("rest"u8);
        foreach (var key in keys) key.Write(ref h);
        h.Close(Tag.Div);
    }
}
