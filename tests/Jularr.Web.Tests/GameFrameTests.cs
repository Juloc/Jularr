using System.Net;
using Jularr.Web.Game;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class GameFrameTests
{
    // made-up value for tests only
    private static readonly string Key = Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray());

    /// <summary>The host with a small made-up emulator folder and a secret file beside it.</summary>
    private sealed class Host : IAsyncDisposable
    {
        private TestDatabase _db = null!;
        private string _folder = "";
        public WebApplication App { get; private set; } = null!;
        public HttpClient Client { get; private set; } = null!;

        public static async Task<Host> StartAsync()
        {
            var host = new Host { _db = await TestDatabase.CreateAsync(), _folder = Directory.CreateTempSubdirectory("jularr-frame").FullName };
            var emulator = Path.Combine(host._folder, "emulator");
            Directory.CreateDirectory(Path.Combine(emulator, "data", "cores"));
            await File.WriteAllTextAsync(Path.Combine(emulator, "data", "loader.js"), "// loader");
            await File.WriteAllTextAsync(Path.Combine(emulator, "data", "cores", "x.data"), "core");
            await File.WriteAllTextAsync(Path.Combine(host._folder, "secret.txt"), "secret");
            host.App = JularrWebHost.Build([], b =>
            {
                b.Configuration["BASE_DB"] = host._db.Connection;
                b.Configuration["BASE_SECRET_KEY"] = Key;
                b.Configuration["BASE_SETUP_CODE"] = "TEST-CODE-0000";
                b.Configuration[GameFrame.FolderSetting] = emulator;
                b.WebHost.UseTestServer();
            });
            await JularrWebHost.StartAsync(host.App);
            host.Client = host.App.GetTestClient();
            return host;
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.DisposeAsync();
            await _db.DisposeAsync();
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public async Task EmulatorFilesArePublicTaggedAndWithoutCookie()
    {
        await using var host = await Host.StartAsync();

        var script = await host.Client.GetAsync("/emulator/data/loader.js");
        Assert.Equal(HttpStatusCode.OK, script.StatusCode);
        Assert.Equal("text/javascript", script.Content.Headers.ContentType?.MediaType);
        Assert.Equal("*", Assert.Single(script.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.False(script.Headers.Contains("Set-Cookie"));

        var core = await host.Client.GetAsync("/emulator/data/cores/x.data");
        Assert.Equal("application/octet-stream", core.Content.Headers.ContentType?.MediaType);

        var again = new HttpRequestMessage(HttpMethod.Get, "/emulator/data/loader.js");
        again.Headers.IfNoneMatch.Add(script.Headers.ETag!);
        Assert.Equal(HttpStatusCode.NotModified, (await host.Client.SendAsync(again)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await host.Client.PostAsync("/emulator/data/loader.js", null)).StatusCode);
    }

    [Fact]
    public async Task OnlyTheFrameGetsTheWidePolicyAndTheSandbox()
    {
        await using var host = await Host.StartAsync();

        var frame = await host.Client.GetAsync("/game-frame");
        Assert.Equal(HttpStatusCode.OK, frame.StatusCode);
        var policy = Assert.Single(frame.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("'unsafe-eval'", policy);
        Assert.Contains("sandbox allow-scripts allow-pointer-lock", policy);
        Assert.DoesNotContain("allow-same-origin", policy);
        Assert.Contains("frame-ancestors 'self'", policy);
        Assert.Equal("SAMEORIGIN", Assert.Single(frame.Headers.GetValues("X-Frame-Options")));
        Assert.Equal("nosniff", Assert.Single(frame.Headers.GetValues("X-Content-Type-Options")));
        Assert.False(frame.Headers.Contains("Set-Cookie"));

        // a page, an address that does not exist, the emulator's files and the frame's own script
        foreach (var path in new[] { "/setup", "/no-such-page", "/emulator/data/loader.js", "/emulator/no-such-file", "/game-frame.js", "/game-frame/x" })
        {
            var other = new HttpRequestMessage(HttpMethod.Get, path);
            other.Headers.Accept.ParseAdd("text/html");
            var response = await host.Client.SendAsync(other);
            var theirs = string.Join(" ", response.Headers.GetValues("Content-Security-Policy"));
            Assert.DoesNotContain("unsafe-eval", theirs);
            Assert.DoesNotContain("sandbox", theirs);
            Assert.DoesNotContain("wasm", theirs);
        }
    }

    // Jularr in a window of the hub: the browser checks every window above the frame, so the hub's origin stands beside 'self'.
    [Theory]
    [InlineData(null, "frame-ancestors 'self'")]
    [InlineData("https://hub.example.com", "frame-ancestors 'self' https://hub.example.com")]
    [InlineData("'self' https://a.example.com https://hub.example.com", "frame-ancestors 'self' https://a.example.com https://hub.example.com")]
    public void TheFrameIsFramedByWhomBaseAllows(string? allowed, string expected) => Assert.Equal(expected, GameFrame.Ancestors(allowed));

    [Fact]
    public async Task EmulatorServesNothingOutsideItsFolder()
    {
        await using var host = await Host.StartAsync();

        // the paths as the server may see them: an HttpClient would take dot segments out before sending
        foreach (var path in new[] { "/emulator/../secret.txt", "/emulator/data/../../secret.txt", "/emulator/..%2fsecret.txt", "/emulator/..\\secret.txt", "/emulator/%2e%2e/secret.txt", "/emulator/data", "/emulator/" })
        {
            var response = await host.App.GetTestServer().SendAsync(ctx =>
            {
                ctx.Request.Method = "GET";
                ctx.Request.Host = new HostString("localhost");
                ctx.Request.Path = new PathString(path);
            });

            Assert.True(response.Response.StatusCode == StatusCodes.Status404NotFound, path + ": " + response.Response.StatusCode);
            Assert.DoesNotContain("secret", await new StreamReader(response.Response.Body).ReadToEndAsync());
        }
    }
}
