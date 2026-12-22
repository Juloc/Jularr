#:sdk Microsoft.NET.Sdk.Web
#:package Npgsql@10.0.4
#:property PublishAot=false
// The local preview's helper (scripts/web-preview.sh starts it; local only, never in CI or in an image):
//   database [drop]          creates (or drops) the preview's own database on the isolated test server (JULARR_PREVIEW_ADMIN_DB, JULARR_PREVIEW_DB_NAME)
//   serve                    one address over both hosts: /api/v1/* goes to the old host, everything else to the new one (FRONT_PORT, OLD_URL, NEW_URL),
//                            and a fake Open Library on CATALOG_PORT that knows only the preview's made-up books, so no lookup leaves this machine.
using System.Net;
using Microsoft.AspNetCore.Http.Features;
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

var front = int.Parse(Setting("FRONT_PORT"));
var catalog = int.Parse(Setting("CATALOG_PORT"));
var oldHost = Setting("OLD_URL").TrimEnd('/');
var newHost = Setting("NEW_URL").TrimEnd('/');

var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.ConfigureKestrel(options =>
{
    // Loopback only; the hosts keep their own limits for bodies.
    options.Listen(IPAddress.Loopback, front);
    options.Listen(IPAddress.Loopback, catalog);
    options.Limits.MaxRequestBodySize = null;
});
builder.Logging.SetMinimumLevel(LogLevel.Warning);
var app = builder.Build();

// Nothing is followed, decompressed or kept: the browser sees what the host answered.
var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false, AutomaticDecompression = DecompressionMethods.None })
{
    Timeout = Timeout.InfiniteTimeSpan
};
HashSet<string> hopByHop = new(StringComparer.OrdinalIgnoreCase) { "Connection", "Keep-Alive", "Proxy-Authenticate", "Proxy-Authorization", "Proxy-Connection", "TE", "Trailer", "Transfer-Encoding", "Upgrade" };

app.Run(async context =>
{
    if (context.Connection.LocalPort == catalog)
    {
        await Catalog.AnswerAsync(context);
        return;
    }

    var target = context.Features.Get<IHttpRequestFeature>()!.RawTarget;
    var upstream = context.Request.Path.StartsWithSegments("/api/v1") ? oldHost : newHost;
    using var request = new HttpRequestMessage(new HttpMethod(context.Request.Method), upstream + target);
    if (context.Request.ContentLength > 0 || context.Request.Headers.TransferEncoding.Count > 0) request.Content = new StreamContent(context.Request.Body);
    foreach (var (name, values) in context.Request.Headers)
    {
        if (hopByHop.Contains(name) || name.StartsWith(':')) continue;
        if (!request.Headers.TryAddWithoutValidation(name, (IEnumerable<string?>)values)) request.Content?.Headers.TryAddWithoutValidation(name, (IEnumerable<string?>)values);
    }

    // The host names the address the browser used, so both hosts' origin checks see it.
    request.Headers.Host = context.Request.Host.Value;

    try
    {
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, context.RequestAborted);
        context.Response.StatusCode = (int)response.StatusCode;
        foreach (var (name, values) in response.Headers.Concat(response.Content.Headers))
        {
            if (!hopByHop.Contains(name)) context.Response.Headers[name] = values.ToArray();
        }

        if (HttpMethods.IsHead(context.Request.Method) || response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.NotModified) return;

        // Each piece goes on as it arrives (live events, media); a browser that stops cancels the read, which ends the request at the host.
        context.Features.Get<IHttpResponseBodyFeature>()!.DisableBuffering();
        await context.Response.StartAsync(context.RequestAborted);
        await using var body = await response.Content.ReadAsStreamAsync(context.RequestAborted);
        var buffer = new byte[65536];
        int read;
        while ((read = await body.ReadAsync(buffer, context.RequestAborted)) > 0)
        {
            await context.Response.Body.WriteAsync(buffer.AsMemory(0, read), context.RequestAborted);
            await context.Response.Body.FlushAsync(context.RequestAborted);
        }
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
    }
    catch (Exception exception) when (exception is HttpRequestException or IOException && !context.RequestAborted.IsCancellationRequested)
    {
        if (context.Response.HasStarted) context.Abort();
        else context.Response.StatusCode = StatusCodes.Status502BadGateway;
    }
});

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
