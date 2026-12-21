using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>What the pages of the Quality profiles area share: the addresses and the tab row. The profile list and the Languages tab are pages of the new host; the other tabs and the editor still lead to the old host's page until they are rebuilt.</summary>
internal static class ProfileViews
{
    public const string Profiles = "/admin/profiles", Languages = "/admin/profiles/languages", Formats = "/admin/profiles/formats", Groups = "/admin/profiles/groups";

    /// <summary>The old host's list of profiles; its tabs are the address parameter <c>tab</c>.</summary>
    public const string OldHome = "/Admin/Acquisition/Profiles";

    /// <summary>The old host's editor of one profile.</summary>
    public static string OldEditor(long id) => OldHome + "/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The old host's address that opens its question for the media type of a new profile.</summary>
    public const string OldNew = OldHome + "?new=profile";

    public static IComponent Tabs(string current) => new Base.Ui.Tabs("profiles.tabs",
        new NavLink(Profiles, "profiles.tab.profiles", current == Profiles),
        new NavLink(Formats, "profiles.tab.formats", current == Formats),
        new NavLink(Groups, "profiles.tab.groups", current == Groups),
        new NavLink(OldHome + "?tab=releases", "profiles.tab.releases"),
        new NavLink(OldHome + "?tab=quality", "profiles.tab.quality"),
        new NavLink(Languages, "profiles.tab.languages", current == Languages),
        new NavLink(OldHome + "?tab=releases#tags", "profiles.tab.tags")) { Wrap = true };
}
