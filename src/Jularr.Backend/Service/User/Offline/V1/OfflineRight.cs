using Jularr.Backend.Data.Logic.Offline;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Service.User.Offline.V1
{
    // Who may keep films and episodes on a device: the account's switch, for an account that may play.
    internal static class OfflineRight
    {
        public const string Permission = "profile.offline";

        public static async Task<bool> ReadAsync(LogicContext context, long accountId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    account."MayDownload"
                FROM
                    "Accounts" AS account
                WHERE
                    account."Id" = @Id;
                """;
            sql.Parameters.Add(new OfflineAccountData(accountId));
            return (await context.ReadSql.ReadOptionalAsync<OfflineRightData>(sql, ct))?.MayDownload == true;
        }

        // The permissions a client is told, with the offline right added when the account may play and may download.
        public static async Task<IReadOnlyList<string>> WithOfflineAsync(LogicContext context, long? accountId, IReadOnlyList<string> permissions, CancellationToken ct) =>
            accountId is { } id && permissions.Contains("profile.playback", StringComparer.Ordinal) && await ReadAsync(context, id, ct)
                ? [.. permissions, Permission]
                : permissions;
    }
}
