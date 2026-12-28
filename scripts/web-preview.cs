#:sdk Microsoft.NET.Sdk.Web
#:package Npgsql@10.0.4
#:property PublishAot=false
// The local preview's helper (scripts/web-preview.sh starts it; local only, never in CI or in an image):
//   database [drop]          creates (or drops) the preview's own database on the isolated test server (JULARR_PREVIEW_ADMIN_DB, JULARR_PREVIEW_DB_NAME)
//   serve                    a fake Open Library on CATALOG_PORT that knows only the preview's made-up books, so no lookup leaves this machine.
using System.Net;
using Npgsql;

static string Setting(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : throw new InvalidOperationException(name + " is not set.");

if (args is ["database"] or ["database", "drop"])
{
    var name = Setting("JULARR_PREVIEW_DB_NAME");
    if (!name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_')) throw new InvalidOperationException("Database names are a-z, 0-9 and _.");
    await using var connection = new NpgsqlConnection(Setting("JULARR_PREVIEW_ADMIN_DB"));
    await connection.OpenAsync();
    if (args.Length == 2)
    {
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
        return;
    }

    await using var find = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = $1", connection);
    find.Parameters.AddWithValue(name);
    if (await find.ExecuteScalarAsync() is null)
    {
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
        await create.ExecuteNonQueryAsync();
    }

    return;
}

var catalog = int.Parse(Setting("CATALOG_PORT"));
var builder = WebApplication.CreateSlimBuilder(args);
// Loopback only.
builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, catalog));
builder.Logging.SetMinimumLevel(LogLevel.Warning);
var app = builder.Build();
app.Run(Catalog.AnswerAsync);
await app.RunAsync();

// Open Library as far as the library scan asks it, for the made-up books only; every other question finds nothing.
static class Catalog
{
    private static readonly (string Id, string Title, string AuthorId, string Author)[] Books =
    [
        ("OL900001W", "The Vellmar Lantern", "OL910001A", "Mara Quillfen"),
        ("OL900002W", "Salt Signals of Orrin", "OL910002A", "Jonas Ferrowby"),
        ("OL900003W", "The Quendle Orchard", "OL910003A", "Ida Braskell"),
    ];

    public static Task AnswerAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "";
        object? answer = null;
        if (path == "/openlibrary/search.json")
        {
            var asked = context.Request.Query["q"].ToString();
            answer = new { docs = Books.Where(book => asked.Contains(book.Title, StringComparison.OrdinalIgnoreCase)).Select(book => new { key = "/works/" + book.Id, title = book.Title, author_name = new[] { book.Author }, first_publish_year = 2020 }) };
        }

        foreach (var book in Books)
        {
            if (path == $"/openlibrary/works/{book.Id}.json") answer = new { title = book.Title, first_publish_date = "2020", description = "A made-up book of the local preview.", authors = new[] { new { author = new { key = "/authors/" + book.AuthorId } } } };
            if (path == $"/openlibrary/works/{book.Id}/editions.json") answer = new { entries = Array.Empty<object>() };
            if (path == $"/openlibrary/authors/{book.AuthorId}.json") answer = new { name = book.Author };
        }

        if (answer is not null) return context.Response.WriteAsJsonAsync(answer);
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return Task.CompletedTask;
    }
}
