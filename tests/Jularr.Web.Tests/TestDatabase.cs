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

    /// <summary>The connection string of the throwaway database, as the old host would use it (no Search Path): base puts its tables into the schema "base" itself.</summary>
    public string Connection { get; private set; } = "";

    public static async Task<TestDatabase> CreateAsync()
    {
        var admin = new NpgsqlConnectionStringBuilder(TestDbGuard.Require("JULARR_TEST_DB")) { Pooling = false };
        if (admin.Host is not ("127.0.0.1" or "localhost" or "::1"))
            throw new InvalidOperationException("Tests require the dedicated loopback test server.");
        var db = new TestDatabase(admin.ConnectionString);
        await ExecAsync(db._admin, $"create database \"{db._name}\"");
        db.Connection = new NpgsqlConnectionStringBuilder(db._admin) { Database = db._name }.ConnectionString;
        return db;
    }

    public Task ExecAsync(string sql) => ExecAsync(Connection, sql);

    public async Task<List<string>> ColumnAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(Connection) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync()) rows.Add(reader.GetString(0));
        return rows;
    }

    private static async Task ExecAsync(string connection, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connection) { Pooling = false }.ConnectionString);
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
