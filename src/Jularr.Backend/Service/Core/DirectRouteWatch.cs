using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;

namespace Jularr.Backend.Service.Core
{
    // Long work that runs DIRECT (a Usenet pass, a direct-source download) chose its route once, at its start. This watches the route epoch (NetworkRoutes.Changed, raised by every switch of a
    // source's VPN choice and every profile stop or delete): when it moves and the source's row now says VPN, the work's token is cancelled, so it ends at its next article or chunk and its
    // next pass takes the tunnel or waits. A switch of another source costs a read of the row and nothing else. Short calls (a search, a test, an NZB or torrent file fetch) are not watched:
    // they may finish on the route they started with.
    internal sealed class DirectRouteWatch(NetworkRoutes routes, Func<long, CancellationToken, Task<bool>> needsVpn)
    {
        public DirectRouteWatch(NetworkRoutes routes, SqlDatabase database) : this(routes, (connectionId, ct) => ReadAsync(database, connectionId, ct))
        {
        }

        private static async Task<bool> ReadAsync(SqlDatabase database, long connectionId, CancellationToken ct)
        {
            await using var sql = new SqlContext(database);
            await sql.BeginAsync(SqlAccessMode.ReadOnly, cancellationToken: ct);
            try
            {
                return (await new LogicContext(sql).ReadAcquisitionConnectionAsync(connectionId, ct)).UseVpn;
            }
            catch (KeyNotFoundException)
            {
                return false;
            }
        }

        /// <summary>Starts watching for one direct run of this connection. Dispose it when the run ends.</summary>
        public Scope Begin(long connectionId, CancellationToken ct) => new(routes, needsVpn, connectionId, ct);

        public sealed class Scope : IDisposable
        {
            private readonly CancellationTokenSource _source;

            internal Scope(NetworkRoutes routes, Func<long, CancellationToken, Task<bool>> needsVpn, long connectionId, CancellationToken ct)
            {
                _source = CancellationTokenSource.CreateLinkedTokenSource(ct);
                // The token is taken before the first read: a switch committed before the read is seen by it, one after it raises the epoch.
                var change = routes.ChangeToken;
                _ = Task.Run(() => WatchAsync(routes, needsVpn, connectionId, change));
            }

            /// <summary>Cancelled when the caller's token is, and when the source now needs a VPN.</summary>
            public CancellationToken Token => _source.Token;

            /// <summary>The source now needs a VPN and the run was ended for it.</summary>
            public bool Switched { get; private set; }

            private async Task WatchAsync(NetworkRoutes routes, Func<long, CancellationToken, Task<bool>> needsVpn, long connectionId, CancellationToken change)
            {
                try
                {
                    while (!_source.IsCancellationRequested)
                    {
                        if (await needsVpn(connectionId, _source.Token))
                        {
                            Switched = true;
                            await _source.CancelAsync();
                            return;
                        }

                        using var next = CancellationTokenSource.CreateLinkedTokenSource(change, _source.Token);
                        try
                        {
                            await Task.Delay(Timeout.Infinite, next.Token);
                        }
                        catch (OperationCanceledException)
                        {
                        }

                        change = routes.ChangeToken;
                    }
                }
                catch (Exception) when (_source.IsCancellationRequested)
                {
                }
                catch (Exception)
                {
                    // A choice that cannot be read is no choice: the run ends rather than go on direct.
                    Switched = true;
                    await _source.CancelAsync();
                }
            }

            public void Dispose() => _source.Cancel();
        }
    }
}
