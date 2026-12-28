using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>What a page with cards of titles adds once: the lower part of a card says that it leads to the details, the size slider is held smooth, and a right click opens the title's own menu (<c>Assets/media-cards.css</c>, <c>size-hold.js</c>, <c>context.js</c>).</summary>
public static class CardFeel
{
    public static readonly IComponent Here = new Compose((ref Html h) => { h.Use("media-cards.css"); h.Use("size-hold.js"); h.Use("context.js"); h.Use("c/Menu.js"); h.Use("c/DialogHost.js"); });
}
