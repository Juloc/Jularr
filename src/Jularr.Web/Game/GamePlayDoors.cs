using System.Globalization;
using System.Text.Json;
using Base.Core;
using Base.Service;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.Fields.Playback;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Game.V1;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace Jularr.Web.Game;

/// <summary>
/// The doors of the play page (docs/plans/games.md, P4), under <c>/play/{id}/</c> beside the page (<c>/api/v1</c> is the old host's where both run under one address): the ROM, the save memory, the save states with their pictures, the controls of the game's system and the play time. Each runs the backend's own
/// service as the signed-in person (<see cref="BaseSessionBridge"/>), so another person's or a hidden game is 404. Content travels as raw bytes in both directions, within the backend's limits, and is private.
/// A write also needs the session's form token in <see cref="TokenHeader"/> and comes from the app's own page (SEC-04).
/// </summary>
public static class GamePlayDoors
{
    public const string TokenHeader = "X-Base-Token";

    /// <summary>The revision of the content, on the answers that give a save.</summary>
    public const string RevisionHeader = "X-Revision";

    private static readonly int MaxData = GameFields.Data.MaximumLength!.Value;
    private static readonly int MaxPicture = GameFields.Picture.MaximumLength!.Value;
    private const int MaxName = 1024;

    // two lists of at most twenty short entries
    private const int MaxControls = 2048;

    private sealed record Controls(string[]? Keyboard, string[]? Gamepad);

    public static void MapGamePlay(this IEndpointRouteBuilder app)
    {
        var doors = app.MapGroup("/play/{mediaAssetId:long}");

        doors.MapGet("/rom", (long mediaAssetId, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] ReadGameV1 game, [FromServices] ReadGameFileV1 file) =>
            ReadAsync(http, bridge, async ct =>
            {
                var source = await game.ExecuteAsync<GameV1>(new GameParametersV1(mediaAssetId), ct);
                var rom = await file.ExecuteAsync<GameFileV1>(new GameFileParametersV1(mediaAssetId, source.FileName), ct);
                if (rom.Mark is null) return Results.Stream(rom.Content, "application/octet-stream");
                // only this answer may stay: in the browser's own cache, and asked again with every start, after the checks above
                http.Response.Headers.CacheControl = "private, no-cache";
                return Results.Stream(rom.Content, "application/octet-stream", entityTag: new EntityTagHeaderValue(rom.Mark));
            }));

        doors.MapGet("/memory", (long mediaAssetId, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] ReadGameV1 game, [FromServices] ReadGameSaveV1 save) =>
            ReadAsync(http, bridge, async ct =>
            {
                // no save yet and no such game are told apart first
                await game.ExecuteAsync<GameV1>(new GameParametersV1(mediaAssetId), ct);
                try { return Content(http, await save.ExecuteAsync<GameSaveV1>(new GameSaveParametersV1(mediaAssetId, GameSaveType.Memory), ct)); }
                catch (KeyNotFoundException) { return Results.NoContent(); }
            }));

        doors.MapPut("/memory", (long mediaAssetId, long? basedOn, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] UpdateGameSaveV1 save) =>
            WriteAsync(http, bridge, MaxData, async (body, ct) => Written(await save.ExecuteAsync<GameSaveWriteResultV1>(
                new GameSaveParametersV1(mediaAssetId, GameSaveType.Memory), new UpdateGameSaveDataV1(body, basedOn), ct))));

        // The body is the picture (its length in "picture", 0 for none) followed by the state.
        doors.MapPost("/states", (long mediaAssetId, int? picture, bool? automatic, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] CreateGameSaveStateV1 create) =>
            WriteAsync(http, bridge, MaxData + MaxPicture, async (body, ct) =>
            {
                var head = picture ?? 0;
                if (head < 0 || head > body.Length) return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "invalid_request");
                if (head > MaxPicture || body.Length - head > MaxData) return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "too_large");
                var data = new CreateGameSaveStateDataV1(body[head..], null, head > 0 ? body[..head] : null, automatic == true);
                return Written(await create.ExecuteAsync<GameSaveWriteResultV1>(new GameParametersV1(mediaAssetId), data, ct));
            }));

        doors.MapGet("/saves/entries/{entryId:long}/data", (long mediaAssetId, long entryId, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] ReadGameSaveEntryV1 read) =>
            ReadAsync(http, bridge, async ct => Content(http, await read.ExecuteAsync<GameSaveV1>(new GameSaveEntryParametersV1(mediaAssetId, entryId), ct))));

        doors.MapGet("/saves/entries/{entryId:long}/picture", (long mediaAssetId, long entryId, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] ReadGameSavePictureV1 read) =>
            ReadAsync(http, bridge, async ct => ServiceApi.WriteCacheableFile(http, await read.ExecuteAsync<GameSavePictureV1>(new GameSaveEntryParametersV1(mediaAssetId, entryId), ct))));

        // The new name is the body, as text; an empty one takes the name away.
        doors.MapPut("/saves/entries/{entryId:long}/name", (long mediaAssetId, long entryId, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] RenameGameSaveStateV1 rename) =>
            WriteAsync(http, bridge, MaxName, async (body, ct) =>
            {
                var name = System.Text.Encoding.UTF8.GetString(body).Trim();
                await rename.ExecuteAsync<UpdateResult>(new GameSaveEntryParametersV1(mediaAssetId, entryId), new RenameGameSaveStateDataV1(name.Length > 0 ? name : null), ct);
                return Results.NoContent();
            }));

        doors.MapDelete("/saves/entries/{entryId:long}", (long mediaAssetId, long entryId, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] DeleteGameSaveStateV1 delete) =>
            WriteAsync(http, bridge, 0, async (_, ct) =>
            {
                await delete.ExecuteAsync<UpdateResult>(new GameSaveEntryParametersV1(mediaAssetId, entryId), new NoData(), ct);
                return Results.NoContent();
            }));

        doors.MapPost("/saves/entries/{entryId:long}/current", (long mediaAssetId, long entryId, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] RestoreGameSaveVersionV1 restore) =>
            WriteAsync(http, bridge, 0, async (_, ct) => Written(await restore.ExecuteAsync<GameSaveWriteResultV1>(new GameSaveEntryParametersV1(mediaAssetId, entryId), new NoData(), ct))));

        // The controls belong to the system of this game, so every game of it shows the same.
        doors.MapGet("/controls", (long mediaAssetId, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] ReadGameV1 game, [FromServices] ReadGameControlsV1 read) =>
            ReadAsync(http, bridge, async ct =>
            {
                var controls = await read.ExecuteAsync<GameControlsV1>(await SystemAsync(game, mediaAssetId, ct), ct);
                return Results.Json(new { controls.Keyboard, controls.Gamepad });
            }));

        // The body is what differs from the default, as JSON { "keyboard": ["8=x"], "gamepad": [] }.
        doors.MapPut("/controls", (long mediaAssetId, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] ReadGameV1 game, [FromServices] UpdateGameControlsV1 update) =>
            WriteAsync(http, bridge, MaxControls, async (body, ct) =>
            {
                var system = await SystemAsync(game, mediaAssetId, ct);
                Controls? sent;
                try { sent = JsonSerializer.Deserialize<Controls>(body, JsonSerializerOptions.Web); }
                catch (JsonException) { sent = null; }
                if (sent?.Keyboard is not { } keyboard || sent.Gamepad is not { } gamepad) return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "invalid_request");
                await update.ExecuteAsync<UpdateResult>(system, new GameControlsDataV1(keyboard, gamepad), ct);
                return Results.NoContent();
            }));

        doors.MapDelete("/controls", (long mediaAssetId, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] ReadGameV1 game, [FromServices] ResetGameControlsV1 reset) =>
            WriteAsync(http, bridge, 0, async (_, ct) =>
            {
                await reset.ExecuteAsync<UpdateResult>(await SystemAsync(game, mediaAssetId, ct), new NoData(), ct);
                return Results.NoContent();
            }));

        doors.MapPost("/play-time", (long mediaAssetId, int seconds, HttpContext http, [FromServices] BaseSessionBridge bridge, [FromServices] RecordGamePlayV1 record) =>
            WriteAsync(http, bridge, 0, async (_, ct) =>
            {
                await record.ExecuteAsync<UpdateResult>(new GameParametersV1(mediaAssetId), new RecordGamePlayDataV1(seconds), ct);
                return Results.NoContent();
            }));
    }

    private static async Task<GameControlsParametersV1> SystemAsync(ReadGameV1 read, long mediaAssetId, CancellationToken ct)
    {
        var game = await read.ExecuteAsync<GameV1>(new GameParametersV1(mediaAssetId), ct);
        return new GameControlsParametersV1(game.Emulator ?? throw new KeyNotFoundException("The game is not played in the browser."));
    }

    private static IResult Content(HttpContext http, GameSaveV1 save)
    {
        http.Response.Headers[RevisionHeader] = save.Revision.ToString(CultureInfo.InvariantCulture);
        return Results.Bytes(save.Data, "application/octet-stream");
    }

    private static IResult Written(GameSaveWriteResultV1 written) => Results.Json(new { written.IsCurrent, written.Revision, written.EntryId });

    private static async Task<IResult> ReadAsync(HttpContext http, BaseSessionBridge bridge, Func<CancellationToken, Task<IResult>> read)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return await RunAsync(http, bridge, read);
    }

    private static async Task<IResult> WriteAsync(HttpContext http, BaseSessionBridge bridge, int max, Func<byte[], CancellationToken, Task<IResult>> write)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        var request = http.Request;
        var ct = http.RequestAborted;

        // by headers alone, before anything is asked of the database
        if (!RequestChecks.SameOriginForm(request) || !RequestChecks.FetchSiteOk(request)) return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "request_refused");

        var scope = http.RequestServices.GetRequiredService<RequestScope>();
        scope.Enter();
        var app = http.RequestServices.GetRequiredService<AppId>();
        var session = Cookies.ReadSession(app, request);
        var caller = await scope.ResolveCallerAsync(session.Value, ct);
        if (scope.NewSessionToken is { } fresh) Cookies.WriteSession(http.Response, request, app, fresh, session.Framed);
        if (caller is null) return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "authentication_required");
        if (!RequestChecks.TokenEquals(request.Headers[TokenHeader], caller.FormToken)) return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "request_refused");

        if (request.ContentLength > max) return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "too_large");
        using var bytes = new MemoryStream((int)(request.ContentLength ?? 0));
        try
        {
            if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = max;
            await new LimitedBody(request.Body, max).CopyToAsync(bytes, ct);
        }
        catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge) { return Results.Problem(statusCode: e.StatusCode, title: "too_large"); }

        return await RunAsync(http, bridge, token => write(bytes.ToArray(), token));
    }

    private static async Task<IResult> RunAsync(HttpContext http, BaseSessionBridge bridge, Func<CancellationToken, Task<IResult>> run)
    {
        await using var entered = await bridge.EnterAsync(http, http.RequestAborted);
        if (entered is null) return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "authentication_required");
        try
        {
            return await run(http.RequestAborted);
        }
        // the refusals of the services, with the old host's status (a wrong input, no right, no such game or save); anything else is a fault and stays one
        catch (Exception e) when (ServiceError.FromException(e) is { StatusCode: < StatusCodes.Status500InternalServerError or StatusCodes.Status503ServiceUnavailable } error)
        {
            return Results.Problem(statusCode: error.StatusCode, title: error.ValidationCode ?? error.Code);
        }
    }
}
