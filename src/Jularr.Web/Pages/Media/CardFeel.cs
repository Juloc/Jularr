using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>What a page with cards of titles adds once: the lower part of a card says that it leads to the details, and the size slider moves only what is in the window (<c>Assets/media-cards.css</c>, <c>Assets/size-live.js</c>).</summary>
public static class CardFeel
{
    public static readonly IComponent Here = Of('a');

    /// <summary>DRAFT: the three answers of a card's lower part to the pointer, each a small file of its own; the switcher stands on Discover and in the library.</summary>
    public static IComponent Of(char look) => new Compose((ref Html h) =>
    {
        h.Use("media-cards.css");
        h.Use(look switch { 'b' => "card-feel-b.css", 'c' => "card-feel-c.css", _ => "card-feel-a.css" });
        h.Use("size-live.js");
    });

    public static DraftChoice Draft(PageContext c) => DraftChoice.Read(c, ("karte", "Karte unten", 3));
}
