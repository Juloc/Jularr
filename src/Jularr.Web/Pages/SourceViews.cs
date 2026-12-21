using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>What the pages of the Sources area share: the tab row. Set up is a page of this host; Takeover still leads to the old host's page until it is rebuilt.</summary>
internal static class SourceViews
{
    public const string SetUp = "/admin/sources";
    public const string Browser = "/admin/sources/browser";

    /// <summary>The tabs of the Sources area; every page of the area writes this row with its own address as <paramref name="current"/>.</summary>
    public static IComponent Tabs(string current) => new Base.Ui.Tabs("sources.tabs",
        new NavLink(SetUp, "sources.tab.setup", current == SetUp),
        new NavLink("/Admin/Acquisition/Takeover", "sources.tab.takeover"),
        new NavLink(Browser, "sources.tab.browser", current == Browser)) { Wrap = true };
}
