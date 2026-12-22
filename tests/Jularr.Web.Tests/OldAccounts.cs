using Microsoft.AspNetCore.Identity;
using Npgsql;

namespace Jularr.Web.Tests;

/// <summary>The old host's account tables in a test database, installed from the repository's own SQL (the baseline Account.sql and migrations 0075 and 0076), plus helpers to add accounts.</summary>
internal static class OldAccounts
{
    public static async Task InstallAsync(TestDatabase db)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "database", "Account.sql"))) root = root.Parent;
        if (root is null) throw new InvalidOperationException("database/Account.sql not found above the test folder.");
        await db.ExecAsync(await File.ReadAllTextAsync(Path.Combine(root.FullName, "database", "Account.sql")));
        await db.ExecAsync(await File.ReadAllTextAsync(Path.Combine(root.FullName, "database", "migrations", "0075_account_base_users.sql")));
        await db.ExecAsync(await File.ReadAllTextAsync(Path.Combine(root.FullName, "database", "migrations", "0076_account_sessions_base.sql")));
    }

    /// <summary>The ASP.NET Core Identity v3 hash of a made-up password, as the old host stores it (made here by the framework's own hasher; the host never hashes).</summary>
    public static string Hash(string password) => new PasswordHasher<object>().HashPassword(new object(), password);

    public static async Task<long> AddAsync(TestDatabase db, string username, string role, bool enabled, string? password)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(db.Connection) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO \"Accounts\" (\"Username\", \"DisplayName\", \"AccountRoleTypeId\", \"IsEnabled\") SELECT @n, @n, \"Id\", @e FROM \"AccountRoleTypes\" WHERE \"Key\" = @r RETURNING \"Id\"", conn);
        cmd.Parameters.AddWithValue("n", username);
        cmd.Parameters.AddWithValue("r", role);
        cmd.Parameters.AddWithValue("e", enabled);
        var id = (long)(await cmd.ExecuteScalarAsync())!;
        if (password is not null)
        {
            await using var pw = new NpgsqlCommand("INSERT INTO \"AccountPasswords\" (\"AccountId\", \"PasswordHash\") VALUES (@i, @h)", conn);
            pw.Parameters.AddWithValue("i", id);
            pw.Parameters.AddWithValue("h", Hash(password));
            await pw.ExecuteNonQueryAsync();
        }
        return id;
    }
}
