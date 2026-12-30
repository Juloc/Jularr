using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Data.User.Reading.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Playback.V1;
using Jularr.Backend.Service.User.Reading.V1;
using Microsoft.AspNetCore.Mvc;

namespace Jularr.Web.Pages;

/// <summary>
/// What the programs of the video player and the reader read while they run, beside their pages: what a cast device queues and a page of a book that is drawn when first shown.
/// Each runs the backend's own service as the signed-in person (<see cref="BaseSessionBridge"/>), so another person's or a hidden file is 404.
/// </summary>
public static class PlayerDoors
{
    public static void MapPlayerDoors(this IEndpointRouteBuilder app)
    {
        // This file and the ones that follow it by the player's own next rule, each with its label and the tracks the device can show.
        app.MapGet("/watch/{mediaAssetId:long}/queue", (long mediaAssetId, int? count, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] ReadPlaybackItemV1 read,
            [FromServices] ReadPlaybackTracksV1 readTracks, [FromServices] TextCatalog catalog) =>
            RunAsync(http, bridge, async ct =>
            {
                var texts = catalog.For(http.RequestServices.GetRequiredService<RequestScope>().Caller?.Language, http.Request.Headers.AcceptLanguage);
                var queue = new List<object>();
                long? next = mediaAssetId;
                for (var index = 0; next is { } current && index <= Math.Clamp(count ?? 3, 0, 6); index++)
                {
                    var item = await read.ExecuteAsync<PlaybackItemV1>(new MediaAssetParametersV1(current), ct);
                    var tracks = await readTracks.ExecuteAsync<BaseDataList<PlaybackTrackV1>>(new MediaAssetParametersV1(current), ct);
                    var unit = MediaCards.UnitText(texts, item.WorkUnitTypeId, item.UnitNumber, item.ParentUnitNumber);
                    queue.Add(new
                    {
                        assetId = item.MediaAssetId,
                        title = item.CanonicalTitle,
                        context = unit is null ? "" : string.IsNullOrWhiteSpace(item.UnitTitle) ? unit : unit + " · " + item.UnitTitle,
                        audio = tracks.Where(track => track.MediaTrackTypeId == MediaTrackType.Audio && track.IsSupported)
                            .Select((track, position) => new { key = track.Key[1..], label = Label(texts, track, position), language = track.LanguageCode ?? track.Language, selected = track.IsSelected }),
                        subtitles = tracks.Where(track => track.MediaTrackTypeId == MediaTrackType.Subtitle && track.IsSupported)
                            .Select((track, position) => new { key = track.Key, label = Label(texts, track, position), language = track.LanguageCode ?? track.Language, forced = track.IsForced, selected = track.IsSelected })
                    });
                    next = item.NextMediaAssetId;
                }

                http.Response.Headers.CacheControl = "private, no-store";
                return Results.Json(queue);
            }));

        // A page of a DjVu book as the picture itself; the browser keeps it for an hour.
        app.MapGet("/reader/{mediaAssetId:long}/page", (long document, string path, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] RenderReadingPageV1 render) =>
            RunAsync(http, bridge, async ct =>
            {
                if (!path.StartsWith(":page/", StringComparison.Ordinal) || !int.TryParse(path.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out var index)) return Results.NotFound();
                var page = await render.ExecuteAsync<ReadingResourceV1>(new ReadingSectionParametersV1(document, index), default, ct);
                http.Response.Headers.CacheControl = "private,max-age=3600";
                http.Response.Headers.XContentTypeOptions = "nosniff";
                return Results.Bytes(page.Bytes, page.ContentType);
            }));
    }

    // the language (or the track's number), the track's own title, its channels, and that it is forced
    private static string Label(TextSet texts, PlaybackTrackV1 track, int index)
    {
        var code = track.LanguageCode ?? track.Language;
        var channels = track.Channels switch { null => null, 1 => "Mono", 2 => "Stereo", 6 => "5.1", 8 => "7.1", { } n => MediaCards.Fill(texts, "video.channels", n) };
        string?[] parts = [code is null ? MediaCards.Fill(texts, "video.track", index + 1) : TitleHead.Language(texts, code), track.Title, channels, track.IsForced ? MediaCards.Plain(texts, "video.kind.forced") : null];
        return string.Join(" · ", parts.Where(part => !string.IsNullOrWhiteSpace(part)).Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private static async Task<IResult> RunAsync(HttpContext http, BaseSessionBridge bridge, Func<CancellationToken, Task<IResult>> run)
    {
        await using var entered = await bridge.EnterAsync(http, http.RequestAborted);
        if (entered is null) return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "authentication_required");
        try
        {
            return await run(http.RequestAborted);
        }
        // the refusals of the services (no right, a module that is off, no such file); anything else is a fault and stays one
        catch (Exception e) when (ServiceError.FromException(e) is { StatusCode: < StatusCodes.Status500InternalServerError or StatusCodes.Status503ServiceUnavailable } error)
        {
            return Results.Problem(statusCode: error.StatusCode, title: error.ValidationCode ?? error.Code);
        }
    }
}
