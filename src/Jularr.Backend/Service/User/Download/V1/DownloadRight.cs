using Jularr.Backend.Data.Logic.Download;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Service.User.Download.V1
{
    // Who may keep films and episodes on a device: the account's switch, for an account that may play.
    internal static class DownloadRight
    {
        public const string Permission = "profile.downloads";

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
            sql.Parameters.Add(new DownloadAccountData(accountId));
            return (await context.ReadSql.ReadOptionalAsync<DownloadRightData>(sql, ct))?.MayDownload == true;
        }

        // The permissions a client is told, with the download right added when the account may play and may download.
        public static async Task<IReadOnlyList<string>> WithDownloadsAsync(LogicContext context, long? accountId, IReadOnlyList<string> permissions, CancellationToken ct) =>
            accountId is { } id && permissions.Contains("profile.playback", StringComparer.Ordinal) && await ReadAsync(context, id, ct)
                ? [.. permissions, Permission]
                : permissions;
    }
}
