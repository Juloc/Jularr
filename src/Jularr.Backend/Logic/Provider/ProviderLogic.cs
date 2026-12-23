using System.Security;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Provider;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Provider
{
    internal static class ProviderLogic
    {
        // Which providers are reached through a VPN tunnel.
        public static async Task<IReadOnlyList<ProviderRouteData>> ReadProviderRoutesAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    provider."Key",
                    provider."UseVpn"
                FROM
                    "Providers" AS provider
                ORDER BY
                    provider."Id"
                LIMIT 100;
                """;
            return await ctx.ReadSql.ReadListAsync<ProviderRouteData>(sql, ct);
        }

        public static async Task UpdateProviderAsync(this LogicContext ctx, ProviderUpdateData data, CancellationToken ct)
        {
            // Change the registry flag only.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Providers" AS provider
                SET
                    "IsEnabled" = @IsEnabled
                WHERE
                    provider."Id" = @Id
                    AND provider."IsEnabled" = @ExpectedIsEnabled;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new DataValidationException(nameof(data.IsEnabled), "invalid_transition");
            }
        }

        public static async Task EnableProviderAsync(this LogicContext ctx, string providerKey, CancellationToken ct)
        {
            // Turning on is idempotent.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Providers" AS provider
                SET
                    "IsEnabled" = TRUE
                WHERE
                    provider."Key" = @ProviderKey
                    AND NOT provider."IsEnabled";
                """;
            sql.Parameters.Add(new ProviderParameters(providerKey));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task<ProviderData> ReadEnabledProviderAsync(this LogicContext ctx, ProviderParameters parameters, CancellationToken ct)
        {
            // Hold configuration through completion.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    provider."Id"
                FROM
                    "Providers" AS provider
                WHERE
                    provider."Key" = @ProviderKey
                    AND provider."IsEnabled" = TRUE
                FOR SHARE OF
                    provider;
                """;
            sql.Parameters.Add(parameters);

            var provider = await ctx.ReadOptionalAsync<ProviderData>(sql, ct);
            return provider ?? throw new SecurityException("The provider is unavailable.");
        }

        public static async Task SaveProviderSecretAsync(this LogicContext ctx, ProviderSecretData data, CancellationToken ct)
        {
            // An empty secret removes the credential.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Providers" AS provider
                SET
                    "ProtectedSecret" = @ProtectedSecret,
                    "ExternalId" = COALESCE(@ExternalId, provider."ExternalId")
                WHERE
                    provider."Id" = @Id;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new KeyNotFoundException("The provider was not found.");
            }
        }

        // Whether a provider is switched on; one that has no row is off.
        public static async Task<bool> IsProviderEnabledAsync(this LogicContext ctx, ProviderParameters parameters, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    provider."Id"
                FROM
                    "Providers" AS provider
                WHERE
                    provider."Key" = @ProviderKey
                    AND provider."IsEnabled";
                """;
            sql.Parameters.Add(parameters);
            return (await ctx.ReadSql.ReadListAsync<ProviderData>(sql, ct)).Count > 0;
        }

        // How a provider's scheduled read ended: when it last succeeded, and since the last success when it failed.
        public static Task<int> SaveProviderRunAsync(this LogicContext ctx, ProviderRunData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Providers"
                SET
                    "SyncedAt" = CASE WHEN @Succeeded THEN now() ELSE "SyncedAt" END,
                    "SyncFailedAt" = CASE WHEN @Succeeded THEN NULL ELSE now() END
                WHERE
                    "Key" = @ProviderKey;
                """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static Task<ProviderCredentialData?> ReadProviderCredentialAsync(this LogicContext ctx, ProviderParameters parameters, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    provider."Id",
                    provider."IsEnabled",
                    provider."ProtectedSecret",
                    provider."ExternalId"
                FROM
                    "Providers" AS provider
                WHERE
                    provider."Key" = @ProviderKey;
                """;
            sql.Parameters.Add(parameters);
            return ctx.ReadSql.ReadOptionalAsync<ProviderCredentialData>(sql, ct);
        }

        // A provider address ends in a slash, may carry a reverse-proxy path, never a query or fragment.
        public static Uri ServerAddress(string baseUrl, string field)
        {
            var address = new Uri(baseUrl.TrimEnd('/') + "/");
            return address.Query.Length == 0 && address.Fragment.Length == 0 ? address : throw new DataValidationException(field, "invalid_url");
        }
    }
}
