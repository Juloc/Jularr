using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Logic.Network;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Network
{
    // The writers of the per-source VPN choice. Whatever calls one of them must clear the route caches after its commit (see VpnRouteCaches).
    internal static class VpnSourceLogic
    {
        public static async Task<AcquisitionConnectionType> SetConnectionUseVpnAsync(this LogicContext ctx, ConnectionVpnData data, CancellationToken ct)
        {
            var read = new SqlStatement();
            read.Statement =
                """
                SELECT
                    connection."AcquisitionConnectionTypeId"
                FROM
                    "AcquisitionConnections" AS connection
                WHERE
                    connection."Id" = @Id
                FOR UPDATE;
                """;
            read.Parameters.Add(data);
            var kind = await ctx.ReadOptionalAsync<ConnectionTypeData>(read, ct) ?? throw new DataValidationException(nameof(data.Id), "not_found");

            // A LAN-only client, the torrent engine (always VPN) or a service nothing routes yet has no switch: the database would refuse the LAN-only ones anyway.
            if (!NetworkSources.CanSwitchVpn(kind.AcquisitionConnectionTypeId)) throw new DataValidationException(nameof(data.UseVpn), "lan_only");

            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AcquisitionConnections" AS connection
                SET
                    "UseVpn" = @UseVpn
                WHERE
                    connection."Id" = @Id;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            return kind.AcquisitionConnectionTypeId;
        }

        public static async Task SetProviderUseVpnAsync(this LogicContext ctx, ProviderVpnData data, CancellationToken ct)
        {
            var read = new SqlStatement();
            read.Statement =
                """
                SELECT
                    provider."Key"
                FROM
                    "Providers" AS provider
                WHERE
                    provider."Id" = @Id
                FOR UPDATE;
                """;
            read.Parameters.Add(data);
            var provider = await ctx.ReadOptionalAsync<ProviderKeyData>(read, ct) ?? throw new DataValidationException(nameof(data.Id), "not_found");
            if (NetworkSources.IsLanOnlyProvider(provider.Key)) throw new DataValidationException(nameof(data.UseVpn), "lan_only");

            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Providers" AS provider
                SET
                    "UseVpn" = @UseVpn
                WHERE
                    provider."Id" = @Id;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task SetBrowserUseVpnAsync(this LogicContext ctx, BrowserVpnData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "InstanceSettings" AS settings
                SET
                    "BrowserUseVpn" = @BrowserUseVpn
                WHERE
                    settings."Id" = 1;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1) throw new InvalidOperationException("The instance settings were not found.");
        }

        // The enabled Usenet servers and direct sources with their choice: a client is Vpn when all use it, Direct when none, Mixed otherwise.
        public static Task<IReadOnlyList<SourceVpnData>> ReadSourceVpnAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    connection."AcquisitionConnectionTypeId",
                    connection."UseVpn"
                FROM
                    "AcquisitionConnections" AS connection
                WHERE
                    connection."IsEnabled"
                    AND connection."AcquisitionConnectionTypeId" IN (3, 4, 5, 6, 11)
                LIMIT 1000;
                """;
            return ctx.ReadSql.ReadListAsync<SourceVpnData>(sql, ct);
        }
    }
}
