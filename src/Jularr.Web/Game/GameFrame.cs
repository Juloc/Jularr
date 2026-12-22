using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Net.Http.Headers;

namespace Jularr.Web.Game;

/// <summary>
/// What the emulator needs from the host (docs/plans/games.md, W1): the emulator's files under <c>/emulator</c>. They are public files without anything personal, readable without sign-in,
/// because the frame that loads them is sandboxed without an origin and so sends no cookie.
/// </summary>
public static class GameFrame
{
    /// <summary>The setting that names the built emulator folder at start; without it the old host's built folder beside this project is read (development).</summary>
    public const string FolderSetting = "JULARR_EMULATOR";

    /// <summary>Maps the endpoints. A missing folder does not stop the start: its files are then 404.</summary>
    public static void MapGameFrame(this WebApplication app)
    {
        var folder = app.Configuration[FolderSetting] is { Length: > 0 } given ? given : Path.Combine("..", "Jularr.Frontend", "wwwroot", "emulator");
        var root = Path.GetFullPath(folder, app.Environment.ContentRootPath);
        // the provider refuses a path that leaves its folder, and hidden files
        var files = Directory.Exists(root) ? new PhysicalFileProvider(root) : null;
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".data"] = "application/octet-stream";

        app.MapMethods("/emulator/{**path}", [HttpMethods.Get, HttpMethods.Head], (HttpContext ctx, string? path) =>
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

    // Base set its headers at the start of the request; a document without an origin may read these answers only with these two.
    private static void AllowFrame(HttpContext ctx)
    {
        ctx.Response.Headers.AccessControlAllowOrigin = "*";
        ctx.Response.Headers["Cross-Origin-Resource-Policy"] = "cross-origin";
    }
}
