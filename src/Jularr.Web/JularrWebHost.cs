using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Ui;
using Base.Web;
using Npgsql;

namespace Jularr.Web;

/// <summary>
/// Jularr's new host on base: its definition (id, name, places, roles) and the four calls of the base. It has no pages and no migrations of its own yet (stage 0.3);
/// base's tables live in the schema "base" of Jularr's database (docs/DECISIONS.md), so they never meet Jularr's own tables.
/// </summary>
public static class JularrWebHost
{
    public const string AppIdValue = "jularr";

    /// <summary>The schema of base's tables in Jularr's database; the connection names it as its Search Path.</summary>
    public const string Schema = "base";

    public const string DefaultUrl = "http://127.0.0.1:5180";

    public static BaseAppOptions Options => new(AppIdValue, "Jularr", typeof(JularrWebHost).Assembly)
    {
        Description = new Localized("Your own media library.", "Deine eigene Medienbibliothek."),
        Places = [new("/settings", "settings.title", "sliders", Permissions.Session, Foot: true)],
        Roles = [new(Roles.Admin, new Localized("Administrator", "Administration"))],
    };

    /// <summary>
    /// The connection string base uses: BASE_DB as given, else JULARR_DB (the database of the old host) with the Search Path "base" added.
    /// Returns null when neither is set.
    /// </summary>
    public static string? ResolveConnection(Func<string, string?> setting)
    {
        if (setting("BASE_DB") is { Length: > 0 } given) return given;
        if (setting("JULARR_DB") is not { Length: > 0 } jularr) return null;
        return new NpgsqlConnectionStringBuilder(jularr) { SearchPath = Schema }.ConnectionString;
    }

    /// <summary>Makes the app. <paramref name="configure"/> lets the program or a test change the host (the connection, the test server).</summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateSlimBuilder(args);
        configure?.Invoke(builder);
        builder.AddBase(Options);
        var app = builder.Build();
        app.UseBase();
        app.MapBase();
        return app;
    }

    /// <summary>
    /// Makes the schema of base, brings its tables up to date and starts. The schema is made before base runs its migrations; the migrations run with the Search Path of BASE_DB,
    /// so a connection without the Search Path "base" would put base's tables into "public" among Jularr's own, and the start refuses it.
    /// </summary>
    public static async Task StartAsync(WebApplication app)
    {
        var connection = app.Configuration["BASE_DB"];
        if (string.IsNullOrWhiteSpace(connection)) throw new InvalidOperationException("BASE_DB is not set: Jularr.Web needs the database (BASE_DB, or JULARR_DB for the database of the old host).");
        await EnsureSchemaAsync(connection);
        await app.StartBaseAsync();
        await app.StartAsync();
    }

    public static async Task EnsureSchemaAsync(string connection)
    {
        var options = new NpgsqlConnectionStringBuilder(connection);
        if (!string.Equals(options.SearchPath, Schema, StringComparison.Ordinal))
            throw new InvalidOperationException($"The connection of Jularr.Web must have the Search Path \"{Schema}\" (base's tables live there, not among Jularr's own).");
        options.Pooling = false;
        await using var conn = new NpgsqlConnection(options.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"create schema if not exists {Schema}", conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
