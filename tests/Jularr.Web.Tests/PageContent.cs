namespace Jularr.Web.Tests;

/// <summary>What a page itself shows: the player of music lies hidden in the frame of every page and carries a notice, menus and keys of its own (Components/ListenPlayer.cs).</summary>
internal static class PageContent
{
    public static string Of(string body)
    {
        var from = body.IndexOf("<main", StringComparison.Ordinal);
        var to = body.IndexOf("</main>", StringComparison.Ordinal);
        Assert.True(from >= 0 && to > from, "The page has no main part.");
        return body[from..to];
    }
}
