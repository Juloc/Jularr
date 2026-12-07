using Jularr.Backend.Data.Logic.Operation;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Operation
{
    // The Owner's backup folder; none means the deployment's default (BackupOptions.Path).
    internal static class BackupFolderLogic
    {
        public static async Task<string?> ReadBackupFolderAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    settings."BackupPath"
                FROM
                    "InstanceSettings" AS settings
                WHERE
                    settings."Id" = 1;
                """;
            return (await ctx.ReadSql.ReadRequiredAsync<BackupFolderData>(sql, ct)).BackupPath;
        }

        public static async Task SaveBackupFolderAsync(this LogicContext ctx, BackupFolderData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "InstanceSettings" AS settings
                SET
                    "BackupPath" = @BackupPath
                WHERE
                    settings."Id" = 1;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
