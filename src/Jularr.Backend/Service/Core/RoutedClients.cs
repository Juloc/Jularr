using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Jularr.Integrations.Data.Network;
using Jularr.Integrations.Logic.Common;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jularr.Backend.Service.Core
{
    // How one typed client is built: what ServiceApi.AddClient registers and what a client over a VPN lease needs, so both read the same description.
    internal sealed record ClientProfile(ExternalCallLimits Limits, int? BufferMegabytes, bool Agent, Uri? BaseAddress, string? Provider, bool PublicOnly, ClientRouting? Routing = null)
    {
        // The handler chain, outermost first. No call while the calling service holds its transaction open; a metadata provider's client reports how its requests ended.
        // A provider that chose VPN is reached through its tunnel by the last handler (ProviderRouteHandler); a client over a lease is already on a tunnel and has none.
        public IReadOnlyList<Func<IServiceProvider, DelegatingHandler>> Handlers(bool providerRouting = true)
        {
            List<Func<IServiceProvider, DelegatingHandler>> handlers =
            [
                services => new ExternalCallGuard(ExternalCallGuard.IsStrict(services.GetService<IHostEnvironment>()),
                    (ILogger?)services.GetService<ILoggerFactory>()?.CreateLogger<ExternalCallGuard>() ?? NullLogger.Instance)
            ];
            if (Provider is { } provider) handlers.Add(services => new ProviderObservationHandler(services.GetRequiredService<ProviderObservations>(), provider));
            handlers.Add(services => new CallLimitHandler(Limits, services.GetRequiredService<TimeProvider>()));
            if (providerRouting && Routing is { } routing) handlers.Add(services => new ProviderRouteHandler(services.GetRequiredService<ProviderRoutes>(), routing));
            return handlers;
        }

        // No automatic redirects, cookies or request logs. The call limits own every timeout.
        public void Configure(HttpClient http)
        {
            http.Timeout = Timeout.InfiniteTimeSpan;
            http.BaseAddress = BaseAddress;
            if (BufferMegabytes is { } megabytes) http.MaxResponseContentBufferSize = megabytes * 1024L * 1024;
            if (Agent) http.DefaultRequestHeaders.UserAgent.ParseAdd("Jularr/1.0 (+https://github.com/Juloc/Jularr)");
        }

        public HttpMessageHandler ConfigurePrimary(HttpMessageHandler primary)
        {
            if (primary is SocketsHttpHandler sockets) sockets.ConnectTimeout = Limits.Connect;
            return primary;
        }
    }

    // The profile a typed client was registered with.
    internal sealed class ClientProfile<TClient>(ClientProfile profile) where TClient : class
    {
        public ClientProfile Profile { get; } = profile;
    }

    // A typed client over one lease: its own HttpClient and handler, so a pooled direct connection is never reused for it. Disposing ends the client and then the lease.
    internal sealed class RoutedClient<TClient> : IDisposable where TClient : class
    {
        private readonly HttpClient? _http;
        private readonly VpnLease? _lease;

        internal RoutedClient(TClient client, HttpClient? http, VpnLease? lease)
        {
            Client = client;
            _http = http;
            _lease = lease;
        }

        public TClient Client { get; }

        public void Dispose()
        {
            _http?.Dispose();
            _lease?.Dispose();
        }
    }

    // The one way a source that may use a VPN is reached. Direct sources keep the normal client; a source that chose VPN gets a client whose every connection goes
    // through its tunnel by host name, or no client at all (TunnelUnavailableException): never a direct connection.
    internal sealed class RoutedClients(IServiceProvider services, NetworkRoutes routes)
    {
        private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<Jularr.Backend.Infrastructure.Sql.LogicContext, SemaphoreSlim> Gates = new();

        public async Task<RoutedClient<TClient>> OpenAsync<TClient>(Jularr.Backend.Infrastructure.Sql.LogicContext context, bool useVpn, TClient direct, CancellationToken ct, params object[] with) where TClient : class
        {
            if (!useVpn) return new RoutedClient<TClient>(direct, null, null);

            // Sources of one search ask at the same time; the context reads the profiles for one of them at a time.
            var gate = Gates.GetValue(context, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(ct);
            VpnLease? lease;
            try
            {
                lease = await routes.AcquireAsync(context, true, ct);
            }
            finally
            {
                gate.Release();
            }

            return lease is null ? new RoutedClient<TClient>(direct, null, null) : Create<TClient>(services, lease, with);
        }

        // The typed client over the lease (`with`: constructor arguments that replace the registered ones), with the handler chain the client was registered with. The lease belongs to the result.
        public static RoutedClient<TClient> Create<TClient>(IServiceProvider services, VpnLease lease, params object[] with) where TClient : class
        {
            HttpClient? http = null;
            try
            {
                var profile = services.GetRequiredService<ClientProfile<TClient>>().Profile;
                var primary = lease.CreateHandler();
                primary.AllowAutoRedirect = false;
                primary.UseCookies = false;
                profile.ConfigurePrimary(primary);
                if (profile.PublicOnly)
                {
                    // The name is resolved on the far side, so only an address written in the link can be checked here.
                    var connect = primary.ConnectCallback!;
                    primary.ConnectCallback = (context, ct) => IPAddress.TryParse(context.DnsEndPoint.Host.Trim('[', ']'), out var literal) && !PublicNetwork.IsPublic(literal)
                        ? throw new HttpRequestException("The source address is not public.") : connect(context, ct);
                }

                HttpMessageHandler chain = primary;
                foreach (var make in profile.Handlers(providerRouting: false).Reverse())
                {
                    var handler = make(services);
                    handler.InnerHandler = chain;
                    chain = handler;
                }

                http = new HttpClient(chain, disposeHandler: true);
                profile.Configure(http);
                var client = ActivatorUtilities.CreateInstance<TClient>(services, [http, .. with]);
                return new RoutedClient<TClient>(client, http, lease);
            }
            catch
            {
                http?.Dispose();
                lease.Dispose();
                throw;
            }
        }

        // A tunnel that ended during a call surfaces as an HttpRequestException around the connect callback's failure.
        public static TunnelUnavailableException? TunnelLost(Exception exception)
        {
            for (var current = exception; current is not null; current = current.InnerException)
            {
                if (current is TunnelUnavailableException lost) return lost;
            }

            return null;
        }
    }
}
