using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Music.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The windows of a playlist (<c>?do=</c>): <c>add</c> searches the songs that are here and puts the ticked ones in (ticks stay through the next search), <c>rename</c>, <c>delete</c> (it asks), and <c>new</c> at the address without a
/// playlist (<c>/playlist-edit/new</c>). Only the person's own.
/// </summary>
[Page(Start + "{id}", Base.Service.Permissions.Session, MaxBody = 65536), Budget(Calls = 4, Trips = 24, Kb = 250)]
public sealed class PlaylistEditPage(BaseSessionBridge bridge, ReadPlaylistV1 read, ReadLikedSongsV1 liked, ReadMusicSongsV1 songs, AddPlaylistSongsV1 add, CreatePlaylistV1 create, UpdatePlaylistV1 update, DeletePlaylistV1 delete,
    TextCatalog catalog) : Page
{
    private const string Start = "/playlist-edit/", Fresh = "new";
    public const string NewPath = Start + Fresh + "?do=" + Fresh;

    private PlaylistView? _list;
    private string _do = "";
    private string _search = "";
    private readonly List<CheckRow> _rows = [];
    private bool _cut;

    public static string AddressOf(long id) => Start + id.ToString(CultureInfo.InvariantCulture);

    public override async ValueTask Load(PageContext c)
    {
        _do = c.Query("do") ?? "";
        var fresh = c.Route("id") == Fresh;
        if (fresh ? _do != Fresh : _do is not ("add" or "rename" or "delete") || c.Route("id") == PlaylistView.Liked) { c.Fail(Error.NotFound("playlist_not_found", "No such playlist.")); return; }
        if (fresh) return;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _list = await PlaylistView.ReadAsync(c, read, liked, catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage));
        if (_list is not null && _do == "add" && c.Request.HttpContext.Request.Method == "GET") await SearchAsync(c, [], []);
    }

    // the songs found, those of the playlist saying so (ticked again they stay once), under the ticked ones the search no longer shows
    private async ValueTask SearchAsync(PageContext c, IReadOnlyList<string> ticked, IReadOnlyList<(string Value, string Name, string Sub)> kept)
    {
        var already = MediaCards.Plain(catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage), "playlist.already");
        var held = _list!.Songs.Select(x => x.Song.WorkUnitId).ToHashSet();
        var found = (await songs.ExecuteAsync<Jularr.Backend.Data.PageResult<SongV1>>(new ReadMusicSongsParametersV1(search: _search.Length > 0 ? _search : null), c.Ct)).Items;
        _cut = found.Count == Jularr.Backend.Data.PageRequest.MaximumPageSize;
        var rows = found.Where(x => x.IsPlayable).Select(x => (Value: x.WorkUnitId.ToString(CultureInfo.InvariantCulture), Name: x.Title ?? x.AlbumTitle,
            Sub: (held.Contains(x.WorkUnitId) ? already + " \u00b7 " : "") + (x.Artists.Count > 0 ? string.Join(", ", x.Artists) + " \u00b7 " + x.AlbumTitle : x.AlbumTitle))).ToList();
        var listed = rows.Select(x => x.Value).ToHashSet();
        _rows.AddRange(kept.Where(x => !listed.Contains(x.Value)).Concat(rows).Select(x => new CheckRow(x.Value, null, ticked.Contains(x.Value), x.Name, x.Sub)));
    }

    public override async ValueTask<Base.Ui.PageResult> Post(PageContext c, FormData form)
    {
        await Load(c);
        if (_do is not Fresh && _list is null) return Base.Ui.PageResult.Fail(Error.NotFound("playlist_not_found", "No such playlist."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return Base.Ui.PageResult.Fail(Error.Forbidden("no_account"));
        var name = form.Get("name")?.Trim() ?? "";
        try
        {
            if (_do == Fresh)
            {
                if (name.Length == 0) return Base.Ui.PageResult.Redirect(MyLibraryPage.Path + "/musik", "playlist.hint.no_name");
                var made = (await create.ExecuteAsync<CreatePlaylistResultV1>(new MusicParametersV1(), new CreatePlaylistDataV1(name), c.Ct)).PlaylistId;
                // a save leads back to where the person was; the message opens the new one
                return Base.Ui.PageResult.Redirect(MyLibraryPage.Path + "/musik", "listen.hint.saved", action: new HintAction(PlaylistPage.AddressOf(made), "playlist.open"));
            }
            var list = _list!;
            var id = list.Id!.Value;
            var door = PlaylistPage.AddressOf(id);
            if (_do == "delete")
            {
                await delete.ExecuteAsync<UpdateResult>(new PlaylistParametersV1(id), default(NoData), c.Ct);
                return Base.Ui.PageResult.Redirect(MyLibraryPage.Path + "/musik", "playlist.hint.deleted");
            }
            if (_do == "rename")
            {
                if (name.Length == 0) return Base.Ui.PageResult.Redirect(door, "playlist.hint.no_name");
                await update.ExecuteAsync<PlaylistVersionV1>(new PlaylistParametersV1(id), new UpdatePlaylistDataV1(name, list.IsShared, list.Version), c.Ct);
                return Base.Ui.PageResult.Redirect(door, "playlist.hint.renamed");
            }
            var ticked = form.GetAll("song").Where(x => TitlePage.TryId(x, out _)).Distinct().ToList();
            if (form.Get("act") == "add")
            {
                if (ticked.Count == 0) return Base.Ui.PageResult.Redirect(door, "playlist.hint.none_ticked");
                await add.ExecuteAsync<AddPlaylistSongsResultV1>(new PlaylistParametersV1(id), new AddPlaylistSongsDataV1(workUnitIds: [.. ticked.Select(x => long.Parse(x, CultureInfo.InvariantCulture))]), c.Ct);
                return Base.Ui.PageResult.Redirect(door, "playlist.hint.added");
            }
            _search = form.Get("q")?.Trim() ?? "";
            if (_search.Length > 100) _search = _search[..100];
            await SearchAsync(c, ticked, [.. ticked.Select(x => (x, form.Get("name-" + x) ?? x, form.Get("sub-" + x) ?? ""))]);
            return Base.Ui.PageResult.Render();
        }
        catch (KeyNotFoundException) { return Base.Ui.PageResult.Fail(Error.NotFound("playlist_not_found", "No such playlist.")); }
        catch (DataValidationException) { return Base.Ui.PageResult.Redirect(_list?.Id is { } at ? PlaylistPage.AddressOf(at) : MyLibraryPage.Path + "/musik", "playlist.hint.not_saved"); }
        catch (SecurityException) { return Base.Ui.PageResult.Fail(Error.Forbidden("module_off", "The library is off.")); }
        catch (UnauthorizedAccessException) { return Base.Ui.PageResult.Fail(Error.Forbidden("no_account")); }
    }

    public override void Define(PageBody page)
    {
        var close = _list?.Id is { } id ? PlaylistPage.AddressOf(id) : MyLibraryPage.Path + "/musik";
        var here = (_list?.Id is { } own ? AddressOf(own) : Start + Fresh) + "?do=" + _do;
        var title = "playlist." + (_do == "new" ? "new" : _do);
        page.Title(title);
        if (_do == "delete")
        {
            page.AddDialog(new ConfirmDialog("playlist.delete_title", [new Muted(new Say("playlist.delete_text", ("name", _list!.Name)))], "playlist.delete", here, close));
            return;
        }
        if (_do is "new" or "rename")
        {
            var name = new FormControl("name", "listen.playlist_name", Form, ControlKind.Text, 100, _list?.Name ?? "");
            page.AddDialog(new DialogCard(title, close, [new Form(here, name) { Id = "playlist-name" }], [],
                [new Button(_do == "new" ? "listen.playlist_create" : "listen.playlist_save", ButtonKind.Primary) { FormId = "playlist-name", IconName = Ic.Check }], 's'));
            return;
        }
        var parts = new List<IComponent>
        {
            new FormControl("q", "playlist.search", Form, ControlKind.Search, 100, _search).LabelHidden(),
            new Button("playlist.search_go", ButtonKind.Neutral) { Name = "act", Value = "search", IconName = Ic.Search },
        };
        if (_rows.Count == 0) parts.Add(new Muted("playlist.search_nothing"));
        else
        {
            parts.Add(new CheckList("song", "playlist.songs", Form, [.. _rows]));
            // a ticked song keeps its words through the next search
            foreach (var row in _rows) { parts.Add(new HiddenField("name-" + row.Value, row.Text!)); parts.Add(new HiddenField("sub-" + row.Value, row.Sub ?? "")); }
        }
        if (_cut) parts.Add(new Muted("playlist.search_more"));
        page.AddDialog(new DialogCard(title, close, [new Form(here, [.. parts]) { Id = "playlist-add-songs", Layout = "stack" }], [],
            [new Button("playlist.add_ticked", ButtonKind.Primary) { FormId = "playlist-add-songs", IconName = Ic.Plus, Name = "act", Value = "add" }]));
    }
}
