using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>What the pages of the Quality profiles area share: the addresses and the tab row. The profile list, the editor, Custom formats, Release groups, Quality sizes and Languages are pages of the new host; Release profiles and Tags are pages of the new host too.</summary>
internal static class ProfileViews
{
    public const string Profiles = "/admin/profiles", Languages = "/admin/profiles/languages", Formats = "/admin/profiles/formats", Groups = "/admin/profiles/groups", Sizes = "/admin/profiles/sizes";

    /// <summary>The old host's list of profiles; its tabs are the address parameter <c>tab</c>.</summary>
    public const string OldHome = "/Admin/Acquisition/Profiles";

    /// <summary>The form of a new profile (it asks for the media type when none is given) and of an existing one.</summary>
    public const string New = Profiles + "/new";

    public static string NewFor(Jularr.Backend.Data.Enums.Acquisition.AcquisitionMediaKind kind) => New + "?kind=" + kind;

    public static string Edit(long id) => Profiles + "/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // the words of a backend refusal; a code without words of its own gets the general one
    private static readonly HashSet<string> Codes = ["required", "duplicate_value", "outdated_version", "invalid_transition", "unknown_catalog_value", "unknown_reference", "out_of_range", "mixed_quality_lists", "kind_in_use",
        "default_required", "profile_has_titles", "profile_has_requests", "in_use"];

    public static string ErrorKey(string code) => Codes.Contains(code) ? "pedit.err." + code : "pedit.err.other";

    public static IComponent Tabs(string current) => new Base.Ui.Tabs("profiles.tabs",
        new NavLink(Profiles, "profiles.tab.profiles", current == Profiles),
        new NavLink(Formats, "profiles.tab.formats", current == Formats),
        new NavLink(Groups, "profiles.tab.groups", current == Groups),
        new NavLink(ReleaseProfilesPage.Path, "profiles.tab.releases", current == ReleaseProfilesPage.Path),
        new NavLink(Sizes, "profiles.tab.quality", current == Sizes),
        new NavLink(Languages, "profiles.tab.languages", current == Languages),
        new NavLink(TagsPage.Path, "profiles.tab.tags", current == TagsPage.Path)) { Wrap = true };
}
