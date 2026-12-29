using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.User.Music.V1;

namespace Jularr.Web.Pages;

/// <summary>The cards of music, the same wherever they stand: the cover plays (the round play key, always there on a phone), the heart, and "Add to playlist" in the menu.</summary>
public static class MusicCards
{
    /// <summary>A record that is here: playing it starts it whole.</summary>
    public static MediaCard Album(long work, string title, string href, string? cover, string back, bool liked, string? kind = null, string? year = null) => new(title, href)
    {
        Shape = MediaShape.Square, KindIcon = Ic.Music, Image = MediaCards.Image(cover, MediaCards.PosterWidth), Sources = MediaCards.Sources(cover, MediaCards.PosterWidth), Kind = kind, Year = year,
        Availability = MediaAvailability.Have, HaveUnsaid = true, CoverPost = new MediaPost(TitlePlayPage.Door(work), ("back", back)),
        Heart = FavoriteHearts.Of(work, liked, back), MenuItems = [MenuItem.Link("listen.add", PlaylistAddPage.Album(work, back), Ic.Plus, dialog: true)],
    };

    /// <summary>The song of the queue that runs or stood last: the cover plays on, the card leads to the big player.</summary>
    public static MediaCard Queued(SongV1 song, int? progress, string back) => new(song.Title ?? song.AlbumTitle, ListenPage.Path)
    {
        Shape = MediaShape.Square, KindIcon = Ic.Music, Image = MediaCards.Image(song.CoverUrl, MediaCards.PosterWidth), Sources = MediaCards.Sources(song.CoverUrl, MediaCards.PosterWidth), Kind = song.AlbumTitle, Progress = progress,
        Availability = MediaAvailability.Have, HaveUnsaid = true, CoverHref = ListenPage.Path,
        Heart = new MediaHeart(SongHeartPage.Door(song.WorkUnitId), song.IsLiked, ("back", back)),
        MenuItems =
        [
            MenuItem.Link("listen.add", PlaylistAddPage.Song(song.WorkUnitId, back), Ic.Plus, dialog: true),
            MenuItem.Link("artist.to_album", TitlePage.AddressOf(song.AlbumWorkId) + "?from=" + Uri.EscapeDataString(back), Ic.Music),
        ],
    };

    /// <summary>A playlist, or the liked songs (<paramref name="id"/> null): playing the card starts it.</summary>
    public static MediaCard Playlist(long? id, string name, string? cover, int songs, string count, string back)
    {
        var page = id is { } own ? PlaylistPage.AddressOf(own) : PlaylistPage.LikedPath;
        return new MediaCard(name, page)
        {
            Shape = MediaShape.Square, KindIcon = id is null ? "heart" : Ic.Music, Image = MediaCards.Image(cover, MediaCards.PosterWidth), Sources = MediaCards.Sources(cover, MediaCards.PosterWidth), Year = count,
            Availability = songs > 0 ? MediaAvailability.Have : MediaAvailability.None, HaveUnsaid = true, CoverPost = songs > 0 ? new MediaPost(page, ("act", "play")) : null,
            MenuItems = id is not { } list ? null :
            [
                .. songs > 0 ? new[] { MenuItem.Link("listen.add", PlaylistAddPage.List(list, back), Ic.Plus, dialog: true) } : [],
                MenuItem.Link("playlist.rename", PlaylistEditPage.AddressOf(list) + "?do=rename", Ic.Edit, dialog: true),
                MenuItem.Link("playlist.delete", PlaylistEditPage.AddressOf(list) + "?do=delete", Ic.Trash, danger: true, dialog: true),
            ],
        };
    }
}
