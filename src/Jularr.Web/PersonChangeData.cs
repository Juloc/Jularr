using Npgsql;

namespace Jularr.Web;

/// <summary>The data of the person-changed hook: the statements on Jularr's own tables (default schema, same database as base). Each statement can run again with the same result.</summary>
public sealed class PersonChangeData(string connection)
{
    private const string FindSql = "SELECT \"AccountId\" FROM \"AccountBaseUsers\" WHERE \"BaseUserId\" = @u";

    // Disables once: a second run finds it disabled and bumps nothing. The bump ends the paired devices (their rows carry the old revision).
    private const string DisableSql = """
        UPDATE "Accounts" SET "IsEnabled" = FALSE, "CredentialRevision" = "CredentialRevision" + 1, "UpdatedAt" = clock_timestamp()
        WHERE "Id" = @a AND "IsEnabled"
        """;

    private const string EnableSql = """UPDATE "Accounts" SET "IsEnabled" = TRUE, "UpdatedAt" = clock_timestamp() WHERE "Id" = @a AND NOT "IsEnabled" """;

    private const string RoleSql = """
        UPDATE "Accounts" SET "AccountRoleTypeId" = t."Id", "UpdatedAt" = clock_timestamp()
        FROM "AccountRoleTypes" t
        WHERE "Accounts"."Id" = @a AND t."Key" = @k AND "Accounts"."AccountRoleTypeId" <> t."Id"
        """;

    // Ends every session row of the account (browser rows with a base session id, old cookie rows, device rows); the bump only happens when something was live,
    // so a repeated run changes nothing.
    private const string EndSessionsSql = """
        WITH ended AS (
            UPDATE "AccountSessions" SET "RevokedAt" = statement_timestamp()
            WHERE "AccountId" = @a AND "RevokedAt" IS NULL
            RETURNING 1)
        UPDATE "Accounts" SET "CredentialRevision" = "CredentialRevision" + 1, "UpdatedAt" = clock_timestamp()
        WHERE "Id" = @a AND EXISTS (SELECT 1 FROM ended)
        """;

    // The same without a bump (a blocked account was bumped by DisableSql).
    private const string RevokeSessionsSql = """UPDATE "AccountSessions" SET "RevokedAt" = statement_timestamp() WHERE "AccountId" = @a AND "RevokedAt" IS NULL""";

    public async Task<long?> FindAccountAsync(Guid baseUserId, CancellationToken ct) =>
        await RunAsync<long?>(FindSql, ("u", baseUserId), async c => await c.ExecuteScalarAsync(ct) is long id ? id : null, ct);

    public Task DisableAsync(long accountId, CancellationToken ct) => ExecAsync(DisableSql, accountId, null, ct);

    public Task EnableAsync(long accountId, CancellationToken ct) => ExecAsync(EnableSql, accountId, null, ct);

    public Task SetRoleAsync(long accountId, string jularrRole, CancellationToken ct) => ExecAsync(RoleSql, accountId, jularrRole, ct);

    public Task EndSessionsAsync(long accountId, CancellationToken ct) => ExecAsync(EndSessionsSql, accountId, null, ct);

    public Task RevokeSessionsAsync(long accountId, CancellationToken ct) => ExecAsync(RevokeSessionsSql, accountId, null, ct);

    private Task ExecAsync(string sql, long accountId, string? key, CancellationToken ct) =>
        RunAsync<int>(sql, ("a", accountId), async c =>
        {
            if (key is not null) c.Parameters.AddWithValue("k", key);
            return await c.ExecuteNonQueryAsync(ct);
        }, ct);

    private async Task<T> RunAsync<T>(string sql, (string Name, object Value) parameter, Func<NpgsqlCommand, Task<T>> run, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue(parameter.Name, parameter.Value);
        return await run(cmd);
    }
}
