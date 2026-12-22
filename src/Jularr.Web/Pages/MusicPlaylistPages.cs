using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Logic;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Music.V1;

namespace Jularr.Web.Pages;

/// <summary>What the playlist pages share: the addresses, reading one playlist as the account of the person, and the words for a length.</summary>
internal static class MusicPlaylists
{
    internal const string Path = "/music/playlists/";

    internal static string Of(long id) => Path + id.ToString(CultureInfo.InvariantCulture);

    internal static string List => MusicPage.Path + "?tab=playlists";

    internal static Error NotFound() => Error.NotFound("playlist_not_found", "No such playlist.");

    internal static bool TryId(PageContext c, out long id) => long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;

    /// <summary>Null after the page was failed, or with <paramref name="off"/> when the module is off.</summary>
    internal static async ValueTask<(PlaylistDetailV1? Playlist, bool Off)> ReadAsync(PageContext c, BaseSessionBridge bridge, ReadPlaylistV1 read)
    {
        if (!TryId(c, out var id)) { c.Fail(NotFound()); return default; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return default; }
        try { return (await read.ExecuteAsync<PlaylistDetailV1>(new PlaylistParametersV1(id), c.Ct), false); }
        catch (KeyNotFoundException) { c.Fail(NotFound()); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_access")); }
        catch (SecurityException) { return (null, true); }
        return default;
    }

    /// <summary>A change of the owner's: done as the person's account, then back to <paramref name="next"/>.</summary>
    internal static async ValueTask<PageResult> ChangeAsync(PageContext c, BaseSessionBridge bridge, Func<long, Task> change, string next)
    {
        if (!TryId(c, out var id)) return PageResult.Fail(NotFound());
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await change(id); }
        catch (KeyNotFoundException) { return PageResult.Fail(NotFound()); }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_access")); }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden("no_access")); }
        catch (DataValidationException) { return PageResult.Again(new Error(ErrorKind.Invalid, "outdated", "The playlist was changed meanwhile.", TextKey: "music.playlist_outdated")); }
        return PageResult.Redirect(next);
    }

    internal static void Off(PageBody page)
    {
        page.Title("music.title");
        page.Add(new EmptyState(Ic.Alert, "music.off", "music.off_text"));
    }

    internal static List<string> Tags(ref Html h, int songs, long durationMs)
    {
        var tags = new List<string> { h.Plain("music.songs_count").Replace("{n}", songs.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) };
        if (durationMs > 0) tags.Add(h.Plain("listen.minutes").Replace("{m}", Math.Max(1, (durationMs + 30000) / 60000).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
        return tags;
    }
}

/// <summary>
/// One playlist (<c>/music/playlists/{id}</c>): the album page's head and track list. Its owner also puts it in order (<c>?edit=1</c>, one post per move or removal), renames, shares and deletes it; another person only hears it.
/// </summary>
[Budget(Calls = 1, Trips = 8)]
[Page(MusicPlaylists.Path + "{id}", Permissions.Session, MaxBody = 1024)]
public sealed class MusicPlaylistPage(BaseSessionBridge bridge, ReadPlaylistV1 read, MovePlaylistSongV1 move, RemovePlaylistSongV1 remove) : Page
{
    private PlaylistDetailV1? _detail;
    private bool _off, _edit;

    public override async ValueTask Load(PageContext c)
    {
        (_detail, _off) = await MusicPlaylists.ReadAsync(c, bridge, read);
        _edit = c.Query("edit") == "1" && _detail?.Playlist.IsOwn == true;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(form.Get("item"), NumberStyles.None, CultureInfo.InvariantCulture, out var item)) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        var op = form.Get("op");
        if (op is not ("up" or "down" or "remove")) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        return await MusicPlaylists.ChangeAsync(c, bridge, async id =>
        {
            if (op == "remove") { await remove.ExecuteAsync<PlaylistVersionV1>(new PlaylistSongParametersV1(id, item), default(NoData), c.Ct); return; }
            var items = (await read.ExecuteAsync<PlaylistDetailV1>(new PlaylistParametersV1(id), c.Ct)).Items.Select(entry => entry.ItemId).ToList();
            var at = items.IndexOf(item);
            if (at < 0 || (op == "up" ? at == 0 : at == items.Count - 1)) return;
            long? before = op == "up" ? items[at - 1] : at + 2 < items.Count ? items[at + 2] : null;
            await move.ExecuteAsync<PlaylistVersionV1>(new PlaylistSongParametersV1(id, item), new MovePlayQueueItemDataV1(before), c.Ct);
        }, Address(c) + "?edit=1");
    }

    private static string Address(PageContext c) => MusicPlaylists.Path + c.Route("id");

    public override void Define(PageBody page)
    {
        if (_off) { MusicPlaylists.Off(page); return; }
        if (_detail is not { } detail) { page.Title("music.title"); return; }
        page.TitleOf(detail.Playlist.Name);
        page.WithoutHead();
        page.Add(Head(detail));
        page.Add(Songs(detail));
    }

    private IComponent Head(PlaylistDetailV1 detail) => new Compose((ref Html h) =>
    {
        var playlist = detail.Playlist;
        var id = playlist.Id.ToString(CultureInfo.InvariantCulture);
        var tags = MusicPlaylists.Tags(ref h, playlist.SongCount, playlist.DurationMs);
        if (playlist.IsShared) tags.Add(h.Plain("music.shared"));
        var actions = detail.Items.Any(entry => entry.Song.IsPlayable) ? MusicTracks.PlayKeys("listen-playlist", id) : [];
        if (playlist.IsOwn)
        {
            var self = MusicPlaylists.Of(playlist.Id);
            // in order mode the way out stands alone; everything else of the owner's is behind "More"
            actions.Add(_edit ? new LinkButton(self, "music.done", ButtonKind.Neutral) { IconName = Ic.Check, Size = ButtonSize.Large }
                : new Menu("music.more",
                    MenuItem.Link("music.order", self + "?edit=1", Ic.Sort),
                    MenuItem.Link("music.rename", self + "/edit", Ic.Edit),
                    MenuItem.Link("music.delete", self + "/delete", Ic.Trash, danger: true)) { Kind = ButtonKind.Neutral });
        }
        h.Use("music.css");
        new CoverHead(AudiobookPage.Cover(playlist.CoverUrls.FirstOrDefault()), playlist.Name) { BackHref = MusicPlaylists.List, Sub = playlist.IsOwn ? null : playlist.OwnerName, Tags = tags, Actions = actions }.Write(ref h);
    });

    private IComponent Songs(PlaylistDetailV1 detail) => new Compose((ref Html h) =>
    {
        if (detail.Items.Count == 0) { new EmptyState(Ic.Music, "music.playlist_empty", "music.playlist_empty_text").Write(ref h); return; }
        var songs = detail.Items.Select(entry => entry.Song).ToList();
        MusicTracks.Keys? keys = !_edit ? null : (ref Html w, int index) =>
        {
            var address = MusicPlaylists.Of(detail.Playlist.Id);
            var item = detail.Items[index].ItemId.ToString(CultureInfo.InvariantCulture);
            PostButton.Write(ref w, address, "sort.up", ButtonKind.Quiet, Ic.ArrowUp, true, ("item", item), ("op", "up"));
            PostButton.Write(ref w, address, "sort.down", ButtonKind.Quiet, Ic.ArrowDown, true, ("item", item), ("op", "down"));
            PostButton.Write(ref w, address, "music.remove", ButtonKind.Quiet, Ic.X, true, ("item", item), ("op", "remove"));
        };
        MusicTracks.Write(ref h, songs, ("listen-playlist", detail.Playlist.Id.ToString(CultureInfo.InvariantCulture)), numberByPlace: true, keys: keys);
    });
}

/// <summary>The owner renames a playlist and says whether others may hear it.</summary>
[Budget(Calls = 1, Trips = 8)]
[Page(MusicPlaylists.Path + "{id}/edit", Permissions.Session, MaxBody = 2048)]
public sealed class MusicPlaylistEditPage(BaseSessionBridge bridge, ReadPlaylistV1 read, UpdatePlaylistV1 update) : Page
{
    private PlaylistV1? _playlist;
    private bool _off;

    public override async ValueTask Load(PageContext c)
    {
        var (detail, off) = await MusicPlaylists.ReadAsync(c, bridge, read);
        (_playlist, _off) = (detail?.Playlist, off);
        if (_playlist is { IsOwn: false }) c.Fail(Error.Forbidden("no_access"));
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var name = form.Get("name").Trim();
        if (name.Length is 0 or > 100) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", new Dictionary<string, string> { ["name"] = name.Length == 0 ? "required" : "too_long" }));
        if (!long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version)) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        var shared = form.GetAll("shared").Contains("on");
        return await MusicPlaylists.ChangeAsync(c, bridge,
            async id => await update.ExecuteAsync<PlaylistVersionV1>(new PlaylistParametersV1(id), new UpdatePlaylistDataV1(name, shared, version), c.Ct),
            MusicPlaylists.Path + c.Route("id"));
    }

    public override void Define(PageBody page)
    {
        if (_off) { MusicPlaylists.Off(page); return; }
        if (_playlist is not { } playlist) { page.Title("music.title"); return; }
        var self = MusicPlaylists.Of(playlist.Id);
        page.Title("music.rename").Back(self).Layout("narrow stack");
        page.Add(new Form(self + "/edit",
        [
            new HiddenField("version", playlist.Version.ToString(CultureInfo.InvariantCulture)),
            new FormControl("name", "music.f.name", Form, ControlKind.Text, 100, playlist.Name).Required(),
            new CheckList("shared", "music.f.sharing", Form, [new CheckRow("on", "music.f.shared", playlist.IsShared)]),
            new ActionBar(null, null, [new LinkButton(self, "common.cancel", ButtonKind.Quiet), new Button("common.save", ButtonKind.Primary)]),
        ]));
    }
}

/// <summary>The question before a playlist is deleted.</summary>
[Budget(Calls = 1, Trips = 8)]
[Page(MusicPlaylists.Path + "{id}/delete", Permissions.Session, MaxBody = 1024)]
public sealed class MusicPlaylistDeletePage(BaseSessionBridge bridge, ReadPlaylistV1 read, DeletePlaylistV1 delete) : Page
{
    private PlaylistV1? _playlist;
    private bool _off;

    public override async ValueTask Load(PageContext c)
    {
        var (detail, off) = await MusicPlaylists.ReadAsync(c, bridge, read);
        (_playlist, _off) = (detail?.Playlist, off);
        if (_playlist is { IsOwn: false }) c.Fail(Error.Forbidden("no_access"));
    }

    public override ValueTask<PageResult> Post(PageContext c, FormData form) =>
        MusicPlaylists.ChangeAsync(c, bridge, async id => await delete.ExecuteAsync<UpdateResult>(new PlaylistParametersV1(id), default(NoData), c.Ct), MusicPlaylists.List);

    public override void Define(PageBody page)
    {
        if (_off) { MusicPlaylists.Off(page); return; }
        if (_playlist is not { } playlist) { page.Title("music.title"); return; }
        var self = MusicPlaylists.Of(playlist.Id);
        page.Title("music.delete").AddDialog(new ConfirmDialog("music.delete_title", [new Muted(new Say("music.delete_text", ("name", playlist.Name)))], "music.delete", self + "/delete", self, icon: Ic.Trash, problem: Form.Problem)
        {
            TitleValues = [("name", playlist.Name)],
        });
    }
}

/// <summary>The liked songs (<c>/music/liked</c>), latest first, a page at a time.</summary>
[Budget(Calls = 1, Trips = 8)]
[Page(Path, Permissions.Session)]
public sealed class MusicLikedPage(BaseSessionBridge bridge, ReadLikedSongsV1 read) : Page
{
    public const string Path = "/music/liked";

    private const int PageSize = 100;

    private IReadOnlyList<SongV1> _songs = [];
    private int _number = 1;
    private bool _off;

    public override async ValueTask Load(PageContext c)
    {
        _number = int.TryParse(c.Query("p"), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? Math.Clamp(number, 1, 100000) : 1;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _songs = (await read.ExecuteAsync<PageResult<SongV1>>(new ReadLikedSongsParametersV1(_number, PageSize), c.Ct)).Items; }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_access")); }
        catch (SecurityException) { _off = true; }
    }

    public override void Define(PageBody page)
    {
        if (_off) { MusicPlaylists.Off(page); return; }
        page.Title("music.liked");
        page.WithoutHead();
        page.Add(new Compose((ref Html h) =>
        {
            var actions = _songs.Any(song => song.IsPlayable) ? MusicTracks.PlayKeys("listen-liked", "1") : [];
            h.Use("music.css");
            // the head has no picture of its own: its box shows the liked tile's heart (music.css)
            h.Open(Tag.Div); h.Class("music-liked-head"u8);
            new CoverHead(null, h.Plain("music.liked")) { BackHref = MusicPlaylists.List, Actions = actions }.Write(ref h);
            h.Close(Tag.Div);
        }));
        page.Add(new Compose((ref Html h) =>
        {
            if (_songs.Count == 0) new EmptyState(Ic.Music, _number > 1 ? "music.no_more" : "music.liked_none", _number > 1 ? null : "music.liked_none_text").Write(ref h);
            else MusicTracks.Write(ref h, _songs, ("listen-liked", "1"), numberByPlace: true);
        }));
        page.Add(new Pager(_songs.Count == PageSize ? Path + "?p=" + (_number + 1).ToString(CultureInfo.InvariantCulture) : null));
    }
}
