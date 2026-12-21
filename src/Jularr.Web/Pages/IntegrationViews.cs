using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>What the pages of the Integrations entry share: its tab row. The metadata providers and the Discover catalogue are pages of this host; the media servers are <see cref="MediaServersPage"/>.</summary>
internal static class IntegrationViews
{
    public const string Providers = "/admin/integrations", Catalog = "/admin/integrations/catalog", Servers = "/admin/integrations/servers";

    public static IComponent Tabs(string current) => new Base.Ui.Tabs("providers.tabs",
        new NavLink(Providers, "providers.tab.providers", current == Providers),
        new NavLink(Servers, "providers.tab.servers", current == Servers),
        new NavLink(Catalog, "providers.tab.catalog", current == Catalog)) { Wrap = true };
}
