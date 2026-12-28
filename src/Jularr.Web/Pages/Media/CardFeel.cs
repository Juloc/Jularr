using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>What a page with cards of titles adds once: the lower part of a card says that it leads to the details, and the size slider moves only what is in the window (<c>Assets/media-cards.css</c>, <c>Assets/size-live.js</c>).</summary>
public static class CardFeel
{
    public static readonly IComponent Here = new Compose((ref Html h) => { h.Use("media-cards.css"); h.Use("size-live.js"); });
}
