using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>What the pages of the Integrations entry share: its tab row. The metadata providers and the Discover catalogue are pages of this host; the media servers still lead to the old host's page.</summary>
internal static class IntegrationViews
{
    public const string Providers = "/admin/integrations", Catalog = "/admin/integrations/catalog";

    public static IComponent Tabs(string current) => new Base.Ui.Tabs("providers.tabs",
        new NavLink(Providers, "providers.tab.providers", current == Providers),
        new NavLink("/Admin/Providers?view=servers", "providers.tab.servers"),
        new NavLink(Catalog, "providers.tab.catalog", current == Catalog)) { Wrap = true };
}
