using Npgsql;

namespace Jularr.Web;

/// <summary>Reads, in Jularr's own tables, which registration mode a start stores (see <c>JularrWebHost.StoreRegistrationModeAsync</c>). Nothing is written here.</summary>
public static class RegistrationModeData
{
    public const string Fresh = "approval", WasOpen = "approval", WasClosed = "invite";

    /// <summary>"approval" for a fresh installation or one whose module Registration was on, "invite" for any other that ran before; null without Jularr's tables.</summary>
    public static async Task<string?> ModeAsync(string connection, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(ct);
        await using (var has = new NpgsqlCommand("""SELECT to_regclass('public."InstanceSetupState"') IS NOT NULL AND to_regclass('public."InstanceModules"') IS NOT NULL""", conn))
            if (!(bool)(await has.ExecuteScalarAsync(ct))!) return null;
        await using var cmd = new NpgsqlCommand("""
            SELECT
                coalesce((SELECT "OwnerCreatedAt" IS NULL FROM public."InstanceSetupState" WHERE "Id" = 1), TRUE),
                EXISTS (SELECT 1 FROM public."InstanceModules" WHERE "Key" = 'Registration' AND "IsEnabled")
            """, conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return reader.GetBoolean(0) ? Fresh : reader.GetBoolean(1) ? WasOpen : WasClosed;
    }
}
