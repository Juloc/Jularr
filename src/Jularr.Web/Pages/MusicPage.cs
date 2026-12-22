using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Library.V1;
using Jularr.Backend.Service.User.Music.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The music of the library (<c>/music</c>): "For you" (albums played last, the newest albums, artists), all albums (<c>?tab=albums</c>, with genre and order), all artists (<c>?tab=artists</c>), the liked songs with the playlists (<c>?tab=playlists</c>) and all songs (<c>?tab=songs</c>), a page at a time (<c>&amp;p=2</c>).
/// Search (<c>&amp;q=</c>) is over the albums, on the artists and songs tabs over those.
/// Everything is read by the backend services as the account the base person maps to; the page works without script.
/// </summary>
// recently played, the albums of the library and the artists
[Budget(Calls = 3, Trips = 14)]
[Page(Path, Permissions.Session, MaxBody = 2048)]
public sealed class MusicPage(BaseSessionBridge bridge, ReadRecentMusicV1 readRecent, ReadMusicAlbumsV1 readAlbums, ReadMusicGenresV1 readGenres, ReadMusicSongsV1 readSongs,
    ReadMusicArtistsV1 readArtists, ReadPlaylistsV1 readPlaylists,
    ReadLikedSongsV1 readLiked, CreatePlaylistV1 create) : Page
{
    public const string Path = "/music";

    private const int Recent = 8, Newest = 14, FirstArtists = 12, PageSize = 48, SongPageSize = 100;

    private const string Sheet = "music-filter";

    // the order's address word, its text and its value; the first is the default of its tab
    private static readonly (string Word, string Key, MusicAlbumOrder Order)[] AlbumOrders =
        [("newest", "music.sort.newest", MusicAlbumOrder.Newest), ("title", "music.sort.title", MusicAlbumOrder.Title), ("artist", "music.sort.artist", MusicAlbumOrder.Artist), ("year", "music.sort.year", MusicAlbumOrder.Year)];

    private static readonly (string Word, string Key, MusicSongOrder Order)[] SongOrders =
        [("title", "music.sort.title", MusicSongOrder.Title), ("artist", "music.sort.artist", MusicSongOrder.Artist), ("album", "music.sort.album", MusicSongOrder.Album), ("newest", "music.sort.newest", MusicSongOrder.Newest)];

    private IReadOnlyList<RecentAlbumV1> _recent = [];
    private IReadOnlyList<MusicAlbumItemV1> _albums = [];
    private IReadOnlyList<MusicGenreV1> _genres = [];
    private IReadOnlyList<SongV1> _songs = [];
    private IReadOnlyList<MusicArtistItemV1> _artists = [];
    private IReadOnlyList<PlaylistV1> _playlists = [];
    private string _tab = "", _query = "", _genre = "", _sort = "";
    private int _number = 1, _liked;
    private bool _off;

    public override async ValueTask Load(PageContext c)
    {
        _tab = c.Query("tab") is "albums" or "artists" or "playlists" or "songs" ? c.Query("tab")! : "";
        _number = int.TryParse(c.Query("p"), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? Math.Clamp(number, 1, 100000) : 1;
        _query = c.Query("q")?.Trim() is { Length: <= 100 } typed ? typed : "";
        _genre = _tab == "albums" && c.Query("genre") is { Length: <= 100 } genre ? genre : "";
        var sort = c.Query("sort") ?? "";
        _sort = _tab == "albums" ? AlbumOrders.FirstOrDefault(order => order.Word == sort).Word ?? AlbumOrders[0].Word
            : _tab == "songs" ? SongOrders.FirstOrDefault(order => order.Word == sort).Word ?? SongOrders[0].Word : "";
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            var search = _query.Length > 0 ? _query : null;
            switch (_tab)
            {
                case "playlists":
                    _playlists = (await readPlaylists.ExecuteAsync<PageResult<PlaylistV1>>(new ReadPlaylistsParametersV1(_number, PageSize), c.Ct)).Items;
                    if (_number == 1) _liked = (await readLiked.ExecuteAsync<PageResult<SongV1>>(new ReadLikedSongsParametersV1(1, SongPageSize), c.Ct)).Items.Count;
                    break;
                case "albums":
                    var order = AlbumOrders.First(x => x.Word == _sort).Order;
                    _albums = (await readAlbums.ExecuteAsync<PageResult<MusicAlbumItemV1>>(new ReadMusicAlbumsParametersV1(_number, PageSize, search, _genre.Length > 0 ? _genre : null, order), c.Ct)).Items;
                    _genres = await readGenres.ExecuteAsync<BaseDataList<MusicGenreV1>>(new MusicParametersV1(), c.Ct);
                    break;
                case "songs":
                    _songs = (await readSongs.ExecuteAsync<PageResult<SongV1>>(new ReadMusicSongsParametersV1(_number, SongPageSize, search, SongOrders.First(x => x.Word == _sort).Order), c.Ct)).Items;
                    break;
                case "artists":
                    _artists = (await readArtists.ExecuteAsync<PageResult<MusicArtistItemV1>>(new ReadMusicArtistsParametersV1(_number, PageSize, query: search), c.Ct)).Items;
                    break;
                default:
                    _albums = (await readAlbums.ExecuteAsync<PageResult<MusicAlbumItemV1>>(new ReadMusicAlbumsParametersV1(1, Newest), c.Ct)).Items;
                    _artists = (await readArtists.ExecuteAsync<PageResult<MusicArtistItemV1>>(new ReadMusicArtistsParametersV1(1, FirstArtists), c.Ct)).Items;
                    // without playback there is nothing played to show; the rest of the page stays
                    try { _recent = (await readRecent.ExecuteAsync<PageResult<RecentAlbumV1>>(new ReadRecentMusicParametersV1(1, Recent), c.Ct)).Items; }
                    catch (SecurityException) { }
                    break;
            }
        }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_access")); }
        catch (SecurityException) { _off = true; }
    }

    // "New playlist" of the playlists tab
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var name = form.Get("name").Trim();
        if (name.Length is 0 or > 100) return PageResult.Redirect(Address("playlists"));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { return PageResult.Redirect(MusicPlaylists.Of((await create.ExecuteAsync<CreatePlaylistResultV1>(new MusicParametersV1(), new CreatePlaylistDataV1(name), c.Ct)).PlaylistId)); }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_access")); }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden("no_access")); }
    }

    public override void Define(PageBody page)
    {
        page.Title("music.title");
        if (_off) { page.Add(new EmptyState(Ic.Alert, "music.off", "music.off_text")); return; }
        // stopgap: base MediaListBar has no place for a page's own action, so "New playlist" is laid into its line (music.css)
        if (_tab == "playlists") page.Add(new Compose((ref Html h) =>
        {
            h.Use("music.css");
            h.Open(Tag.Div); h.Class("music-bar-action"u8);
            Bar().Write(ref h);
            new LinkButton(BottomSheet.Opener("new-playlist"), "music.playlist_new", ButtonKind.Primary) { IconName = Ic.Plus }.Write(ref h);
            h.Close(Tag.Div);
        }));
        else page.Add(Bar());
        if (_tab == "albums" && _genres.Count > 0) page.Add(Filter());
        // the marker of the start: a wide screen shows no heading over the tabs (music.css)
        page.Add(new Compose((ref Html h) => { h.Use("music.css"); h.Open(Tag.Div); h.Class("music-start"u8); h.Close(Tag.Div); }));
        switch (_tab)
        {
            case "playlists":
                page.Add(Playlists());
                page.Add(new BottomSheet("new-playlist", "music.playlist_new", new Form(Path,
                [
                    new FormControl("name", "music.f.name", Form, ControlKind.Text, 100).Required(),
                    new Compose((ref Html h) => { h.Open(Tag.Div); h.Class("sheet-foot"u8); new Button("music.create", ButtonKind.Primary).Write(ref h); h.Close(Tag.Div); }),
                ])));
                if (_playlists.Count == 0 && _number == 1) page.Add(new EmptyState(Ic.Music, "music.no_playlists", "music.no_playlists_text"));
                page.Add(new Pager(_playlists.Count == PageSize ? Next() : null));
                break;
            case "albums":
                if (_albums.Count == 0) page.Add(Nothing());
                else
                {
                    page.Add(new Compose((ref Html h) => AlbumCards(ref h, null)));
                    page.Add(new Pager(_albums.Count == PageSize ? Next() : null));
                }
                break;
            case "songs":
                if (_songs.Count == 0) page.Add(Nothing());
                else
                {
                    page.Add(new Compose((ref Html h) => MusicTracks.Write(ref h, _songs, ("listen-songs", "1"), numberByPlace: true)));
                    page.Add(new Pager(_songs.Count == SongPageSize ? Next() : null));
                }
                break;
            case "artists":
                if (_artists.Count == 0) page.Add(Nothing());
                else
                {
                    page.Add(new Compose((ref Html h) => ArtistList(ref h)));
                    page.Add(new Pager(_artists.Count == PageSize ? Next() : null));
                }
                break;
            default:
                if (_albums.Count == 0 && _artists.Count == 0 && _recent.Count == 0) { page.Add(Nothing()); break; }
                if (_recent.Count > 0) page.Add(Tiles());
                if (_albums.Count > 0) page.Add(new Compose((ref Html h) => AlbumCards(ref h, "music.new")));
                if (_artists.Count > 0) page.Add(Faces());
                break;
        }
    }

    // the address of a tab with its search, order and genre
    private static string Address(string tab, string query = "", string sort = "", string genre = "", int number = 1)
    {
        var parts = new List<string>();
        if (tab.Length > 0) parts.Add("tab=" + tab);
        if (query.Length > 0) parts.Add("q=" + Uri.EscapeDataString(query));
        if (sort.Length > 0) parts.Add("sort=" + sort);
        if (genre.Length > 0) parts.Add("genre=" + Uri.EscapeDataString(genre));
        if (number > 1) parts.Add("p=" + number.ToString(CultureInfo.InvariantCulture));
        return parts.Count == 0 ? Path : Path + "?" + string.Join('&', parts);
    }

    // one line on a wide screen: search, the tabs, filter and order
    private IComponent Bar()
    {
        // the search of a tab that has none of its own is the albums'
        var searched = _tab is "artists" or "songs" ? _tab : "albums";
        var keep = new List<(string, string)> { ("tab", searched) };
        if (_sort.Length > 0) keep.Add(("sort", _sort));
        if (_genre.Length > 0) keep.Add(("genre", _genre));
        MediaSortField[] sorts = _tab == "albums" ? [.. AlbumOrders.Select(x => new MediaSortField(x.Key, Address(_tab, _query, x.Word, _genre), x.Word == _sort))]
            : _tab == "songs" ? [.. SongOrders.Select(x => new MediaSortField(x.Key, Address(_tab, _query, x.Word), x.Word == _sort))] : [];
        return new MediaListBar(Path, "music.tabs",
            new NavLink(Path, "music.tab.foryou", _tab.Length == 0),
            new NavLink(Address("albums"), "music.tab.albums", _tab == "albums"),
            new NavLink(Address("artists"), "music.tab.artists", _tab == "artists"),
            new NavLink(Address("playlists"), "music.tab.playlists", _tab == "playlists"),
            new NavLink(Address("songs"), "music.songs", _tab == "songs"))
        {
            Query = _query,
            Keep = keep,
            TopBarSearch = true,
            SortFields = sorts,
            FilterHref = _tab == "albums" && _genres.Count > 0 ? FilterSheet.Opener(Sheet) : null,
            FilterCount = _genre.Length > 0 ? 1 : 0,
        };
    }

    private IComponent Filter()
    {
        var keep = new List<(string, string)> { ("tab", "albums"), ("sort", _sort) };
        if (_query.Length > 0) keep.Add(("q", _query));
        return new FilterSheet(Sheet, "music.filter.title", Path,
            new FilterGroup("genre", "music.filter.genre", [.. _genres.Select(x => new FilterOption(x.Genre, null, x.Genre == _genre, x.Genre, x.Count))], AnyKey: "music.filter.any"))
        {
            Keep = keep,
            ResetHref = Address("albums", _query, _sort),
        };
    }

    // a page past the end is as empty as a library without music; its way back is the first tab
    private IComponent Nothing() => _number > 1
        ? new EmptyState(Ic.Music, "music.no_more", null, Address(_tab, _query), "music.first_page", Ic.Left)
        : _query.Length > 0 || _genre.Length > 0
            ? new EmptyState(Ic.Music, "music.no_match", "music.no_match_text", Address(_tab), "music.reset", Ic.Refresh)
            : new EmptyState(Ic.Music, "music.none", "music.none_text");

    private string Next() => Address(_tab, _query, _sort, _genre, _number + 1);

    private static string Album(long workId) => MusicAlbumPage.Path + workId.ToString(CultureInfo.InvariantCulture);

    // a cover of Jularr's own address at the size of a card
    internal static string? Art(string? url) => AudiobookPage.Cover(url) ?? MediaCards.Image(url, 500);

    private IComponent Tiles() => new Compose((ref Html h) =>
    {
        h.Open(Tag.H2); h.Class("music-title music-recent"u8); h.T("music.recent"); h.Close(Tag.H2);
        h.Open(Tag.Ul); h.Class("music-tiles"u8);
        foreach (var album in _recent)
        {
            h.Open(Tag.Li); h.Open(Tag.A); h.Set(Attr.Href, Album(album.WorkId)); h.Class("card"u8);
            Picture(ref h, AudiobookPage.Cover(album.CoverUrl), "music-pic");
            h.Open(Tag.Span); h.Class("music-names"u8);
            h.Open(Tag.B); h.Set(Attr.Title, album.Title); h.Text(album.Title); h.Close(Tag.B);
            h.Open(Tag.Span); h.Text(string.Join(", ", album.Artists)); h.Close(Tag.Span);
            h.Close(Tag.Span);
            h.Close(Tag.A); h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
    });

    private void AlbumCards(ref Html h, string? titleKey)
    {
        h.Open(Tag.Div); h.Class("music-albums"u8);
        var cards = _albums.Select(album => new MediaCard(album.Title, Album(album.WorkId))
        {
            Image = Art(album.CoverUrl),
            Kind = string.Join(", ", album.Artists.Select(artist => artist.Name)),
            KindIcon = Ic.Music,
        }).ToArray();
        new MediaRow(cards) { TitleKey = titleKey, Wrap = titleKey is null, AllHref = titleKey is null ? null : Address("albums") }.Write(ref h);
        h.Close(Tag.Div);
    }

    // one row on the start, as the albums' row: the same fade and keys, the pictures round
    private IComponent Faces() => new Compose((ref Html h) =>
    {
        h.Open(Tag.Div); h.Class("music-faces"u8);
        new MediaRow([.. _artists.Select(artist => new MediaCard(artist.Name, ArtistAddress(artist.Id)) { Image = AudiobookPage.Cover(artist.PictureUrl), KindIcon = Ic.Music })])
        {
            TitleKey = "music.tab.artists",
            AllHref = Path + "?tab=artists",
        }.Write(ref h);
        h.Close(Tag.Div);
    });

    // the liked songs first, then the own playlists and the shared ones of others; a playlist shows up to four covers
    // (stopgap: base MediaCard with a picture of four)
    private IComponent Playlists() => new Compose((ref Html h) =>
    {
        // the albums' grid and card, so both have one size
        h.Use("music.css");
        h.Open(Tag.Div); h.Class("music-albums"u8);
        h.Open(Tag.Section); h.Class("media-row"u8);
        h.Open(Tag.Div); h.Class("media-wrap"u8);
        h.Open(Tag.Ul); h.Class("media-list"u8);
        if (_number == 1)
        {
            var liked = h.Plain("music.songs_count").Replace("{n}", _liked < SongPageSize ? _liked.ToString(CultureInfo.InvariantCulture) : SongPageSize.ToString(CultureInfo.InvariantCulture) + "+", StringComparison.Ordinal);
            ListCard(ref h, MusicLikedPage.Path, h.Plain("music.liked"), liked, null);
        }
        foreach (var playlist in _playlists)
        {
            var count = h.Plain("music.songs_count").Replace("{n}", playlist.SongCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            ListCard(ref h, MusicPlaylists.Of(playlist.Id), playlist.Name, playlist.IsOwn ? count : playlist.OwnerName + " · " + count, playlist.CoverUrls);
        }
        h.Close(Tag.Ul);
        h.Close(Tag.Div);
        h.Close(Tag.Section);
        h.Close(Tag.Div);
    });

    // without covers it is the liked songs: a filled heart on the accent colour
    // (stopgap: the markup of base MediaCard, which takes one picture only, with a picture of four)
    private static void ListCard(ref Html h, string href, string name, string line, IReadOnlyList<string>? covers)
    {
        h.Open(Tag.Li); h.Open(Tag.Div); h.Class("media-card"u8);
        h.Open(Tag.Div); h.Class("media-body"u8); h.Class("media-plate"u8); h.Class("card"u8);
        h.Open(Tag.Div); h.Class("media-pic"u8); h.Class("music-mosaic"u8);
        if (covers is null) { h.Class("music-heart"u8); Icon.Write(ref h, "heart"); }
        else if (covers.Count == 0) Icon.Write(ref h, Ic.Music);
        else
        {
            if (covers.Count >= 4) h.Class("four"u8);
            foreach (var cover in covers.Take(covers.Count >= 4 ? 4 : 1))
            {
                h.Open(Tag.Img); h.Set(Attr.Src, AudiobookPage.Cover(cover) ?? ""); h.Set(Attr.Alt, ""); h.Set(Attr.Of("loading"), "lazy"); h.Close(Tag.Img);
            }
        }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("media-pill"u8);
        h.Open(Tag.H3); h.Class("media-title"u8);
        h.Open(Tag.A); h.Class("media-link"u8); h.Set(Attr.Href, href); h.Set(Attr.Title, name); h.Text(name); h.Close(Tag.A);
        h.Close(Tag.H3);
        h.Open(Tag.Div); h.Class("media-meta"u8); h.Open(Tag.Span); h.Class("media-kind"u8); h.Open(Tag.Span); h.Text(line); h.Close(Tag.Span); h.Close(Tag.Span); h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div); h.Close(Tag.Li);
    }

    private static string ArtistAddress(long id) => MusicArtistPage.Path + id.ToString(CultureInfo.InvariantCulture);

    private void ArtistList(ref Html h)
    {
        h.Open(Tag.Ul); h.Class("music-artists"u8);
        foreach (var artist in _artists)
        {
            h.Open(Tag.Li); h.Open(Tag.A); h.Set(Attr.Href, ArtistAddress(artist.Id));
            Picture(ref h, AudiobookPage.Cover(artist.PictureUrl), "music-face");
            h.Open(Tag.B); h.Set(Attr.Title, artist.Name); h.Text(artist.Name); h.Close(Tag.B);
            h.Close(Tag.A); h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
    }

    // a picture that is missing leaves the music note
    private static void Picture(ref Html h, string? source, string look)
    {
        h.Open(Tag.Span); h.Class("music-pic-box"u8); h.Class(look);
        Icon.Write(ref h, Ic.Music);
        if (source is not null) { h.Open(Tag.Img); h.Set(Attr.Src, source); h.Set(Attr.Alt, ""); h.Set(Attr.Of("loading"), "lazy"); h.Close(Tag.Img); }
        h.Close(Tag.Span);
    }
}
