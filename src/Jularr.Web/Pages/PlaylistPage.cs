using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Music.V1;
using Jularr.Web.Components;

namespace Jularr.Web.Pages;

/// <summary>A playlist as its page shows it: its songs in order, each with the key it is moved and removed by (the liked songs: the song itself).</summary>
public sealed record PlaylistView(long? Id, string Name, bool IsShared, long Version, IReadOnlyList<(long Key, SongV1 Song)> Songs, bool More)
{
    /// <summary>The word of the address of the liked songs, in place of a number.</summary>
    public const string Liked = "liked";

    // the services give at most 100 at once; so many liked songs does the page read
    private const int LikedPages = 20;

    /// <summary>The person's own playlist, or the liked songs; null after <see cref="PageContext.Fail"/> (also for a shared one of somebody else: there is no page of it).</summary>
    public static async ValueTask<PlaylistView?> ReadAsync(PageContext c, ReadPlaylistV1 read, ReadLikedSongsV1 liked, TextSet texts)
    {
        var word = c.Route("id");
        long id = 0;
        if (word != Liked && !TitlePage.TryId(word, out id)) { Missing(c); return null; }
        try
        {
            if (word == Liked)
            {
                var songs = new List<(long, SongV1)>();
                var page = 1;
                int got;
                do
                {
                    var part = (await liked.ExecuteAsync<Jularr.Backend.Data.PageResult<SongV1>>(new ReadLikedSongsParametersV1(page), c.Ct)).Items;
                    got = part.Count;
                    songs.AddRange(part.Select(x => (x.WorkUnitId, x)));
                }
                while (got == Jularr.Backend.Data.PageRequest.MaximumPageSize && ++page <= LikedPages);
                return new(null, MediaCards.Plain(texts, "playlist.liked"), false, 0, songs, got == Jularr.Backend.Data.PageRequest.MaximumPageSize);
            }
            var found = await read.ExecuteAsync<PlaylistDetailV1>(new PlaylistParametersV1(id), c.Ct);
            if (!found.Playlist.IsOwn) { Missing(c); return null; }
            return new(id, found.Playlist.Name, found.Playlist.IsShared, found.Playlist.Version, [.. found.Items.Select(x => (x.ItemId, x.Song))], false);
        }
        catch (KeyNotFoundException) { Missing(c); }
        catch (SecurityException) { c.Fail(Error.Forbidden("module_off", "The library is off.")); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
        return null;
    }

    private static void Missing(PageContext c) => c.Fail(Error.NotFound("playlist_not_found", "No such playlist."));
}

/// <summary>
/// The page of a playlist (<c>/playlist/{id}</c>) and of the liked songs (<c>/playlist/liked</c>): the head of an album's page, then the songs in parts of <see cref="PerPage"/>. A press on a song plays from there on; a song dragged elsewhere is saved at
/// once; taking one out can be taken back. Adding, renaming and deleting are windows (<see cref="PlaylistEditPage"/>). Only the person's own.
/// </summary>
[Page(Start + "{id}", Base.Service.Permissions.Session, MaxBody = 2048), Budget(Calls = 21, Trips = 90, Kb = 450)]
public sealed class PlaylistPage(BaseSessionBridge bridge, ReadPlaylistV1 read, ReadLikedSongsV1 liked, StartPlayQueueV1 start, ReadPlayQueueV1 queue, AddPlaylistSongsV1 add, MovePlaylistSongV1 move, RemovePlaylistSongV1 remove, TextCatalog catalog) : Page
{
    public const int PerPage = 100;
    private const string Start = "/playlist/", ListId = "playlist-songs", PlayForm = "playlist-play";

    private PlaylistView? _list;
    private TextSet _texts = TextSet.Empty;
    private int _page = 1;

    public static string AddressOf(long id) => Start + id.ToString(CultureInfo.InvariantCulture);
    public const string LikedPath = Start + PlaylistView.Liked;

    private string Door => _list!.Id is { } id ? AddressOf(id) : LikedPath;

    public override async ValueTask Load(PageContext c)
    {
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _list = await PlaylistView.ReadAsync(c, read, liked, _texts);
        if (_list is null) return;
        _page = int.TryParse(c.Query("page"), NumberStyles.None, CultureInfo.InvariantCulture, out var page) ? Math.Clamp(page, 1, Math.Max(1, (_list.Songs.Count + PerPage - 1) / PerPage)) : 1;
    }

    public override async ValueTask<Base.Ui.PageResult> Post(PageContext c, FormData form)
    {
        await Load(c);      // a post comes without it: only the person's own playlist is changed or played
        if (_list is not { } list) return Base.Ui.PageResult.Fail(Error.NotFound("playlist_not_found", "No such playlist."));
        var door = Door;
        var here = TitlePage.TryId(form.Get("page"), out var page) && page > 1 ? door + "?page=" + page.ToString(CultureInfo.InvariantCulture) : door;
        long? Number(string name) => TitlePage.TryId(form.Get(name) is { Length: > 0 } posted ? posted : c.Query(name), out var number) ? number : null;
        var act = form.Get("act") is { Length: > 0 } wanted ? wanted : c.Query("act");
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return Base.Ui.PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            var from = Number("start");
            if (from is not null || act is "play" or "shuffle")
            {
                var shuffle = from is null && act == "shuffle";
                await start.ExecuteAsync<PlayQueueVersionV1>(new MusicParametersV1(),
                    list.Id is { } id ? new StartPlayQueueDataV1(playlistId: id, startWorkUnitId: from, shuffle: shuffle) : new StartPlayQueueDataV1(liked: true, startWorkUnitId: from, shuffle: shuffle), c.Ct);
                var now = await queue.ExecuteAsync<PlayQueueV1>(new MusicParametersV1(), c.Ct);
                return Base.Ui.PageResult.Redirect(now.Items.FirstOrDefault(x => x.ItemId == now.CurrentItemId)?.Song.MediaAssetId is { } asset ? "/Player/" + asset.ToString(CultureInfo.InvariantCulture) : here);
            }
            // the liked songs have no order of their own and are taken out by their heart
            if (list.Id is not { } playlist) return Base.Ui.PageResult.Fail(Error.Invalid("invalid", "Nothing was chosen."));
            var keys = list.Songs.Select(x => x.Key).ToList();
            if (act == "move" && Number("item") is { } moved && keys.Contains(moved))
            {
                var before = Number("before");
                if (before is null && Number("after") is { } after)
                {
                    keys.Remove(moved);
                    var at = keys.IndexOf(after);
                    before = at >= 0 && at + 1 < keys.Count ? keys[at + 1] : null;
                }
                await move.ExecuteAsync<PlaylistVersionV1>(new PlaylistSongParametersV1(playlist, moved), new MovePlayQueueItemDataV1(before), c.Ct);
                return Base.Ui.PageResult.Redirect(here);
            }
            if (act == "remove" && Number("item") is { } item && keys.IndexOf(item) is var index and >= 0)
            {
                var unit = list.Songs[index].Song.WorkUnitId;
                await remove.ExecuteAsync<PlaylistVersionV1>(new PlaylistSongParametersV1(playlist, item), default(NoData), c.Ct);
                var undo = door + "?act=undo&unit=" + unit.ToString(CultureInfo.InvariantCulture) + (index + 1 < keys.Count ? "&before=" + keys[index + 1].ToString(CultureInfo.InvariantCulture) : "");
                return Base.Ui.PageResult.Redirect(here, "playlist.hint.removed", action: new HintAction(undo, "listen.undo", Post: true));
            }
            if (act == "undo" && Number("unit") is { } back)
            {
                await add.ExecuteAsync<AddPlaylistSongsResultV1>(new PlaylistParametersV1(playlist), new AddPlaylistSongsDataV1(workUnitIds: [back]), c.Ct);
                if (Number("before") is { } next && keys.Contains(next))
                {
                    // it went to the end: from there to where it stood
                    var added = (await read.ExecuteAsync<PlaylistDetailV1>(new PlaylistParametersV1(playlist), c.Ct)).Items.First(x => x.Song.WorkUnitId == back);
                    await move.ExecuteAsync<PlaylistVersionV1>(new PlaylistSongParametersV1(playlist, added.ItemId), new MovePlayQueueItemDataV1(next), c.Ct);
                }
                return Base.Ui.PageResult.Redirect(here);
            }
            return Base.Ui.PageResult.Fail(Error.Invalid("invalid", "Nothing was chosen."));
        }
        catch (KeyNotFoundException) { return Base.Ui.PageResult.Fail(Error.NotFound("playlist_not_found", "No such playlist.")); }
        catch (DataValidationException) { return Base.Ui.PageResult.Redirect(here, "title.hint.play_none"); }
        catch (SecurityException) { return Base.Ui.PageResult.Fail(Error.Forbidden("module_off", "Playback is off.")); }
        catch (UnauthorizedAccessException) { return Base.Ui.PageResult.Fail(Error.Forbidden("no_account")); }
    }

    public override void Define(PageBody page)
    {
        var list = _list!;
        var door = Door;
        var songs = list.Songs;
        page.TitleOf(list.Name);
        page.Place(LibraryKind.PlaceOf(MyLibraryPage.Path, LibraryKind.All.First(k => k.Key == "musik")));
        page.WithoutHead();

        var count = MediaCards.Fill(_texts, "listen.playlist_count", list.More ? songs.Count.ToString(CultureInfo.InvariantCulture) + "+" : songs.Count);
        var length = songs.Sum(x => x.Song.DurationMs ?? 0);
        List<MediaTag> tags = [new(count)];
        if (length > 0) tags.Add(new(TitleHead.Length(_texts, (int)(length / 60000))));
        var cover = songs.Select(x => MediaCards.Image(x.Song.CoverUrl, 500)).FirstOrDefault(x => x is not null);
        var playable = songs.Any(x => x.Song.IsPlayable);
        PostButton Key(string key, ButtonKind kind, string icon, string act) => new(door, key) { Kind = kind, Mini = false, IconName = icon, Fields = [("act", act)] };
        var edit = list.Id is { } own ? PlaylistEditPage.AddressOf(own) : null;
        page.Add(new MediaHero(list.Name, "")
        {
            Look = MediaHeroLook.Wide, Poster = cover, SquarePoster = true, PosterSign = Ic.Music, Tags = [.. tags],
            PrimaryPost = playable ? Key("title.play", ButtonKind.Primary, "play", "play") : null,
            Actions =
            [
                .. playable ? new IComponent[] { Key("title.shuffle", ButtonKind.Neutral, Ic.Shuffle, "shuffle") } : [],
                .. edit is null ? [] : new IComponent[] { new LinkButton(edit + "?do=add", "playlist.add", ButtonKind.Neutral) { IconName = Ic.Plus, Dialog = true } },
            ],
            MenuItems = edit is null ? [] : [MenuItem.Link("playlist.rename", edit + "?do=rename", Ic.Edit, dialog: true), MenuItem.Link("playlist.delete", edit + "?do=delete", Ic.Trash, danger: true, dialog: true)],
        });

        if (songs.Count == 0)
        {
            page.Add(edit is null
                ? new EmptyState(Ic.Music, "playlist.liked_empty", "playlist.liked_empty_text")
                : new EmptyState(Ic.Music, "playlist.empty", "playlist.empty_text", edit + "?do=add", "playlist.add") { Dialog = true });
            return;
        }

        page.Add(new Form(door) { Id = PlayForm });
        var shown = songs.Skip((_page - 1) * PerPage).Take(PerPage).Select((x, at) => Row(x.Key, x.Song, door));
        page.Add(new PlaylistSongs(ListId, PlayForm, list.Id is not null, _page > 1 ? door + "?page=" + _page.ToString(CultureInfo.InvariantCulture) : door, [.. shown]));
        page.Add(FavoriteHearts.Script);
        page.Add(new Pager(_page * PerPage < songs.Count ? door + "?page=" + (_page + 1).ToString(CultureInfo.InvariantCulture) : null) { Into = ListId });
    }

    private PlaylistSongRow Row(long key, SongV1 x, string door)
    {
        var name = string.IsNullOrWhiteSpace(x.Title) ? MediaCards.UnitText(_texts, WorkUnitType.Track, x.Number, null)! : x.Title;
        var artists = string.Join(", ", x.Artists);
        var item = key.ToString(CultureInfo.InvariantCulture);
        var unit = x.WorkUnitId.ToString(CultureInfo.InvariantCulture);
        var page = _page.ToString(CultureInfo.InvariantCulture);
        var album = TitlePlayPage.Door(x.AlbumWorkId);
        return new PlaylistSongRow(key, x.WorkUnitId, name, artists.Length > 0 ? artists + " \u00b7 " + x.AlbumTitle : x.AlbumTitle, MediaCards.Image(x.CoverUrl, 250),
            x.DurationMs is > 0 and { } length ? TitleUnits.Clock(length) : null, SongHeartPage.Door(x.WorkUnitId), x.IsLiked,
        [
            .. _list!.Id is null ? [] : new[] { MenuItem.Post("playlist.remove", door, Ic.X, false, ("act", "remove"), ("item", item), ("page", page)) },
            MenuItem.Post(x.IsLiked ? "listen.unlike" : "listen.like", SongHeartPage.Door(x.WorkUnitId), x.IsLiked ? "heart" : Ic.HeartLine, false, (MediaHeart.Field, x.IsLiked ? "false" : "true"), ("back", _page > 1 ? door + "?page=" + page : door)),
            .. !x.IsPlayable ? [] : new[]
            {
                MenuItem.Post("title.play_next", album, Ic.SkipNext, false, ("back", door), ("next", unit)),
                MenuItem.Post("title.play_later", album, Ic.List, false, ("back", door), ("later", unit)),
                MenuItem.Link("listen.add", PlaylistAddPage.Song(x.WorkUnitId, door), Ic.Plus, dialog: true),
            },
            MenuItem.Link("artist.to_album", TitlePage.AddressOf(x.AlbumWorkId) + "?from=" + Uri.EscapeDataString(door), Ic.Music),
            .. x.ArtistRefs.Select(artist => TitleArtist.ArtistLink(_texts, artist, door)),
        ]);
    }
}
