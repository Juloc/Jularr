using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class CoverEndpointsTests : IDisposable
{
    // a stored poster of a made-up film: a row and a file in the covers folder (on disk, never a RAM-backed /tmp)
    private const string Seed = """
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (701, 1, 'A Made-Up Film');
        INSERT INTO "WorkCovers" ("WorkId", "CoverKindId", "SourceUrl", "ContentType", "Version", "LocalUrl", "StoredAt")
            VALUES (701, 1, 'https://image.example.com/p.jpg', 'image/jpeg', 'ab12cd', '/api/v1/covers/701/poster?v=ab12cd', now());
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "jularr-web-covers-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    private async Task<(WebApplication App, string Member, TestDatabase Db)> StartAsync()
    {
        var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        Directory.CreateDirectory(Path.Combine(_folder, "701"));
        await File.WriteAllBytesAsync(Path.Combine(_folder, "701", "poster.jpg"), [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4]);
        var app = await DownloadsPageTests.StartAsync(db, b => b.Configuration["Media:CoversPath"] = _folder);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        return (app, member, db);
    }

    private static async Task<HttpResponseMessage> GetAsync(WebApplication app, string path, string? token, string? ifNoneMatch = null)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null) request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + token);
        if (ifNoneMatch is not null) request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        return await client.SendAsync(request);
    }

    // the header's directives in a fixed order: the client lists them in its own
    private static string[] Directives(HttpResponseMessage response) => [.. response.Headers.CacheControl!.ToString().Split(", ").Order(StringComparer.Ordinal)];

    [Fact]
    public async Task AnonymousIsRefusedOnBothCoverAddresses()
    {
        var (app, _, db) = await StartAsync();
        await using var guardDb = db;
        await using var guardApp = app;
        using var work = await GetAsync(app, "/api/v1/covers/701/poster", null);
        using var external = await GetAsync(app, "/api/v1/covers/external?u=https%3A%2F%2Fimage.example.com%2Fp.jpg", null);
        Assert.Equal(HttpStatusCode.Unauthorized, work.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, external.StatusCode);
        Assert.False(work.Content.Headers.ContentType?.MediaType?.StartsWith("image/"));
        await app.StopAsync();
    }

    [Fact]
    public async Task ASignedInPersonGetsTheStoredCoverWithItsTypeEntityTagAndCacheControl()
    {
        var (app, member, db) = await StartAsync();
        await using var guardDb = db;
        await using var guardApp = app;
        using var versioned = await GetAsync(app, "/api/v1/covers/701/poster?v=ab12cd", member);
        Assert.Equal(HttpStatusCode.OK, versioned.StatusCode);
        Assert.Equal("image/jpeg", versioned.Content.Headers.ContentType?.MediaType);
        Assert.Equal([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4], await versioned.Content.ReadAsByteArrayAsync());
        Assert.StartsWith("\"ab12cdo", versioned.Headers.ETag?.Tag);
        Assert.Equal(["immutable", "max-age=31536000", "private"], Directives(versioned));
        // an address without the version is revalidated, not kept for good
        using var plain = await GetAsync(app, "/api/v1/covers/701/poster", member);
        Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
        Assert.Equal(versioned.Headers.ETag, plain.Headers.ETag);
        Assert.Equal(["no-cache", "private"], Directives(plain));
        await app.StopAsync();
    }

    [Fact]
    public async Task AMatchingIfNoneMatchGivesNotModified()
    {
        var (app, member, db) = await StartAsync();
        await using var guardDb = db;
        await using var guardApp = app;
        using var first = await GetAsync(app, "/api/v1/covers/701/poster?v=ab12cd", member);
        var tag = first.Headers.ETag!.Tag;
        using var again = await GetAsync(app, "/api/v1/covers/701/poster?v=ab12cd", member, tag);
        Assert.Equal(HttpStatusCode.NotModified, again.StatusCode);
        Assert.Empty(await again.Content.ReadAsByteArrayAsync());
        await app.StopAsync();
    }

    [Fact]
    public async Task AnUnknownCoverNameGivesNotFound()
    {
        var (app, member, db) = await StartAsync();
        await using var guardDb = db;
        await using var guardApp = app;
        using var unknownName = await GetAsync(app, "/api/v1/covers/701/nonsense", member);
        using var unknownWork = await GetAsync(app, "/api/v1/covers/999/poster", member);
        using var notKept = await GetAsync(app, "/api/v1/covers/701/backdrop", member);
        Assert.Equal(HttpStatusCode.NotFound, unknownName.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownWork.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, notKept.StatusCode);
        await app.StopAsync();
    }
}
