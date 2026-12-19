using Jularr.Integrations.Logic.Browser;

namespace Jularr.Backend.Service.Core
{
    // The one place that clears what remembers where a source is reached. A writer of a source's VPN choice, or of what a VPN source needs (a profile stopped or deleted),
    // calls one of these in the SAME request, after its commit: the next call of that source then asks the database and the tunnel again, and goes through the tunnel or waits,
    // never over a route that was cached for the old choice.
    //
    // What caches the choice: ProviderRoutes (the providers' choices and the lease with its pooled connections) and the source browser (the connections its proxy keeps open).
    // Indexers, Usenet servers and direct sources read their row for every call, and a lease is taken per call, so they have nothing to clear.
    internal sealed class VpnRouteCaches(ProviderRoutes providers, Func<Task> resetBrowser, Func<Task> resetVpnBrowser)
    {
        public VpnRouteCaches(ProviderRoutes providers, SourceBrowser browser, SourceBrowser vpnBrowser) : this(providers, browser.ResetConnectionsAsync, vpnBrowser.ResetConnectionsAsync)
        {
        }

        /// <summary>A connection's or a provider's choice changed.</summary>
        public Task SourceChangedAsync(bool browserSource = false)
        {
            providers.Forget();
            // Anna's Archive pages open in the first browser when the source goes direct: what stays open there must not outlive a switch to VPN.
            return browserSource ? resetBrowser() : Task.CompletedTask;
        }

        /// <summary>The source browser's own choice changed: no open direct connection of it survives.</summary>
        public async Task BrowserChangedAsync()
        {
            providers.Forget();
            await resetBrowser();
        }

        /// <summary>A VPN profile was stopped or deleted: the cached route and every open connection of the browsers are dropped.</summary>
        public async Task TunnelEndedAsync()
        {
            providers.Reset();
            await resetBrowser();
            await resetVpnBrowser();
        }
    }
}
