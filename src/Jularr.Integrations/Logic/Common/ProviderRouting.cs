namespace Jularr.Integrations.Logic.Common
{
    // Which metadata providers a request belongs to, for a client whose requests do not all belong to one provider (a cover comes from the image host of the
    // provider that named it). The route handler of the Backend reads it: a request of a provider that chose VPN goes through the tunnel only.
    internal static class ProviderRouting
    {
        public static readonly HttpRequestOptionsKey<IReadOnlyList<string>> Providers = new("Jularr.RouteProviders");
    }
}
