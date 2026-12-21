using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>What the pages of the Sources area share: the tab row. Set up is a page of this host; Takeover and Browser still lead to the old host's pages until they are rebuilt.</summary>
internal static class SourceViews
{
    public const string SetUp = "/admin/sources";

    /// <summary>The tabs of the Sources area; every page of the area writes this row with its own address as <paramref name="current"/>.</summary>
    public static IComponent Tabs(string current) => new Base.Ui.Tabs("sources.tabs",
        new NavLink(SetUp, "sources.tab.setup", current == SetUp),
        new NavLink("/Admin/Acquisition/Takeover", "sources.tab.takeover"),
        new NavLink("/Admin/Browser", "sources.tab.browser")) { Wrap = true };
}
