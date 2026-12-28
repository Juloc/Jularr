using System.Globalization;
using System.Security;
using System.Text.RegularExpressions;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Game.V1;
using Jularr.Backend.Service.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The play page of a retro game (docs/plans/games.md, P4): the title line, the emulator frame with one bar below it, and at the side the game, its saves and the controls. The page's script
/// (<c>Assets/game-play.js</c>) runs the game through the doors of <see cref="Game.GamePlayDoors"/>. A game the person may not see is not found; one the browser cannot play says so.
/// Every signed-in role may open it (<see cref="Permissions.Session"/>); the backend checks <c>profile.playback</c> and the modules Library and Emulation for the mapped account.
/// </summary>
// the mapped account (two trips through the session bridge), the game, its title and its saves
[Page(Path, Permissions.Session), Budget(Trips = 8)]
public sealed partial class GamePlayPage(BaseSessionBridge bridge, ReadGameV1 readGame, ReadWorkV1 readWork, ReadGameSaveEntriesV1 readSaves) : Page
{
    public const string Path = "/play/{mediaAssetId:long}";

    private GameV1? _game;
    private WorkDetailsV1? _work;
    private IReadOnlyList<GameSaveEntryV1> _saves = [];
    private Guid _person;
    private string _token = "";
    private bool _off;
    private long? _state;

    public override async ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("mediaAssetId"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) { c.Fail(Error.NotFound("game_not_found", "No such game.")); return; }
        _person = c.Caller!.UserId;
        _token = c.Caller.FormToken;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            _game = await readGame.ExecuteAsync<GameV1>(new GameParametersV1(id), c.Ct);
            _work = await readWork.ExecuteAsync<WorkDetailsV1>(new WorkParametersV1(_game.WorkId), c.Ct);
            if (_game.Emulator is not null) _saves = [.. await readSaves.ExecuteAsync<BaseDataList<GameSaveEntryV1>>(new GameParametersV1(id), c.Ct)];
            _state = StateOf(c.Query("state"), _saves);
        }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("game_not_found", "No such game.")); }
        catch (SecurityException) { _off = true; }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    public override void Define(PageBody page)
    {
        if (_off) { page.Title("game.play.title"); page.Add(new EmptyState(Ic.Gamepad, "game.files.off", "game.files.off_text")); return; }
        if (_game is not { } game || _work is not { } work) { page.Title("game.play.title"); return; }
        if (game.Emulator is not { } emulator)
        {
            page.TitleOf(game.Title);
            page.Add(new EmptyState(Ic.Gamepad, "game.play.not_playable", "game.play.not_playable_text"));
            return;
        }

        var system = GameSystems.Of(emulator, game.FileName);
        page.TitleOf(game.Title).Back(TitlePage.Path + work.Id.ToString(CultureInfo.InvariantCulture)).HeadUnseen();
        page.Add(new GamePlayView(game, work, system, _saves, _person, _token, _state));
    }

    /// <summary>The state <c>?state=</c> asks to load after the start: digits only, and one of the person's own save states of this game; anything else is null and the game starts as usual.</summary>
    public static long? StateOf(string? value, IReadOnlyList<GameSaveEntryV1> saves) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && saves.Any(entry => entry.Id == id && entry.GameSaveTypeId == GameSaveType.State) ? id : null;

    /// <summary>The region named in a file's name, as the known dump lists write it ("Name (USA, Europe).gba"), or null.</summary>
    public static string? RegionOf(string fileName)
    {
        foreach (Match match in Parentheses().Matches(fileName))
        {
            var parts = match.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries);
            if (parts.All(part => Regions.Contains(part))) return string.Join(", ", parts);
        }

        return null;
    }

    private static readonly HashSet<string> Regions = ["World", "USA", "Europe", "Japan", "Germany", "France", "Spain", "Italy", "Australia", "Brazil", "Korea", "China", "Asia", "Netherlands", "Sweden", "Canada", "UK"];

    [GeneratedRegex(@"\(([^()]+)\)")]
    private static partial Regex Parentheses();
}
