using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>What a page with cards of started titles adds once: the line over such a card breaks instead of being cut off (<c>Assets/continue-cards.js</c>).</summary>
public static class ContinueCards
{
    public static readonly IComponent Fit = new Compose((ref Html h) =>
    {
        h.Use("continue-cards.css");
        h.Use("continue-cards.js");
    });
}
