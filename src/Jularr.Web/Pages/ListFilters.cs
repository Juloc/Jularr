using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>What the lists filtered with base's <see cref="FilterBar"/> share: the chosen values of a repeated name of the address and the state "no matches".</summary>
internal static class ListFilters
{
    /// <summary>The values of <paramref name="name"/> in the address that the page offers, each once and in the order of <paramref name="offered"/>; anything else is ignored.</summary>
    public static string[] Chosen(PageContext c, string name, IEnumerable<string> offered)
    {
        var given = c.QueryAll(name);
        return given.Length == 0 ? [] : [.. offered.Where(x => given.Contains(x))];
    }

    /// <summary>The address of <paramref name="path"/> with these names and values, a name once per value; a value that is null or empty is left out.</summary>
    public static string Address(string path, IEnumerable<(string Name, string? Value)> parts)
    {
        var query = string.Join('&', parts.Where(x => !string.IsNullOrEmpty(x.Value)).Select(x => x.Name + "=" + Uri.EscapeDataString(x.Value!)));
        return query.Length == 0 ? path : path + "?" + query;
    }

    /// <summary>Nothing matches what is searched and chosen: the bar stays above, this says so and leads to the list without them.</summary>
    public static IComponent NoMatches(string reset) => new EmptyState(Ic.Search, "filters.none", actionHref: reset, actionKey: "filters.reset", actionIcon: Ic.X);
}
