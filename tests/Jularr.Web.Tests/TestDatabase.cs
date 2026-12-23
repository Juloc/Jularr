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

    // Runs that ended before their cleanup leave databases behind: the first test of a run removes those older than six hours, as the backend tests do.
    private static Lazy<Task>? _sweep;

    private TestDatabase(string admin) => _admin = admin;

    /// <summary>The connection string of the throwaway database, as the old host would use it (no Search Path): base puts its tables into the schema "base" itself.</summary>
    public string Connection { get; private set; } = "";

    public static async Task<TestDatabase> CreateAsync()
    {
        var admin = new NpgsqlConnectionStringBuilder(TestDbGuard.Require("JULARR_TEST_DB")) { Pooling = false };
        if (admin.Host is not ("127.0.0.1" or "localhost" or "::1"))
            throw new InvalidOperationException("Tests require the dedicated loopback test server.");
        var db = new TestDatabase(admin.ConnectionString);
        await LazyInitializer.EnsureInitialized(ref _sweep, () => new Lazy<Task>(() => DropStaleAsync(db._admin))).Value;
        await ExecAsync(db._admin, $"create database \"{db._name}\"");
        db.Connection = new NpgsqlConnectionStringBuilder(db._admin) { Database = db._name }.ConnectionString;
        return db;
    }

    // The age is the time the server made the database's folder, so names need no time stamp. A failed sweep never fails a run.
    private static async Task DropStaleAsync(string admin)
    {
        try
        {
            var stale = await ColumnAsync(admin, """
                select datname from pg_database
                where datname like 'jularr\_web\_test\_%'
                  and (pg_stat_file('base/' || oid || '/PG_VERSION', true)).modification < now() - interval '6 hours'
                """);
            // At most about 20 seconds per run: a loaded server needs seconds per database, and the next run goes on.
            var until = DateTime.UtcNow.AddSeconds(20);
            foreach (var name in stale)
            {
                if (DateTime.UtcNow > until) break;
                await ExecAsync(admin, $"drop database if exists \"{name}\" with (force)");
            }
        }
        catch (NpgsqlException) { /* tried again by the next run */ }
    }

    public Task ExecAsync(string sql) => ExecAsync(Connection, sql);

    public Task<List<string>> ColumnAsync(string sql) => ColumnAsync(Connection, sql);

    private static async Task<List<string>> ColumnAsync(string connection, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connection) { Pooling = false }.ConnectionString);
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
