using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>What a page with cards of started titles (<see cref="MediaCards.Started"/>) adds once: their look (<c>Assets/continue-cards.css</c>).</summary>
public static class ContinueCards
{
    public static readonly IComponent Style = new Compose((ref Html h) => h.Use("continue-cards.css"));
}
