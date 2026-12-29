using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Music.V1;
using Jularr.Web.Components;

namespace Jularr.Web.Pages;

/// <summary>
/// The window of the playlists, opened at a song (<c>?song=</c>): the person's own playlists, the last used first, a tick at those that hold it (a press puts it in or takes it out), and a new one by name. With <c>?queue=1</c> it saves the queue
/// under a name; with <c>?album=</c> or <c>?list=</c> (a playlist) all songs of that go in. The answer of a press says what was done and takes it back with one key (a single song) or leads to the playlist. While something plays the program of the bar sends the form itself, so nothing reloads.
/// </summary>
[Page(Path, Base.Service.Permissions.Session, MaxBody = 2048), Budget(Calls = 4, Trips = 16)]
public sealed class PlaylistAddPage(BaseSessionBridge bridge, ReadPlaylistsV1 playlists, ReadPlaylistV1 readPlaylist, ReadSongPlaylistsV1 holding, AddPlaylistSongsV1 add, RemovePlaylistSongV1 remove, CreatePlaylistV1 create, ReadPlayQueueV1 queue, TextCatalog catalog) : Page
{
    public const string Path = "/playlist-add";
    private const string Tick = "\u2713";

    private long? _song;
    private string _source = "";      // "album=7" or "list=3": all songs of it, else one song or the queue
    private string _back = "/";
    private IReadOnlyList<PickRow> _rows = [];

    public static string Song(long unit, string back) => Path + "?song=" + unit.ToString(CultureInfo.InvariantCulture) + "&back=" + Uri.EscapeDataString(back);
    public static string Queue(string back) => Path + "?queue=1&back=" + Uri.EscapeDataString(back);
    public static string Album(long work, string back) => Path + "?album=" + work.ToString(CultureInfo.InvariantCulture) + "&back=" + Uri.EscapeDataString(back);
    public static string List(long playlist, string back) => Path + "?list=" + playlist.ToString(CultureInfo.InvariantCulture) + "&back=" + Uri.EscapeDataString(back);

    // which songs as a whole are meant, from the address: null for one song or the queue
    private static (bool Album, long Id)? Source(PageContext c) =>
        TitlePage.TryId(c.Query("album"), out var album) ? (true, album) : TitlePage.TryId(c.Query("list"), out var list) ? (false, list) : null;

    public override async ValueTask Load(PageContext c)
    {
        _back = RequestChecks.LocalOrNull(c.Query("back")) ?? "/";
        if (c.Query("queue") is not null) return;
        var source = Source(c);
        long song = 0;
        if (source is { } all) _source = (all.Album ? "album=" : "list=") + all.Id.ToString(CultureInfo.InvariantCulture);
        else if (!TitlePage.TryId(c.Query("song"), out song)) { c.Fail(Error.NotFound("song_not_found", "No such song.")); return; }
        else _song = song;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        var texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        try
        {
            var own = (await playlists.ExecuteAsync<Jularr.Backend.Data.PageResult<PlaylistV1>>(new ReadPlaylistsParametersV1(), c.Ct)).Items.Where(x => x.IsOwn).OrderByDescending(x => x.UpdatedAt);
            var held = _song is null ? [] : (await holding.ExecuteAsync<BaseDataList<SongPlaylistV1>>(new MusicSongParametersV1(song), c.Ct)).ToDictionary(x => x.PlaylistId, x => x.ItemId);
            if (source is { Album: false } from) own = own.Where(x => x.Id != from.Id).OrderByDescending(x => x.UpdatedAt);
            _rows = [.. own.Select(x => Row(texts, x, held.TryGetValue(x.Id, out var item) ? item : null))];
        }
        catch (SecurityException) { c.Fail(Error.Forbidden("module_off", "The library is off.")); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    // a row that holds the song carries the item too, so the press says which to take out
    private static PickRow Row(TextSet texts, PlaylistV1 playlist, long? item)
    {
        var id = playlist.Id.ToString(CultureInfo.InvariantCulture);
        var cover = playlist.CoverUrls.Select(url => MediaCards.Image(url, 250)).OfType<string>().FirstOrDefault();
        return new PickRow(item is { } held ? id + ":" + held.ToString(CultureInfo.InvariantCulture) : id, playlist.Name)
        {
            Sign = cover is null ? CoverThumb.Without(Ic.Music, square: true) : new CoverThumb(cover) { Square = true, Sign = Ic.Music },
            Sub = MediaCards.Fill(texts, "listen.playlist_count", playlist.SongCount), End = item is null ? null : Tick,
            EditHref = PlaylistPage.AddressOf(playlist.Id),
        };
    }

    public override async ValueTask<Base.Ui.PageResult> Post(PageContext c, FormData form)
    {
        var back = RequestChecks.LocalOrNull(c.Query("back")) ?? "/";
        var saving = c.Query("queue") is not null;
        long? song = TitlePage.TryId(c.Query("song"), out var unit) ? unit : null;
        var source = Source(c);
        if (!saving && song is null && source is null) return Base.Ui.PageResult.Fail(Error.NotFound("song_not_found", "No such song."));
        // the key of the answer's message posts its choice in the address
        var name = form.Get("name")?.Trim();
        var choice = (form.Get("playlist") is { Length: > 0 } picked ? picked : c.Query("playlist"))?.Split(':');
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return Base.Ui.PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            long id;
            if (source is { } all)
            {
                var data = all.Album ? new AddPlaylistSongsDataV1(albumWorkId: all.Id)
                    : new AddPlaylistSongsDataV1(workUnitIds: [.. (await readPlaylist.ExecuteAsync<PlaylistDetailV1>(new PlaylistParametersV1(all.Id), c.Ct)).Items.Select(x => x.Song.WorkUnitId)]);
                if (!string.IsNullOrEmpty(name)) id = (await create.ExecuteAsync<CreatePlaylistResultV1>(new MusicParametersV1(), new CreatePlaylistDataV1(name), c.Ct)).PlaylistId;
                else if (choice is null || !TitlePage.TryId(choice[0], out id)) return Base.Ui.PageResult.Fail(Error.Invalid("invalid", "Nothing was chosen."));
                await add.ExecuteAsync<AddPlaylistSongsResultV1>(new PlaylistParametersV1(id), data, c.Ct);
                return Base.Ui.PageResult.Redirect(back, "listen.hint.added", action: new HintAction(PlaylistPage.AddressOf(id), "playlist.open"));
            }
            if (!string.IsNullOrEmpty(name))
            {
                long[] songs = song is { } one ? [one] : [.. (await queue.ExecuteAsync<PlayQueueV1>(new MusicParametersV1(), c.Ct)).Items.Select(x => x.Song.WorkUnitId).Distinct()];
                if (songs.Length == 0) return Base.Ui.PageResult.Redirect(back, "listen.hint.no_songs");
                id = (await create.ExecuteAsync<CreatePlaylistResultV1>(new MusicParametersV1(), new CreatePlaylistDataV1(name), c.Ct)).PlaylistId;
                await add.ExecuteAsync<AddPlaylistSongsResultV1>(new PlaylistParametersV1(id), new AddPlaylistSongsDataV1(workUnitIds: songs), c.Ct);
                if (saving) return Base.Ui.PageResult.Redirect(back, "listen.hint.saved", action: new HintAction(PlaylistPage.AddressOf(id), "playlist.open"));
            }
            else if (song is null || choice is null || !TitlePage.TryId(choice[0], out id)) return Base.Ui.PageResult.Fail(Error.Invalid("invalid", "Nothing was chosen."));
            else if (choice.Length > 1)
            {
                if (!TitlePage.TryId(choice[1], out var item)) return Base.Ui.PageResult.Fail(Error.Invalid("invalid", "Nothing was chosen."));
                await remove.ExecuteAsync<PlaylistVersionV1>(new PlaylistSongParametersV1(id, item), default(NoData), c.Ct);
                return Done("listen.hint.removed", id.ToString(CultureInfo.InvariantCulture));
            }
            else await add.ExecuteAsync<AddPlaylistSongsResultV1>(new PlaylistParametersV1(id), new AddPlaylistSongsDataV1(workUnitIds: [song.Value]), c.Ct);

            var added = (await holding.ExecuteAsync<BaseDataList<SongPlaylistV1>>(new MusicSongParametersV1(song!.Value), c.Ct)).First(x => x.PlaylistId == id);
            return Done("listen.hint.added", id.ToString(CultureInfo.InvariantCulture) + ":" + added.ItemId.ToString(CultureInfo.InvariantCulture));
        }
        catch (KeyNotFoundException) { return Base.Ui.PageResult.Fail(Error.NotFound("playlist_not_found", "No such playlist.")); }
        catch (DataValidationException) { return Base.Ui.PageResult.Redirect(back, "listen.js.not_added"); }
        catch (SecurityException) { return Base.Ui.PageResult.Fail(Error.Forbidden("not_yours", "That playlist is not yours.")); }
        catch (UnauthorizedAccessException) { return Base.Ui.PageResult.Fail(Error.Forbidden("no_account")); }

        Base.Ui.PageResult Done(string hint, string undo) =>
            Base.Ui.PageResult.Redirect(back, hint, action: new HintAction(Song(song!.Value, back) + "&playlist=" + Uri.EscapeDataString(undo), "listen.undo", Post: true));
    }

    public override void Define(PageBody page)
    {
        var parts = new List<IComponent>(3);
        if (_rows.Count > 0) parts.Add(new PickList("playlist", _rows) { TitleKey = "listen.add" });
        var queued = _song is null && _source.Length == 0;
        parts.Add(new FormControl("name", queued ? "listen.playlist_name" : "listen.playlist_new", Form, ControlKind.Text, 100).LabelHidden());
        parts.Add(new Button(queued ? "listen.playlist_save" : "listen.playlist_create", ButtonKind.Primary) { IconName = Ic.Plus });
        var form = new Form(_song is { } song ? Song(song, _back) : queued ? Queue(_back) : Path + "?" + _source + "&back=" + Uri.EscapeDataString(_back), [.. parts]);
        var title = queued ? "listen.save_queue" : "listen.add";
        page.Title(title).AddDialog(new DialogCard(title, _back, [new El(Tag.Div, form).Set(Attr.Data("playlist-add"), "")], [], [], 's'));
    }
}
