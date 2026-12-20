using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Network;
using Jularr.Backend.Logic.Provider;
using Jularr.Integrations.Data.Network;
using Jularr.Integrations.Logic.Common;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Backend.Service.Core
{
    // How a client's requests are routed: which providers they belong to (a request may name its own, a cover does), whether only the code that says so
    // routes (Narō is also an acquisition source, which has its own switch), and what a missing tunnel looks like to the caller.
    internal sealed record ClientRouting(IReadOnlyList<string> Keys, bool ScopedOnly = false, bool FailsAsHttp = false, bool PublicOnly = false);

    // The provider a call is made for, where one client serves two roles (Narō's metadata and Narō's chapters): a request routes by its provider only inside the scope.
    internal static class ProviderRouteScope
    {
        private static readonly AsyncLocal<string?> Current = new();

        public static bool IsActive(string key) => string.Equals(Current.Value, key, StringComparison.OrdinalIgnoreCase);

        public static IDisposable Begin(string key)
        {
            var previous = Current.Value;
            Current.Value = key;
            return new Scope(previous);
        }

        private sealed class Scope(string? previous) : IDisposable
        {
            public void Dispose() => Current.Value = previous;
        }
    }

    // The one place that decides whether a metadata provider is reached through a VPN tunnel. A provider that chose VPN (Providers.UseVpn) is reached only through a verified
    // tunnel, for every caller: the API clients, the covers of its image hosts, its feeds. The media servers (LAN only) never route. Without a tunnel nothing is sent.
    //
    // The choice is read from the table at most every few seconds, not per request, so a page of covers asks it once; Forget makes the next request read it again.
    // One lease serves every request for a while and is replaced as a whole: a connection of the old one ends with its pooled lifetime, and the old lease is released
    // only after the longest call has had its time.
    internal sealed class ProviderRoutes : IDisposable
    {
        private static readonly TimeSpan ChoiceLife = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan RouteLife = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan Grace = TimeSpan.FromMinutes(15);

        private readonly Func<CancellationToken, Task<IReadOnlyDictionary<string, bool>>> _readChoices;
        private readonly Func<CancellationToken, Task<VpnLease?>> _acquire;
        private readonly TimeProvider _time;
        private readonly SemaphoreSlim _choiceGate = new(1, 1);
        private readonly SemaphoreSlim _routeGate = new(1, 1);
        private IReadOnlyDictionary<string, bool>? _choices;
        private long _choicesUntil;
        private long _generation;
        private Route? _route;
        private DateTimeOffset _failedUntil;
        private static readonly TimeSpan FailureLife = TimeSpan.FromSeconds(12);

        public ProviderRoutes(SqlDatabase database, IServiceProvider services, TimeProvider time) : this(ct => ReadChoicesAsync(database, ct),
            async ct => await AcquireAsync(database, services.GetRequiredService<NetworkRoutes>(), ct), time)
        {
        }

        internal ProviderRoutes(Func<CancellationToken, Task<IReadOnlyDictionary<string, bool>>> readChoices, Func<CancellationToken, Task<VpnLease?>> acquire, TimeProvider time)
        {
            _readChoices = readChoices;
            _acquire = acquire;
            _time = time;
        }

        /// <summary>
        /// Whatever writes <c>Providers."UseVpn"</c> must call this after its commit: the choice is cached for a few seconds, and without it a provider just switched to VPN
        /// could still be reached directly until the cache ends. (The writers are the /vpn switches, SetProviderVpnV1 among them, through <see cref="VpnRouteCaches"/>.)
        /// </summary>
        public void Forget()
        {
            // A read that is running now started before this and may carry the old choice: the generation tells it not to keep its answer.
            Interlocked.Increment(ref _generation);
            Volatile.Write(ref _choicesUntil, 0L);
        }

        /// <summary>
        /// A tunnel ended (a profile was stopped or deleted): the choices are read again and the cached route is dropped, so the next call asks for a tunnel again and waits when there is none,
        /// instead of reusing the lease and the pooled connections of the old one. In-flight calls keep theirs until their end. The choices are forgotten first (and at once), the route under its gate.
        /// </summary>
        public async Task ResetAsync()
        {
            Forget();
            await _routeGate.WaitAsync();
            try
            {
                Retire(_route);
                _route = null;
            }
            finally
            {
                _routeGate.Release();
            }
        }

        // Whether a request of these providers must go through the tunnel: any one of them chose VPN. A choice that cannot be read is no choice: the call fails, it never goes direct.
        public async Task<bool> UsesVpnAsync(IReadOnlyList<string> keys, CancellationToken ct)
        {
            if (keys.Count == 0) return false;
            var choices = await ChoicesAsync(ct);
            return keys.Any(key => !NetworkSources.IsLanOnlyProvider(key) && choices.TryGetValue(key, out var useVpn) && useVpn);
        }

        public async Task<HttpMessageInvoker> InvokerAsync(CancellationToken ct)
        {
            await _routeGate.WaitAsync(ct);
            try
            {
                if (_route is { } current && _time.GetUtcNow() < current.Until) return current.Invoker;
                Retire(_route);
                _route = null;

                // No verified tunnel throws TunnelUnavailableException; there is no direct path behind this.
                // Calls that wait while no tunnel could be verified do not each verify again.
                if (_time.GetUtcNow() < _failedUntil) throw new TunnelUnavailableException("vpn_unavailable");
                VpnLease lease;
                try
                {
                    lease = await _acquire(ct) ?? throw new TunnelUnavailableException("vpn_unavailable");
                }
                catch (TunnelUnavailableException)
                {
                    _failedUntil = _time.GetUtcNow() + FailureLife;
                    throw;
                }

                var handler = lease.CreateHandler();
                handler.AllowAutoRedirect = false;
                handler.UseCookies = false;
                _route = new Route(new HttpMessageInvoker(handler, disposeHandler: true), lease, _time.GetUtcNow() + RouteLife);
                return _route.Invoker;
            }
            finally
            {
                _routeGate.Release();
            }
        }

        // A call found its tunnel gone: the next request takes a new lease (or fails, when none is verified).
        public async Task LostAsync(HttpMessageInvoker invoker)
        {
            await _routeGate.WaitAsync();
            try
            {
                if (_route is { } current && current.Invoker == invoker)
                {
                    Retire(current);
                    _route = null;
                }
            }
            finally
            {
                _routeGate.Release();
            }
        }

        private void Retire(Route? route)
        {
            if (route is null) return;
            _ = Task.Delay(Grace, _time).ContinueWith(_ =>
            {
                route.Invoker.Dispose();
                route.Lease.Dispose();
            }, TaskScheduler.Default);
        }

        private async Task<IReadOnlyDictionary<string, bool>> ChoicesAsync(CancellationToken ct)
        {
            if (_choices is { } fresh && _time.GetUtcNow().UtcTicks < Volatile.Read(ref _choicesUntil)) return fresh;
            await _choiceGate.WaitAsync(ct);
            try
            {
                if (_choices is { } again && _time.GetUtcNow().UtcTicks < Volatile.Read(ref _choicesUntil)) return again;
                var generation = Interlocked.Read(ref _generation);
                var read = await _readChoices(ct);
                // Forget (or Reset) ran while the table was being read: this answer may be the old one, so it serves this caller only and is not kept.
                if (generation != Interlocked.Read(ref _generation)) return read;
                _choices = read;
                Volatile.Write(ref _choicesUntil, (_time.GetUtcNow() + ChoiceLife).UtcTicks);
                return read;
            }
            finally
            {
                _choiceGate.Release();
            }
        }

        private static async Task<IReadOnlyDictionary<string, bool>> ReadChoicesAsync(SqlDatabase database, CancellationToken ct)
        {
            await using var sql = new SqlContext(database);
            await sql.BeginAsync(SqlAccessMode.ReadOnly, cancellationToken: ct);
            var rows = await new LogicContext(sql).ReadProviderRoutesAsync(ct);
            return rows.ToDictionary(row => row.Key, row => row.UseVpn, StringComparer.OrdinalIgnoreCase);
        }

        private static async Task<VpnLease?> AcquireAsync(SqlDatabase database, NetworkRoutes routes, CancellationToken ct)
        {
            await using var sql = new SqlContext(database);
            await sql.BeginAsync(SqlAccessMode.ReadWrite, cancellationToken: ct);
            var profiles = await new LogicContext(sql).ReadVpnProfileSecretsAsync(ct);
            return await routes.AcquireAsync(profiles, true, ct);
        }

        public void Dispose()
        {
            _route?.Invoker.Dispose();
            _route?.Lease.Dispose();
            _choiceGate.Dispose();
            _routeGate.Dispose();
        }

        private sealed record Route(HttpMessageInvoker Invoker, VpnLease Lease, DateTimeOffset Until);
    }

    // The last handler before the connection: a request of a provider that chose VPN leaves through the tunnel's own connections instead of the client's direct ones.
    // A missing or lost tunnel ends the request with the reason and nothing is recorded against the provider.
    internal sealed class ProviderRouteHandler(ProviderRoutes routes, ClientRouting routing) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var keys = request.Options.TryGetValue(ProviderRouting.Providers, out var own) ? own : routing.Keys;
            if (keys.Count == 0 || routing.ScopedOnly && !keys.Any(ProviderRouteScope.IsActive))
            {
                return await base.SendAsync(request, cancellationToken);
            }

            bool useVpn;
            try
            {
                useVpn = await routes.UsesVpnAsync(keys, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // A choice that cannot be read is no choice: the call fails as a missing tunnel and never goes direct.
                _ = exception;
                throw Failure(new TunnelUnavailableException("vpn_unavailable"));
            }

            if (!useVpn) return await base.SendAsync(request, cancellationToken);

            // The name is resolved on the far side, so only an address written in the link can be checked here.
            if (routing.PublicOnly && request.RequestUri is { HostNameType: UriHostNameType.IPv4 or UriHostNameType.IPv6 } literal
                && global::System.Net.IPAddress.TryParse(literal.Host.Trim('[', ']'), out var address) && !PublicNetwork.IsPublic(address))
            {
                throw new HttpRequestException("The source address is not public.");
            }

            HttpMessageInvoker invoker;
            try
            {
                invoker = await routes.InvokerAsync(cancellationToken);
            }
            catch (TunnelUnavailableException exception)
            {
                throw Failure(exception);
            }

            try
            {
                return await invoker.SendAsync(request, cancellationToken);
            }
            catch (Exception exception) when (RoutedClients.TunnelLost(exception) is { } lost)
            {
                await routes.LostAsync(invoker);
                throw Failure(lost);
            }
        }

        // A metadata call ends as the service that asked sees every unavailable provider; an image that cannot be fetched stays as it is.
        private Exception Failure(TunnelUnavailableException lost) => routing.FailsAsHttp
            ? new HttpRequestException("The VPN tunnel is not available.", lost)
            : new ServiceUnavailableException("vpn_unavailable", lost);
    }
}
