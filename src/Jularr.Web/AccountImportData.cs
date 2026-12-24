using Base.Data;
using Npgsql;

namespace Jularr.Web;

/// <summary>The data of the people import: reads the old host's tables (default schema, same database) and writes the mapping table. Nothing else is ever written.</summary>
public sealed class AccountImportData(string connection)
{
    private const string PendingSql = """
        SELECT a."Id", a."Username"::text, t."Key", a."IsEnabled", p."PasswordHash", a."CreatedAt"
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
            rows.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3), reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetDateTime(5)));
        return rows;
    }

    // The mapping table is named with its schema: base's connection searches its own schema only.
    private const string MapSql = "INSERT INTO public.\"AccountBaseUsers\" (\"AccountId\", \"BaseUserId\") VALUES ($1, $2)";

    /// <summary>The mapping of a person base is about to store, in base's own transaction.</summary>
    public static async Task MapAsync(SqlTx transaction, long accountId, Guid baseUserId, CancellationToken ct) => await transaction.ExecAsync(MapSql, ct, accountId, baseUserId);

    /// <summary>The mapping of a person who is there already; false when the person or the account has one.</summary>
    public async Task<bool> MapAsync(long accountId, Guid baseUserId, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(MapSql + " ON CONFLICT DO NOTHING", conn);
        cmd.Parameters.AddWithValue(accountId);
        cmd.Parameters.AddWithValue(baseUserId);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    private const string LanguageSql = """
        SELECT m."AccountId", m."BaseUserId",
               (SELECT l."Locale" FROM "Profiles" p JOIN "UiLocales" l ON l."Id" = p."UiLocaleId" WHERE p."OwnerAccountId" = m."AccountId" ORDER BY p."Id" LIMIT 1)
        FROM "AccountBaseUsers" m
        ORDER BY m."AccountId"
        """;

    /// <summary>
    /// The UI language the old host kept for every imported person: the locale of the account's first profile (an account has no language of its own, the profile does), else the instance default, else null.
    /// The old language is a locale such as <c>de</c> or <c>de-DE</c>; the instance default is read only where the old table exists.
    /// </summary>
    public async Task<List<PersonLocale>> LocalesAsync(CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(ct);
        string? instance = null;
        await using (var has = new NpgsqlCommand("SELECT to_regclass('\"InstanceSettings\"') IS NOT NULL", conn))
        if ((bool)(await has.ExecuteScalarAsync(ct))!)
        {
            await using var def = new NpgsqlCommand("SELECT l.\"Locale\" FROM \"InstanceSettings\" s JOIN \"UiLocales\" l ON l.\"Id\" = s.\"UiLocaleId\" WHERE s.\"Id\" = 1", conn);
            instance = await def.ExecuteScalarAsync(ct) as string;
        }
        await using var cmd = new NpgsqlCommand(LanguageSql, conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var rows = new List<PersonLocale>();
        while (await reader.ReadAsync(ct)) rows.Add(new(reader.GetInt64(0), reader.GetGuid(1), reader.IsDBNull(2) ? instance : reader.GetString(2)));
        return rows;
    }
}

public sealed record PersonLocale(long AccountId, Guid BaseUserId, string? Locale);
