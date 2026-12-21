using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>What the pages of the Sources area share: the tab row. Set up, Takeover and Browser are all pages of this host.</summary>
internal static class SourceViews
{
    public const string SetUp = "/admin/sources";
    public const string Takeover = SetUp + "/takeover";
    public const string Browser = SetUp + "/browser";

    /// <summary>The tabs of the Sources area; every page of the area writes this row with its own address as <paramref name="current"/>.</summary>
    public static IComponent Tabs(string current) => new Base.Ui.Tabs("sources.tabs",
        new NavLink(SetUp, "sources.tab.setup", current == SetUp),
        new NavLink(Takeover, "sources.tab.takeover", current == Takeover),
        new NavLink(Browser, "sources.tab.browser", current == Browser)) { Wrap = true };
}
