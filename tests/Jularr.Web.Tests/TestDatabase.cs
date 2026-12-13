using Npgsql;

namespace Jularr.Web.Tests;

/// <summary>
/// A throwaway database on the isolated test server (JULARR_TEST_DB, as the backend tests use it): made per test, dropped after. Only a loopback server is accepted,
/// never a live or dev database.
/// </summary>
internal sealed class TestDatabase : IAsyncDisposable
{
    private readonly string _admin;
    private readonly string _name = "jularr_web_test_" + Guid.NewGuid().ToString("N")[..16];

    private TestDatabase(string admin) => _admin = admin;

    /// <summary>The connection string of the throwaway database, without a Search Path (what the old host's tables would use).</summary>
    public string Plain { get; private set; } = "";

    /// <summary>The same with the Search Path "base", as Jularr.Web is started.</summary>
    public string WithBaseSchema => new NpgsqlConnectionStringBuilder(Plain) { SearchPath = JularrWebHost.Schema }.ConnectionString;

    public static async Task<TestDatabase> CreateAsync()
    {
        var configured = Environment.GetEnvironmentVariable("JULARR_TEST_DB")
            ?? throw new InvalidOperationException("JULARR_TEST_DB must explicitly name the isolated test server.");
        var admin = new NpgsqlConnectionStringBuilder(configured) { Pooling = false };
        if (admin.Host is not ("127.0.0.1" or "localhost" or "::1"))
            throw new InvalidOperationException("Tests require the dedicated loopback test server.");
        var db = new TestDatabase(admin.ConnectionString);
        await db.ExecAsync(db._admin, $"create database \"{db._name}\"");
        db.Plain = new NpgsqlConnectionStringBuilder(db._admin) { Database = db._name }.ConnectionString;
        return db;
    }

    public Task ExecAsync(string sql) => ExecAsync(Plain, sql);

    public async Task<List<string>> ColumnAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(Plain);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync()) rows.Add(reader.GetString(0));
        return rows;
    }

    private static async Task ExecAsync(string connection, string sql)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    public async ValueTask DisposeAsync()
    {
        try { await ExecAsync(_admin, $"drop database if exists \"{_name}\" with (force)"); }
        catch (NpgsqlException) { /* a slow drop never fails a run */ }
    }
}
