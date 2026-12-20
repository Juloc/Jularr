using Jularr.Integrations.Logic.Browser;
using Microsoft.Extensions.Logging;

namespace Jularr.Backend.Service.Core
{
    // The one place that clears what remembers where a source is reached. A writer of a source's VPN choice, or of what a VPN source needs (a profile stopped or deleted),
    // calls one of these in the SAME request, after its commit: the next call of that source then asks the database and the tunnel again, and goes through the tunnel or waits,
    // never over a route that was cached for the old choice.
    //
    // What caches the choice: ProviderRoutes (the providers' choices and the lease with its pooled connections) and the source browser (the connections its proxy keeps open). Every clear
    // also raises the route epoch (NetworkRoutes.Changed), which work that runs for a long time on an earlier choice watches: a Usenet pass, a direct download, a browser connection about to dial.
    // Indexers, Usenet servers and direct sources read their row for every call and take a lease per call, so a short call (a search, a test, an NZB or torrent file fetch) that is already
    // running may finish on the route it started with; the next one reads the new choice.
    //
    // The commit is done when these run: nothing here may fail the request. The choices are forgotten first, and a failed reset of a browser is logged, not thrown.
    internal sealed class VpnRouteCaches(ProviderRoutes providers, NetworkRoutes routes, Func<Task> resetBrowser, Func<Task> resetVpnBrowser, ILogger? logger = null)
    {
        public VpnRouteCaches(ProviderRoutes providers, NetworkRoutes routes, SourceBrowser browser, SourceBrowser vpnBrowser, ILogger<VpnRouteCaches> logger)
            : this(providers, routes, browser.ResetConnectionsAsync, vpnBrowser.ResetConnectionsAsync, logger)
        {
        }

        /// <summary>A connection's or a provider's choice changed.</summary>
        public async Task SourceChangedAsync(bool browserSource = false)
        {
            providers.Forget();
            routes.Changed();
            // Anna's Archive pages open in the first browser when the source goes direct: what stays open there must not outlive a switch to VPN.
            if (browserSource) await SafelyAsync(resetBrowser, "browser");
        }

        /// <summary>The source browser's own choice changed: no open direct connection of it survives.</summary>
        public async Task BrowserChangedAsync()
        {
            providers.Forget();
            routes.Changed();
            await SafelyAsync(resetBrowser, "browser");
        }

        /// <summary>A VPN profile was stopped or deleted: the cached route and every open connection of the browsers are dropped.</summary>
        public async Task TunnelEndedAsync()
        {
            providers.Forget();
            routes.Changed();
            await SafelyAsync(providers.ResetAsync, "provider route");
            await SafelyAsync(resetBrowser, "browser");
            await SafelyAsync(resetVpnBrowser, "VPN browser");
        }

        private async Task SafelyAsync(Func<Task> clear, string what)
        {
            try
            {
                await clear();
            }
            catch (Exception exception)
            {
                logger?.LogWarning(exception, "Clearing the {What} after a VPN change failed; the next call reads the new choice anyway.", what);
            }
        }
    }
}
