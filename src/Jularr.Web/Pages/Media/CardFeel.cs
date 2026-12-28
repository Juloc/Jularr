using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>What a page with cards of titles adds once: each part of a card answers the pointer for itself, and the size slider moves only what is in the window (<c>Assets/media-cards.css</c>, <c>Assets/size-live.js</c>).</summary>
public static class CardFeel
{
    public static readonly IComponent Here = new Compose((ref Html h) =>
    {
        h.Use("media-cards.css");
        h.Use("size-live.js");
    });
}
