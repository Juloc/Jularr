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
/// The music of the library (<c>/music</c>): "For you" (albums played last, the newest albums, artists), all albums (<c>?tab=albums</c>) and all artists (<c>?tab=artists</c>), a page at a time (<c>&amp;p=2</c>).
/// Everything is read by the backend services as the account the base person maps to; the page works without script.
/// </summary>
// recently played, the albums of the library and the artists
[Budget(Calls = 3, Trips = 12)]
[Page(Path, Permissions.Session)]
public sealed class MusicPage(BaseSessionBridge bridge, ReadRecentMusicV1 readRecent, ReadLibraryV1 readLibrary, ReadMusicArtistsV1 readArtists) : Page
{
    public const string Path = "/music";

    private const int Recent = 8, Newest = 14, FirstArtists = 12, PageSize = 48;

    private IReadOnlyList<RecentAlbumV1> _recent = [];
    private IReadOnlyList<LibraryItemV1> _albums = [];
    private IReadOnlyList<MusicArtistItemV1> _artists = [];
    private string _tab = "";
    private int _number = 1;
    private bool _off;

    public override async ValueTask Load(PageContext c)
    {
        _tab = c.Query("tab") is "albums" or "artists" ? c.Query("tab")! : "";
        _number = int.TryParse(c.Query("p"), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? Math.Clamp(number, 1, 100000) : 1;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            if (_tab != "artists")
            {
                var size = _tab == "albums" ? PageSize : Newest;
                _albums = (await readLibrary.ExecuteAsync<PageResult<LibraryItemV1>>(new ReadLibraryParametersV1([MediaType.Music], page: _tab == "albums" ? _number : 1, pageSize: size), c.Ct)).Items;
            }
            if (_tab != "albums")
            {
                _artists = (await readArtists.ExecuteAsync<PageResult<MusicArtistItemV1>>(new ReadMusicArtistsParametersV1(_tab == "artists" ? _number : 1, _tab == "artists" ? PageSize : FirstArtists), c.Ct)).Items;
            }
            if (_tab.Length == 0)
            {
                // without playback there is nothing played to show; the rest of the page stays
                try { _recent = (await readRecent.ExecuteAsync<PageResult<RecentAlbumV1>>(new ReadRecentMusicParametersV1(1, Recent), c.Ct)).Items; }
                catch (SecurityException) { }
            }
        }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_access")); }
        catch (SecurityException) { _off = true; }
    }

    public override void Define(PageBody page)
    {
        page.Title("music.title");
        if (_off) { page.Add(new EmptyState(Ic.Alert, "music.off", "music.off_text")); return; }
        page.Add(new Tabs("music.tabs",
            new NavLink(Path, "music.tab.foryou", _tab.Length == 0),
            new NavLink(Path + "?tab=albums", "music.tab.albums", _tab == "albums"),
            new NavLink(Path + "?tab=artists", "music.tab.artists", _tab == "artists")));
        switch (_tab)
        {
            case "albums":
                if (_albums.Count == 0) page.Add(Nothing());
                else
                {
                    page.Add(new Compose((ref Html h) => AlbumCards(ref h, null)));
                    page.Add(new Pager(_albums.Count == PageSize ? Next() : null));
                }
                break;
            case "artists":
                if (_artists.Count == 0) page.Add(Nothing());
                else
                {
                    page.Add(new Compose((ref Html h) => ArtistList(ref h, null)));
                    page.Add(new Pager(_artists.Count == PageSize ? Next() : null));
                }
                break;
            default:
                if (_albums.Count == 0 && _artists.Count == 0 && _recent.Count == 0) { page.Add(Nothing()); break; }
                if (_recent.Count > 0) page.Add(Tiles());
                if (_albums.Count > 0) page.Add(new Compose((ref Html h) => AlbumCards(ref h, "music.new")));
                if (_artists.Count > 0) page.Add(new Compose((ref Html h) => ArtistList(ref h, "music.tab.artists")));
                break;
        }
    }

    // a page past the end is as empty as a library without music; its way back is the first tab
    private IComponent Nothing() => _number > 1
        ? new EmptyState(Ic.Music, "music.no_more", null, Path + "?tab=" + _tab, "music.first_page", Ic.Left)
        : new EmptyState(Ic.Music, "music.none", "music.none_text");

    private string Next() => Path + "?tab=" + _tab + "&p=" + (_number + 1).ToString(CultureInfo.InvariantCulture);

    private static string Album(long workId) => MusicAlbumPage.Path + workId.ToString(CultureInfo.InvariantCulture);

    private IComponent Tiles() => new Compose((ref Html h) =>
    {
        h.Open(Tag.H2); h.Class("music-title"u8); h.T("music.recent"); h.Close(Tag.H2);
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
        var cards = _albums.Select(album => new MediaCard(album.Title, Album(album.Id))
        {
            Image = MediaCards.Image(album.PosterUrl, 500),
            Year = album.ReleaseYear?.ToString(CultureInfo.InvariantCulture),
            KindIcon = Ic.Music,
        }).ToArray();
        new MediaRow(cards) { TitleKey = titleKey, Wrap = titleKey is null, AllHref = titleKey is null ? null : Path + "?tab=albums" }.Write(ref h);
        h.Close(Tag.Div);
    }

    private void ArtistList(ref Html h, string? titleKey)
    {
        if (titleKey is not null)
        {
            h.Open(Tag.H2); h.Class("music-title"u8);
            h.Open(Tag.A); h.Set(Attr.Href, Path + "?tab=artists"); h.T(titleKey); h.Close(Tag.A);
            h.Close(Tag.H2);
        }
        h.Open(Tag.Ul); h.Class("music-artists"u8); if (titleKey is not null) h.Class("row-of"u8);
        foreach (var artist in _artists)
        {
            h.Open(Tag.Li); h.Open(Tag.A); h.Set(Attr.Href, MusicArtistPage.Path + artist.Id.ToString(CultureInfo.InvariantCulture));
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
