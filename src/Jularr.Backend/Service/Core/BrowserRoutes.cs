using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Data.Logic.Network;
using Jularr.Backend.Logic.Instance;
using Jularr.Backend.Logic.Network;
using Jularr.Integrations.Data.Browser;
using Jularr.Integrations.Data.Network;

namespace Jularr.Backend.Service.Core
{
    // Where the source browser's connections leave the host. The browser serves many pages, so the route is asked for every connection: `always` is the
    // second browser of the sources that chose VPN; the first one follows the instance setting BrowserUseVpn. A connection that needs a VPN holds a lease
    // on a verified tunnel for as long as it lasts, reaches its target by host name through it and fails with vpn_unavailable without one: never directly.
    internal sealed class BrowserRoutes(SqlDatabase database, NetworkRoutes routes, bool always) : IBrowserRoute
    {
        public const string VpnBrowserKey = "vpn-browser";

        public long Epoch => routes.Epoch;

        public async Task<bool> RequiresVpnAsync(CancellationToken ct)
        {
            if (always) return true;
            await using var sql = new SqlContext(database);
            await sql.BeginAsync(SqlAccessMode.ReadOnly, cancellationToken: ct);
            return await new LogicContext(sql).ReadBrowserUseVpnAsync(ct);
        }

        public async Task<Stream> ConnectAsync(string host, int port, CancellationToken ct)
        {
            IReadOnlyList<VpnProfileSecretData> profiles;
            await using (var sql = new SqlContext(database))
            {
                await sql.BeginAsync(SqlAccessMode.ReadWrite, cancellationToken: ct);
                profiles = await new LogicContext(sql).ReadVpnProfileSecretsAsync(ct);
            }

            var lease = await routes.AcquireAsync(profiles, true, ct) ?? throw new TunnelUnavailableException("vpn_unavailable");
            try
            {
                return new LeasedStream(await lease.ConnectAsync(host, port, ct), lease);
            }
            catch
            {
                lease.Dispose();
                throw;
            }
        }

        // The connection and the hold on the tunnel end together.
        private sealed class LeasedStream(Stream inner, VpnLease lease) : Stream
        {
            public override bool CanRead => inner.CanRead;
            public override bool CanSeek => false;
            public override bool CanWrite => inner.CanWrite;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() => inner.Flush();
            public override Task FlushAsync(CancellationToken ct) => inner.FlushAsync(ct);
            public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => inner.ReadAsync(buffer, ct);
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => inner.WriteAsync(buffer, ct);

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    inner.Dispose();
                    lease.Dispose();
                }

                base.Dispose(disposing);
            }
        }
    }
}
