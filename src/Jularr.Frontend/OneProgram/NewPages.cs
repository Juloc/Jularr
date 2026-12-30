using Base.Ui;

namespace Jularr.Frontend.OneProgram;

// The areas of the new pages that can be switched on one by one.
[Flags]
public enum NewPageAreas
{
    None = 0,
    Admin = 1,
    Calendar = 2,
    Discover = 4,
    Library = 8,
    Favorites = 16,
    Requests = 32,
    Statistics = 64,
    Title = 128,
    All = Admin | Calendar | Discover | Library | Favorites | Requests | Statistics | Title
}

// The switch JULARR_NEW_PAGES. Empty or "off" (the default): the program is the old host alone, and nothing of base is added to it. Else a comma list of
// areas ("all" names every one): base runs in the same process, and the new page of an area that is named is served beside the old pages. Base's own pages
// (sign-in, account, people, settings) are there whenever the switch is on.
public sealed class NewPages
{
    public const string Setting = "JULARR_NEW_PAGES";

    private static readonly IReadOnlyDictionary<string, NewPageAreas> Words = new Dictionary<string, NewPageAreas>(StringComparer.OrdinalIgnoreCase)
    {
        ["admin"] = NewPageAreas.Admin,
        ["calendar"] = NewPageAreas.Calendar,
        ["discover"] = NewPageAreas.Discover,
        ["library"] = NewPageAreas.Library,
        ["favorites"] = NewPageAreas.Favorites,
        ["requests"] = NewPageAreas.Requests,
        ["statistics"] = NewPageAreas.Statistics,
        ["title"] = NewPageAreas.Title,
        ["all"] = NewPageAreas.All
    };

    private NewPages(NewPageAreas areas)
    {
        Areas = areas;
    }

    public static NewPages Off { get; } = new(NewPageAreas.None);

    public NewPageAreas Areas { get; }

    public bool IsOn => Areas != NewPageAreas.None;

    public bool Has(NewPageAreas area) => (Areas & area) != 0;

    // Throws for a word it does not know, so a typing mistake stops the start instead of quietly leaving an area off.
    public static NewPages Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            return Off;
        }

        var areas = NewPageAreas.None;
        foreach (var word in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            areas |= Words.TryGetValue(word, out var area)
                ? area
                : throw new InvalidOperationException($"{Setting}: unknown word '{word}'. Use off, or a comma list of: {string.Join(", ", Words.Keys)}.");
        }

        return areas == NewPageAreas.None ? throw new InvalidOperationException($"{Setting}: '{value}' names no area. Use off, or a comma list of: {string.Join(", ", Words.Keys)}.") : new NewPages(areas);
    }

    private const NewPageAreas Covers = NewPageAreas.Discover | NewPageAreas.Library | NewPageAreas.Favorites | NewPageAreas.Title;

    // The areas a page of the new pages belongs to, by its route; None for a page that is there whenever the switch is on. A page of two areas is there with either.
    public static NewPageAreas AreasOf(string route)
    {
        var segments = route.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return (segments.Length == 0 ? "" : segments[0]) switch
        {
            // the card on base's page of a person
            "admin" when segments is [_, "people", ..] => NewPageAreas.None,
            // the heart, the request and the menu of a cover, and taking them back, belong to every page that shows them
            "favorites" when segments is [_, "heart" or "undo", ..] => Covers,
            "title" when segments is [_, _, "request"] => Covers,
            "title-menu" or "page-menu" or "continue" => Covers,
            "admin" or "works" or "works-more" or "downloads" or "activity" or "maintenance" or "vpn" => NewPageAreas.Admin,
            "calendar" or "calendar-days" => NewPageAreas.Calendar,
            "discover" or "discover-rows" or "discover-online" or "discover-found" => NewPageAreas.Discover,
            "library" or "library-rows" or "games" => NewPageAreas.Library,
            // the play screen is reached from the game files and from a title
            "play" => NewPageAreas.Library | NewPageAreas.Title,
            "favorites" or "favorites-rows" => NewPageAreas.Favorites,
            "requests" or "requests-rows" => NewPageAreas.Requests,
            "statistics" => NewPageAreas.Statistics,
            "title" or "title-similar" or "title-relation" or "person" or "person-part" or "release-part" or "song-heart" => NewPageAreas.Title,
            "watch" or "reader" or "listen" or "playlist-add" or "playlist" or "playlist-edit" or "music-release" => NewPageAreas.All & ~NewPageAreas.Admin,
            // the size of the covers, for every page that shows some
            "media-size" => NewPageAreas.All & ~NewPageAreas.Admin,
            _ => NewPageAreas.None
        };
    }

    // Base's host on its own stands in for these old addresses; in the one program they are the old host's (the sign-in ones lead on from there, the
    // player and the reader are its own).
    private static readonly IReadOnlySet<string> OldAddresses = new HashSet<string>(StringComparer.Ordinal) { "/Account/{name}", "/Error/{code?}", "/Player/{id}", "/Read/{id}" };

    public bool Serves(string route) => !OldAddresses.Contains(route) && AreasOf(route) is var areas && (areas == NewPageAreas.None || Has(areas));

    // The old page that stands for a place of the new menu.
    private static readonly IReadOnlyDictionary<string, string> OldPlaces = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["/discover"] = "/",
        ["/library"] = "/Library",
        ["/calendar"] = "/Calendar",
        ["/favorites"] = "/Favorites",
        ["/requests"] = "/Requests",
        ["/statistics"] = "/Statistics",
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

    // The menu of the new pages: a place of an area that is off leads to the old page, so nobody meets a half finished one. The media under it are not
    // shown then: the old page chooses the medium itself.
    public IReadOnlyList<Place> Places(IReadOnlyList<Place> places) =>
        [.. places.Where(place => Serves(place.Path) || place.Under is null)
            .Select(place => Serves(place.Path) ? place : place with { Path = OldPlaces[place.Path], Also = null, KeepsPlace = false })];
}
