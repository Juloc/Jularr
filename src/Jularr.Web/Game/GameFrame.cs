using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Net.Http.Headers;

namespace Jularr.Web.Game;

/// <summary>
/// What the emulator needs from the host (docs/plans/games.md, W1): the emulator's files under <c>/emulator</c>. They are public files without anything personal, readable without sign-in,
/// because the frame that loads them is sandboxed without an origin and so sends no cookie. The emulator itself runs at <c>/game-frame</c>: a document without any personal data whose own
/// answer, and no other, carries the wider content policy and the sandbox.
/// </summary>
public static class GameFrame
{
    /// <summary>The setting that names the built emulator folder at start; without it the old host's built folder beside this project is read (development).</summary>
    public const string FolderSetting = "JULARR_EMULATOR";

    /// <summary>
    /// The policy of the frame's own answer. EmulatorJS compiles WebAssembly and evaluates text as script, which no page of Jularr may do; the sandbox stands here too, so the document
    /// has no origin even when its address is opened directly.
    /// </summary>
    public const string FramePolicy = "default-src 'none'; script-src 'self' blob: 'wasm-unsafe-eval' 'unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; " +
                                      "font-src 'self' data:; media-src blob:; connect-src 'self' blob: data:; worker-src blob:; base-uri 'none'; form-action 'none'; " +
                                      "sandbox allow-scripts allow-pointer-lock";

    /// <summary>
    /// Who may frame it: this host's own page, and whoever base allows to frame that page (the connected hub, the platform), because the browser checks every window above the frame.
    /// <paramref name="allowed"/> is base's answer for the request (<see cref="Base.Service.SecurityHeaders.AncestorsOf"/>), null when nobody else may.
    /// </summary>
    public static string Ancestors(string? allowed) =>
        "frame-ancestors 'self'" + string.Concat((allowed ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(origin => origin != "'self'").Select(origin => " " + origin));

    // EmulatorJS's own menu and touch pad stay hidden: Jularr's page brings the controls
    private const string Document = """
        <!doctype html>
        <html>
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>Jularr</title>
        <style>
        html, body, #game { margin: 0; width: 100%; height: 100%; overflow: hidden; background: #000; touch-action: none; }
        .ejs_menu_bar, .ejs_virtualGamepad_parent, .ejs_virtualGamepad_open, .ejs_context_menu, .ejs_start_button { display: none !important; }
        </style>
        </head>
        <body>
        <div id="game"></div>
        <script src="/game-frame.js"></script>
        </body>
        </html>
        """;

    /// <summary>
    /// Maps the endpoints. A missing folder does not stop the start: its files are then 404. <paramref name="emulatorFiles"/> false: the host serves
    /// <c>/emulator</c> itself (and gives those files the same two headers, <see cref="AllowFrame"/>).
    /// </summary>
    public static void MapGameFrame(this IEndpointRouteBuilder endpoints, WebApplication app, bool emulatorFiles = true)
    {
        var folder = app.Configuration[FolderSetting] is { Length: > 0 } given ? given : Path.Combine("..", "Jularr.Frontend", "wwwroot", "emulator");
        var root = Path.GetFullPath(folder, app.Environment.ContentRootPath);
        // the provider refuses a path that leaves its folder, and hidden files
        var files = Directory.Exists(root) ? new PhysicalFileProvider(root) : null;
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".data"] = "application/octet-stream";

        if (emulatorFiles)
        {
            endpoints.MapMethods("/emulator/{**path}", [HttpMethods.Get, HttpMethods.Head], (HttpContext ctx, string? path) =>
            {
                AllowFrame(ctx);
                if (files is null || string.IsNullOrEmpty(path) || path.Contains('\\') || files.GetFileInfo(path) is not { Exists: true, IsDirectory: false, PhysicalPath: { } file } info)
                    return Results.NotFound();
                ctx.Response.Headers.CacheControl = "no-cache";       // the browser keeps it and asks with the ETag
                var type = types.TryGetContentType(file, out var known) ? known : "application/octet-stream";
                var tag = new EntityTagHeaderValue($"\"{info.LastModified.UtcTicks:x}-{info.Length:x}\"");
                return Results.File(file, type, lastModified: info.LastModified, entityTag: tag);
            }).ExcludeFromDescription();
        }

        var document = Encoding.UTF8.GetBytes(Document);
        endpoints.MapMethods("/game-frame", [HttpMethods.Get, HttpMethods.Head], (HttpContext ctx) =>
        {
            var allowed = Base.Service.SecurityHeaders.AncestorsOf(ctx);
            ctx.Response.Headers.ContentSecurityPolicy = FramePolicy + "; " + Ancestors(allowed);
            // X-Frame-Options cannot name another origin, so with one only the policy speaks (as in base)
            if (allowed is null) ctx.Response.Headers.XFrameOptions = "SAMEORIGIN";
            else ctx.Response.Headers.Remove("X-Frame-Options");
            return Answer(ctx, document, "text/html; charset=utf-8");
        }).ExcludeFromDescription();

        var script = Script();
        var scriptTag = $"\"{Convert.ToHexStringLower(SHA256.HashData(script))[..16]}\"";
        endpoints.MapMethods("/game-frame.js", [HttpMethods.Get, HttpMethods.Head], (HttpContext ctx) =>
        {
            // not under /a/: the files there are for this origin only, and the frame has none
            AllowFrame(ctx);
            ctx.Response.Headers.ETag = scriptTag;
            if (ctx.Request.Headers.IfNoneMatch != scriptTag) return Answer(ctx, script, "text/javascript; charset=utf-8");
            ctx.Response.StatusCode = StatusCodes.Status304NotModified;
            return Task.CompletedTask;
        }).ExcludeFromDescription();
    }

    private static byte[] Script()
    {
        using var stream = typeof(GameFrame).Assembly.GetManifestResourceStream("frame/game-frame.js")!;
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static Task Answer(HttpContext ctx, byte[] body, string type)
    {
        ctx.Response.ContentType = type;
        ctx.Response.Headers.CacheControl = "no-cache";
        ctx.Response.ContentLength = body.Length;
        return HttpMethods.IsHead(ctx.Request.Method) ? Task.CompletedTask : ctx.Response.Body.WriteAsync(body, ctx.RequestAborted).AsTask();
    }

    // Base set its headers at the start of the request; a document without an origin may read these answers only with these two.
    public static void AllowFrame(HttpContext ctx)
    {
        ctx.Response.Headers.AccessControlAllowOrigin = "*";
        ctx.Response.Headers["Cross-Origin-Resource-Policy"] = "cross-origin";
    }
}
