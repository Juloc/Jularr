using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Jularr.Backend.Data.Logic.Network;
using Jularr.Backend.Logic.Network;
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
        public IReadOnlyList<Func<IServiceProvider, DelegatingHandler>> Handlers()
        {
            List<Func<IServiceProvider, DelegatingHandler>> handlers =
            [
                services => new ExternalCallGuard(ExternalCallGuard.IsStrict(services.GetService<IHostEnvironment>()),
                    (ILogger?)services.GetService<ILoggerFactory>()?.CreateLogger<ExternalCallGuard>() ?? NullLogger.Instance)
            ];
            if (Provider is { } provider) handlers.Add(services => new ProviderObservationHandler(services.GetRequiredService<ProviderObservations>(), provider));
            handlers.Add(services => new CallLimitHandler(Limits, services.GetRequiredService<TimeProvider>()));
            return handlers;
        }

        // A provider that chose VPN is reached through its tunnel by the last handler of the registered client; a client over a lease is already on a tunnel and has none.
        public Func<IServiceProvider, DelegatingHandler>? RouteHandler() =>
            Routing is { } routing ? services => new ProviderRouteHandler(services.GetRequiredService<ProviderRoutes>(), routing) : null;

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

    // The VPN profiles read before sources are asked at the same time.
    internal sealed class RouteScope(IReadOnlyList<VpnProfileSecretData> profiles)
    {
        public static readonly RouteScope Direct = new([]);

        public IReadOnlyList<VpnProfileSecretData> Profiles { get; } = profiles;
    }

    internal sealed class TunnelWatch(VpnLease lease) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            try
            {
                return await base.SendAsync(request, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested && !lease.IsUp && RoutedClients.TunnelLost(exception) is null)
            {
                throw new HttpRequestException("The VPN tunnel ended during the call.", new TunnelUnavailableException("vpn_unavailable"));
            }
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
        // The VPN profiles, read once before sources are asked at the same time: a context runs one batch at a time, so the parallel part of a search
        // never reads through it. With no source that chose VPN nothing is read, and a source that did choose it then finds no tunnel and fails closed.
        public async Task<RouteScope> ReadScopeAsync(Jularr.Backend.Infrastructure.Sql.LogicContext context, bool anyVpn, CancellationToken ct) =>
            anyVpn ? new RouteScope(await context.ExecuteBatchAsync((ctx, token) => ctx.ReadVpnProfileSecretsAsync(token), ct)) : RouteScope.Direct;

        // A lease for a caller that builds its own connection (Usenet): null for a direct source, a failure without a tunnel.
        public Task<VpnLease?> AcquireAsync(RouteScope scope, bool useVpn, CancellationToken ct) => routes.AcquireAsync(scope.Profiles, useVpn, ct);

        public async Task<RoutedClient<TClient>> OpenAsync<TClient>(Jularr.Backend.Infrastructure.Sql.LogicContext context, bool useVpn, TClient direct, CancellationToken ct, params object[] with) where TClient : class =>
            await OpenAsync(await ReadScopeAsync(context, useVpn, ct), useVpn, direct, ct, with);

        public async Task<RoutedClient<TClient>> OpenAsync<TClient>(RouteScope scope, bool useVpn, TClient direct, CancellationToken ct, params object[] with) where TClient : class
        {
            if (!useVpn) return new RoutedClient<TClient>(direct, null, null);

            // A route that is chosen and yields no lease is a failure, never the direct client.
            var lease = await routes.AcquireAsync(scope.Profiles, true, ct) ?? throw new TunnelUnavailableException("vpn_unavailable");
            return Create<TClient>(services, lease, with);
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
                foreach (var make in profile.Handlers().Reverse())
                {
                    var handler = make(services);
                    handler.InnerHandler = chain;
                    chain = handler;
                }

                // Outermost: a call that fails while the tunnel is down is the tunnel's failure, whatever the socket said.
                chain = new TunnelWatch(lease) { InnerHandler = chain };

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
