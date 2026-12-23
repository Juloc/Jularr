using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Game.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// Game files (stage 2, user page): every file of the games libraries with its system and size, 100 to a page (<c>?page=</c>), read-only. Each file names its game where it has one;
/// "Spielen" opens the play page (<see cref="GamePlayPage"/>) for the file of a game; a file without its game yet still starts the emulator of the old host (<c>/Game/Files/{file}</c>). A file the browser cannot play says why.
/// Every signed-in role may open it (<see cref="Permissions.Session"/>); the backend checks <c>profile.playback</c> and the modules Library and Emulation for the mapped account, a person with no mapped account gets "no account",
/// and with a module off the page says so. Data: <see cref="ReadGameFilesV1"/> inside <see cref="BaseSessionBridge"/>.
/// </summary>
// the mapped account (two trips through the session bridge) and the one read
[Page(Path, Permissions.Session), Budget(Trips = 4)]
public sealed class GameFilesPage(BaseSessionBridge bridge, ReadGameFilesV1 read) : Page
{
    public const string Path = "/games/files";
    public const int PageSize = 100;

    private int _number = 1;
    private bool _off, _more;
    private IReadOnlyList<GameLibraryFileV1> _files = [];

    /// <summary>Where "Spielen" leads: the play page of the file's game, else the old host's player for the file itself; null when the browser cannot play it.</summary>
    public static string? PlayHref(GameLibraryFileV1 file) => file.Emulator is null ? null
        : file.MediaAssetId is { } asset ? "/play/" + asset.ToString(CultureInfo.InvariantCulture) : "/Game/Files/" + file.StoredFileId.ToString(CultureInfo.InvariantCulture);

    public override async ValueTask Load(PageContext c)
    {
        var number = c.QueryInt("page") ?? 1;
        _number = number is >= 1 and <= 10000 ? number : 1;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            var result = await read.ExecuteAsync<PageResult<GameLibraryFileV1>>(new ReadGameFilesParametersV1(_number, PageSize), c.Ct);
            _files = result.Items;
            _more = result.Items.Count == PageSize;
        }
        catch (SecurityException) { _off = true; }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    private static readonly Column<GameLibraryFileV1>[] Columns =
    [
        new("game.files.name", static (ref Html h, GameLibraryFileV1 file) => h.Text(file.FileName)) { KeepWide = true },
        new("game.files.game", static (ref Html h, GameLibraryFileV1 file) => h.Text(file.Title ?? "–")),
        new("game.files.system", static (ref Html h, GameLibraryFileV1 file) => h.Text(file.System ?? "–")) { Width = ColumnWidth.Narrow, PhoneHide = true },
        new("game.files.size", static (ref Html h, GameLibraryFileV1 file) => h.Text(Fmt.Bytes(ref h, file.SizeBytes))) { Width = ColumnWidth.Narrow, End = true, From = ColumnFrom.M },
        new("game.files.play", static (ref Html h, GameLibraryFileV1 file) =>
        {
            if (PlayHref(file) is { } href) new LinkButton(href, "game.files.start", ButtonKind.Tonal).Write(ref h);
            else Badge.Neutral(file.NeedsBios ? "game.files.needs_bios" : "game.files.not_playable").Write(ref h);
        }) { Width = ColumnWidth.Medium },
    ];

    public override void Define(PageBody page)
    {
        page.Title("game.files.title");
        // this page leads to the play page, so it records itself for the play page's <b-back>: else "Zurück" there goes one step back in the history, to this list, instead of to the game
        page.Add(new Compose((ref Html h) => h.Use("c/MediaBack.js")));
        if (_off) { page.Add(new EmptyState(Ic.Grid, "game.files.off", "game.files.off_text")); return; }
        page.Add(new Table<GameLibraryFileV1>(_files, Columns, "game.files.empty")
        {
            Empty = new EmptyState(Ic.Grid, "game.files.empty", "game.files.empty_text"),
            Foot = new Pager(_more ? Path + "?page=" + (_number + 1).ToString(CultureInfo.InvariantCulture) : null),
        });
    }
}
