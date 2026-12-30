using Base.Ui;

namespace Jularr.Frontend.OneProgram;

// The switch JULARR_NEW_PAGES. The pages a person uses (calendar, discover, library, favorites, requests, statistics, a title and what belongs to them)
// are always the new ones, so base runs in the program and is its sign-in. The switch decides about the administration alone: "admin" or "all" serve
// the new one beside the old one; empty or "off" (the default) leave the old one as the only administration. The words that once named single user areas
// are still accepted and do nothing, so an existing setting never stops the start.
public sealed class NewPages
{
    public const string Setting = "JULARR_NEW_PAGES";

    private const string Admin = "admin", All = "all";

    private static readonly IReadOnlySet<string> Words = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Admin, "calendar", "discover", "library", "favorites", "requests", "statistics", "title", All
    };

    private NewPages(bool administration)
    {
        Administration = administration;
    }

    // The new administration is served beside the old one.
    public bool Administration { get; }

    // Throws for a word it does not know, so a typing mistake stops the start instead of quietly leaving the administration off.
    public static NewPages Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            return new NewPages(false);
        }

        var words = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (words.FirstOrDefault(word => !Words.Contains(word)) is { } unknown)
        {
            throw new InvalidOperationException($"{Setting}: unknown word '{unknown}'. Use off, or a comma list of: {string.Join(", ", Words)}.");
        }

        return words.Length == 0
            ? throw new InvalidOperationException($"{Setting}: '{value}' names no area. Use off, or a comma list of: {string.Join(", ", Words)}.")
            : new NewPages(words.Any(word => word.Equals(Admin, StringComparison.OrdinalIgnoreCase) || word.Equals(All, StringComparison.OrdinalIgnoreCase)));
    }

    // Whether a page of the new pages, by its route, belongs to the administration.
    public static bool IsAdministration(string route)
    {
        var segments = route.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments switch
        {
            // the card on base's page of a person
            ["admin", "people", ..] => false,
            ["admin" or "works" or "works-more" or "downloads" or "activity" or "maintenance" or "vpn", ..] => true,
            _ => false
        };
    }

    // Base's host on its own stands in for these old addresses; in the one program they are the old host's (the sign-in ones lead on from there, the
    // old reader still shows the original pages of a PDF). The old player is gone, so base's page of its address serves.
    private static readonly IReadOnlySet<string> OldAddresses = new HashSet<string>(StringComparer.Ordinal) { "/Account/{name}", "/Error/{code?}", "/Read/{id}" };

    public bool Serves(string route) => !OldAddresses.Contains(route) && (Administration || !IsAdministration(route));

    // The old page that stands for a place of the new administration.
    private static readonly IReadOnlyDictionary<string, string> OldPlaces = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["/admin"] = "/Admin",
        ["/activity"] = "/Admin/Queue",
        ["/works"] = "/Admin/Works",
        ["/admin/libraries"] = "/Admin/Library",
        ["/downloads"] = "/Admin/Downloads",
        ["/admin/wanted"] = "/Admin/Wanted",
        ["/admin/search"] = "/Admin/Search",
        ["/admin/sources"] = "/Admin/Acquisition",
        ["/admin/profiles"] = "/Admin/Acquisition/Profiles",
        ["/admin/integrations"] = "/Admin/Providers",
        ["/admin/storage"] = "/Admin/Storage",
        ["/admin/ai"] = "/Admin/Ai",
        ["/admin/requests"] = "/Admin/Requests",
        ["/admin/settings"] = "/Admin/Instance",
        ["/admin/languages"] = "/Admin/Instance/Languages",
        ["/admin/system"] = "/Admin/System"
    };

    // The menu of the new pages: with the new administration off its places lead to the old pages.
    public IReadOnlyList<Place> Places(IReadOnlyList<Place> places) =>
        Administration ? places : [.. places.Select(place => OldPlaces.TryGetValue(place.Path, out var old) ? place with { Path = old, Also = null, KeepsPlace = false } : place)];
}
