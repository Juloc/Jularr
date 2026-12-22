using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Music.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// One album for a person (<c>/music/albums/{workId}</c>): the head with the cover, Play, Shuffle and "add to playlist", the songs with their hearts and, beside them, more albums of the same artist.
/// Playing, the hearts and the playlists are the bar's script (<see cref="Components.ListenPlayer"/>); without it the page is a list.
/// </summary>
// the album, its songs, the artist by name and the artist's albums
[Budget(Calls = 4, Trips = 16)]
[Page(Path + "{id}", Permissions.Session)]
public sealed class MusicAlbumPage(BaseSessionBridge bridge, ReadWorkV1 readWork, ReadAlbumSongsV1 readSongs, ReadMusicArtistsV1 readArtists, ReadMusicArtistV1 readArtist) : Page
{
    public const string Path = "/music/albums/";

    private const int CoverWidth = 500;
    private const int MoreAlbums = 6;

    private WorkDetailsV1? _work;
    private IReadOnlyList<SongV1> _songs = [];
    private IReadOnlyList<MusicArtistAlbumV1> _more = [];
    private string _artist = "";
    private bool _off;

    public override async ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) { c.Fail(NotFound()); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            var work = await readWork.ExecuteAsync<WorkDetailsV1>(new WorkParametersV1(id), c.Ct);
            if (work.MediaTypeId != MediaType.Music) { c.Fail(NotFound()); return; }
            _work = work;
            _songs = [.. await readSongs.ExecuteAsync<BaseDataList<SongV1>>(new MusicAlbumParametersV1(id), c.Ct)];
            _artist = _songs.FirstOrDefault(song => song.Artists.Count > 0)?.Artists[0] ?? "";
            if (_artist.Length == 0) return;
            var found = await readArtists.ExecuteAsync<PageResult<MusicArtistItemV1>>(new ReadMusicArtistsParametersV1(1, 12, null, _artist), c.Ct);
            if (found.Items.FirstOrDefault(artist => string.Equals(artist.Name, _artist, StringComparison.OrdinalIgnoreCase)) is not { } named) return;
            var artist = await readArtist.ExecuteAsync<MusicArtistV1>(new MusicArtistParametersV1(named.Id), c.Ct);
            _more = [.. artist.Albums.Where(album => album.WorkId != id).Take(MoreAlbums)];
        }
        catch (KeyNotFoundException) { c.Fail(NotFound()); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_access")); }
        catch (SecurityException) { _off = true; }
    }

    private static Error NotFound() => Error.NotFound("album_not_found", "No such album.");

    public override void Define(PageBody page)
    {
        if (_off) { page.Title("music.title"); page.Add(new EmptyState(Ic.Alert, "music.off", "music.off_text")); return; }
        if (_work is not { } work) { page.Title("music.title"); return; }
        page.TitleOf(work.CanonicalTitle);
        page.WithoutHead();
        page.Add(Head(work));
        if (_more.Count == 0) page.Add(Songs(work));
        else page.Add(new MainSide([Songs(work)], [More()]));
    }

    private IComponent Head(WorkDetailsV1 work) => new Compose((ref Html h) =>
    {
        var tags = new List<string> { h.Plain("music.kind." + (work.AlbumKindId ?? AlbumKind.Album).ToString().ToLowerInvariant()) };
        var wide = new List<string>();
        if (work.ReleaseYear is { } year) tags.Add(year.ToString(CultureInfo.InvariantCulture));
        if (work.Genres?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) is [var genre, ..]) tags.Add(genre);
        if (_songs.Count > 1) { var count = h.Plain("music.songs_count").Replace("{n}", _songs.Count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal); tags.Add(count); wide.Add(count); }
        var total = _songs.Sum(song => song.DurationMs ?? 0);
        if (total > 0) tags.Add(h.Plain("listen.minutes").Replace("{m}", Math.Max(1, (total + 30000) / 60000).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));

        var id = work.Id.ToString(CultureInfo.InvariantCulture);
        var actions = new List<IComponent>();
        if (_songs.Any(song => song.IsPlayable))
        {
            actions.Add(new LinkButton("#songs", "music.play", ButtonKind.Primary) { IconName = Ic.Play, Data = [("data-listen-album", id)], Size = ButtonSize.Large });
            actions.Add(new LinkButton("#songs", "music.shuffle", ButtonKind.Neutral) { IconName = Ic.Shuffle, Data = [("data-listen-album", id), ("data-shuffle", "")], Size = ButtonSize.Large });
        }
        actions.Add(new LinkButton("#songs", "music.to_playlist", ButtonKind.Neutral) { IconName = Ic.Plus, Data = [("data-playlist-album", id)], Size = ButtonSize.Large });
        new CoverHead(AudiobookPage.Cover(work.PosterUrl), work.CanonicalTitle) { BackHref = MusicPage.Path, Sub = string.Join(", ", _songs.FirstOrDefault()?.Artists ?? []), Tags = tags, WideTags = wide, Actions = actions }.Write(ref h);
    });

    private IComponent Songs(WorkDetailsV1 work) => new Compose((ref Html h) =>
    {
        h.Use("listen-player.css");
        if (_songs.Count == 0) { new EmptyState(Ic.Music, "music.no_songs", "music.no_songs_text").Write(ref h); return; }
        var id = work.Id.ToString(CultureInfo.InvariantCulture);
        var discs = _songs.Select(song => song.DiscNumber ?? 1).Distinct().Count() > 1;
        // the base's track list has no key beside a line, so the lines are written here (stopgap: base TrackList with a key at its end)
        h.Open(Tag.Ol); h.Class("track-list music-tracks"u8); h.Set(Attr.Id, "songs"); h.AttrT(Attr.AriaLabel, "music.songs");
        var disc = 0;
        foreach (var song in _songs)
        {
            if (discs && (song.DiscNumber ?? 1) != disc)
            {
                disc = song.DiscNumber ?? 1;
                h.Open(Tag.Li); h.Class("music-disc"u8); h.T("music.disc", ("n", disc)); h.Close(Tag.Li);
            }
            var unit = song.WorkUnitId.ToString(CultureInfo.InvariantCulture);
            var title = song.Title ?? h.Plain("listen.js.song");
            h.Open(Tag.Li);
            h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("track"u8); if (!song.IsPlayable) h.Class("gone"u8);
            h.Set(Attr.Data("song"), unit);
            if (song.IsPlayable) h.Set(Attr.Data("listen-album"), id);
            h.Flag(Attr.Disabled);
            h.Open(Tag.Span); h.Class("track-number"u8);
            h.Open(Tag.Span); h.Class("track-index"u8); h.Text(song.Number.ToString("0.##", CultureInfo.InvariantCulture)); h.Close(Tag.Span);
            Icon.Write(ref h, Ic.Playing);
            h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("track-title"u8); h.Text(title); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("track-time"u8); h.Text(!song.IsPlayable ? h.Plain("music.missing") : song.DurationMs is { } length ? AudiobookPage.Clock(length) : ""); h.Close(Tag.Span);
            h.Close(Tag.Button);
            h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("btn bare icon-only like-key music-like"u8); h.Set(Attr.Data("like"), unit);
            h.Set(Attr.Of("aria-pressed"), song.IsLiked ? "true" : "false"); h.AttrT(Attr.AriaLabel, "listen.like"); h.AttrT(Attr.Title, "listen.like"); h.Flag(Attr.Disabled);
            Icon.Write(ref h, "heart");
            h.Close(Tag.Button);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ol);
    });

    private IComponent More() => new Compose((ref Html h) =>
    {
        h.Open(Tag.Div); h.Class("music-more"u8);
        h.Open(Tag.H2); h.Class("ct"u8); h.Text(h.Plain("music.more_of").Replace("{name}", _artist, StringComparison.Ordinal)); h.Close(Tag.H2);
        new MediaRow([.. _more.Select(album => new MediaCard(album.Title, Path + album.WorkId.ToString(CultureInfo.InvariantCulture))
        {
            Image = AudiobookPage.Cover(album.PosterUrl),
            Year = album.Year?.ToString(CultureInfo.InvariantCulture),
            KindIcon = Ic.Music,
        })]) { Wrap = true }.Write(ref h);
        h.Close(Tag.Div);
    });
}
