using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Music.V1;
using Microsoft.AspNetCore.Mvc;

namespace Jularr.Web;

/// <summary>
/// The two cover addresses of the old host, served here so the pages' posters need no other host: a provider's image from the cache (<c>/api/v1/covers/external?u=&amp;w=</c>) and a kept image of a Work
/// (<c>/api/v1/covers/{workId}/{name}?v=</c>). Each runs the same backend service as the old host as the signed-in person (<see cref="BaseSessionBridge"/>) and writes its file with the same
/// writer (<see cref="ServiceApi.WriteCacheableFile"/>): entity tag, cache time, 304. No account answers 401; a forbidden or missing cover the status the service's error maps to (403, 404), as on the old host.
/// </summary>
public static class CoverEndpoints
{
    public static void MapCovers(this WebApplication app)
    {
        app.MapGet("/api/v1/covers/external", (string u, int? w, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] ReadExternalCoverV1 read) =>
            ServeAsync(http, bridge, ct => read.ExecuteAsync<WorkCoverFileV1>(new ExternalCoverParametersV1(u, w), ct)));
        app.MapGet("/api/v1/covers/{workId:long}/{name}", (long workId, string name, string? v, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] ReadWorkCoverV1 read) =>
            ServeAsync(http, bridge, ct => read.ExecuteAsync<WorkCoverFileV1>(new WorkCoverParametersV1(workId, name, v), ct)));
        // the artist's page: the artist's picture and the covers of the albums the library lacks
        app.MapGet("/api/v1/music/artists/{personId:long}/picture", (long personId, int? w, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] ReadMusicArtistPictureV1 read) =>
            ServeAsync(http, bridge, ct => read.ExecuteAsync<WorkCoverFileV1>(new MusicArtistPictureParametersV1(personId, w), ct)));
        app.MapGet("/api/v1/music/artists/{personId:long}/missing/{releaseGroupId}/cover", (long personId, string releaseGroupId, int? w, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] ReadMissingAlbumCoverV1 read) =>
            ServeAsync(http, bridge, ct => read.ExecuteAsync<WorkCoverFileV1>(new MusicMissingAlbumParametersV1(personId, releaseGroupId, w), ct)));
    }

    private static async Task<IResult> ServeAsync(HttpContext http, BaseSessionBridge bridge, Func<CancellationToken, Task<WorkCoverFileV1>> read)
    {
        await using var scope = await bridge.EnterAsync(http, http.RequestAborted);
        if (scope is null) return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "authentication_required");
        try
        {
            return ServiceApi.WriteCacheableFile(http, await read(http.RequestAborted));
        }
        // the answers the old host gives for these: no usable account or profile (401), a module that is off or a right that is missing (403), a cover that is not there (404); anything else is a fault and stays one
        catch (Exception e) when (ServiceError.FromException(e) is { StatusCode: StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden or StatusCodes.Status404NotFound } error)
        {
            return Results.Problem(statusCode: error.StatusCode, title: error.Code);
        }
    }
}
