using Npgsql;

namespace Jularr.Web;

/// <summary>The data of the people import: reads the old host's tables (default schema, same database) and writes the mapping table. Nothing else is ever written.</summary>
public sealed class AccountImportData(string connection)
{
    private const string PendingSql = """
        SELECT a."Id", a."Username"::text, t."Key", a."IsEnabled", p."PasswordHash"
        FROM "Accounts" a
        JOIN "AccountRoleTypes" t ON t."Id" = a."AccountRoleTypeId"
        LEFT JOIN "AccountPasswords" p ON p."AccountId" = a."Id"
        WHERE NOT EXISTS (SELECT 1 FROM "AccountBaseUsers" m WHERE m."AccountId" = a."Id")
        ORDER BY a."Id"
        """;

    public async Task<List<PendingAccount>> PendingAsync(CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(PendingSql, conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var rows = new List<PendingAccount>();
        while (await reader.ReadAsync(ct))
            rows.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3), reader.IsDBNull(4) ? null : reader.GetString(4)));
        return rows;
    }

    public async Task MapAsync(long accountId, Guid baseUserId, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("INSERT INTO \"AccountBaseUsers\" (\"AccountId\", \"BaseUserId\") VALUES (@a, @u) ON CONFLICT DO NOTHING", conn);
        cmd.Parameters.AddWithValue("a", accountId);
        cmd.Parameters.AddWithValue("u", baseUserId);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
