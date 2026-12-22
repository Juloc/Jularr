using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Music.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// One artist (<c>/music/artists/{id}</c>): the head with the picture, tabs by kind of release (only those that have something), the albums of the library and, paler with a plus, those MusicBrainz names that the library lacks.
/// "Play" and "Shuffle" take the artist's songs. A missing release stands pale with a plus, which leads to <see cref="MusicMissingAlbumPage"/> to request it. Under the page stand author and licence of a Wikimedia picture.
/// </summary>
[Budget(Calls = 1, Trips = 8)]
[Page(Path + "{id}", Permissions.Session)]
public sealed class MusicArtistPage(BaseSessionBridge bridge, ReadMusicArtistV1 readArtist) : Page
{
    public const string Path = "/music/artists/";

    // the tabs in their order: the address word and the text
    private static readonly (string Word, string Key)[] Kinds = [("albums", "music.tab.albums"), ("singles", "music.tab.singles"), ("live", "music.tab.live"), ("other", "music.tab.other")];

    private MusicArtistV1? _artist;
    private string? _tab;
    private bool _off;

    public override async ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) { c.Fail(NotFound()); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _tab = c.Query("tab");
        try { _artist = await readArtist.ExecuteAsync<MusicArtistV1>(new MusicArtistParametersV1(id), c.Ct); }
        catch (KeyNotFoundException) { c.Fail(NotFound()); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_access")); }
        catch (SecurityException) { _off = true; }
    }

    private static Error NotFound() => Error.NotFound("artist_not_found", "No such artist.");

    private static string Kind(AlbumKind? kind, AlbumSecondaryKind[] secondary) =>
        secondary.Contains(AlbumSecondaryKind.Live) ? "live"
        : secondary.Length > 0 || kind is AlbumKind.Broadcast or AlbumKind.Other ? "other"
        : kind is AlbumKind.Single or AlbumKind.Ep ? "singles"
        : "albums";

    public override void Define(PageBody page)
    {
        if (_off) { page.Title("music.title"); page.Add(new EmptyState(Ic.Alert, "music.off", "music.off_text")); return; }
        if (_artist is not { } artist) { page.Title("music.title"); return; }
        var head = artist.Artist;
        page.TitleOf(head.Name);
        page.WithoutHead();
        page.Add(Head(artist));
        var present = Kinds.Where(kind => artist.Albums.Any(album => Kind(album.AlbumKindId, album.SecondaryKindIds) == kind.Word)
            || artist.Missing.Any(release => Kind(release.AlbumKindId, release.SecondaryKindIds) == kind.Word)).ToList();
        var tab = present.Any(kind => kind.Word == _tab) ? _tab! : present.FirstOrDefault().Word;
        var self = Path + head.Id.ToString(CultureInfo.InvariantCulture);
        if (present.Count > 1) page.Add(new Tabs("music.tabs", [.. present.Select(kind => new NavLink(self + "?tab=" + kind.Word, kind.Key, kind.Word == tab))]));
        if (tab is null) page.Add(new EmptyState(Ic.Music, "music.none", "music.none_text"));
        else page.Add(Releases(artist, tab));
        if (head.PictureAuthor is not null || head.PictureLicense is not null) page.Add(Credit(head));
    }

    private static IComponent Head(MusicArtistV1 artist) => new Compose((ref Html h) =>
    {
        var head = artist.Artist;
        var tags = new List<string> { h.Plain(head.ArtistKindId == ArtistKind.Group ? "music.band" : "music.artist") };
        // albums proper, ours of all there are
        if (artist.AllAlbumCount > 0)
            tags.Add(h.Plain(artist.AllAlbumCount > artist.OwnAlbumCount ? "music.have_of" : "music.albums_count")
                .Replace("{n}", artist.OwnAlbumCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal).Replace("{of}", artist.AllAlbumCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
        h.Use("music.css");
        h.Open(Tag.Div); h.Class("artist-head"u8);
        var actions = artist.Albums.Count > 0 ? MusicTracks.PlayKeys("listen-artist", head.Id.ToString(CultureInfo.InvariantCulture)) : [];
        new CoverHead(AudiobookPage.Cover(head.PictureUrl), head.Name) { BackHref = MusicPage.Path + "?tab=artists", Tags = tags, Actions = actions }.Write(ref h);
        h.Close(Tag.Div);
    });

    private static IComponent Releases(MusicArtistV1 artist, string tab) => new Compose((ref Html h) =>
    {
        var cards = new List<MediaCard>();
        foreach (var album in artist.Albums.Where(album => Kind(album.AlbumKindId, album.SecondaryKindIds) == tab))
        {
            cards.Add(new MediaCard(album.Title, MusicAlbumPage.Path + album.WorkId.ToString(CultureInfo.InvariantCulture))
            {
                Image = MusicPage.Art(album.PosterUrl),
                Year = album.Year?.ToString(CultureInfo.InvariantCulture),
                KindIcon = Ic.Music,
            });
        }
        var number = 0;
        foreach (var release in artist.Missing.Where(release => Kind(release.AlbumKindId, release.SecondaryKindIds) == tab))
        {
            var ask = MusicMissingAlbumPage.Of(artist.Artist.Id, release.ReleaseGroupId);
            cards.Add(new MediaCard(release.Title, release.WorkId is { } work ? MediaCards.DetailsHref(work) : ask)
            {
                Image = MusicPage.Art(release.CoverUrl),
                Year = release.FirstReleaseDate is { Length: >= 4 } date ? date[..4] : null,
                KindIcon = Ic.Music,
                Availability = MediaAvailability.Requestable,
                CoverHref = ask,
                CoverKey = "media.cover.request",
                Id = "missing-" + (++number).ToString(CultureInfo.InvariantCulture),
            });
        }
        h.Use("music.css");
        h.Open(Tag.Div); h.Class("music-albums"u8);
        new MediaRow([.. cards]) { Wrap = true }.Write(ref h);
        h.Close(Tag.Div);
    });

    private static IComponent Credit(MusicArtistHeadV1 artist) => new Compose((ref Html h) =>
    {
        h.Open(Tag.P); h.Class("artist-credit muted"u8);
        h.Text(h.Plain("music.picture") + " ");
        if (artist.PictureAuthor is { } author) h.Text(author + " · ");
        Link(ref h, artist.PictureLicenseUrl, artist.PictureLicense);
        if (artist.PicturePageUrl is { } page) { h.Text(" · "); Link(ref h, page, "Wikimedia Commons"); }
        h.Close(Tag.P);
    });

    private static void Link(ref Html h, string? address, string? words)
    {
        if (words is null) return;
        if (address is null || !address.StartsWith("https://", StringComparison.Ordinal)) { h.Text(words); return; }
        h.Open(Tag.A); h.Set(Attr.Href, address); h.Set(Attr.Of("rel"), "noopener noreferrer"); h.Text(words); h.Close(Tag.A);
    }
}
