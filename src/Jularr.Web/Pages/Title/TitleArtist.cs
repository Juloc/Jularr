using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Music.V1;

namespace Jularr.Web.Pages;

/// <summary>What the artist's look of <see cref="PersonPage"/> has read, and the choices in its address.</summary>
internal sealed record ArtistView(MusicArtistV1 Music, TextSet Texts, DraftChoice Draft, string Back, string? PictureFallback, IReadOnlyList<string> Genres,
    IReadOnlyList<SongV1> Songs, IReadOnlyList<LibraryItemV1> Others, ReadProfileResultV1? Profile, int Size)
{
    public string Tab { get; init; } = TitleArtist.Over;
    public bool Follows { get; init; }
    public bool LoadsNow { get; init; }

    public long Id => Music.Artist.Id;

    /// <summary>The page's address with another choice; only what differs from the page as it opens stands in it.</summary>
    public string Href(string? tab = null, bool? follows = null, bool? now = null)
    {
        var query = new List<string>(4);
        if ((tab ?? Tab) != TitleArtist.Over) query.Add("tab=" + (tab ?? Tab));
        var followed = follows ?? Follows;
        if (followed) query.Add("folgen=1");
        if (followed && (now ?? LoadsNow)) query.Add("sofort=1");
        query.Add("from=" + Uri.EscapeDataString(Back));
        return PersonPage.AddressOf(Id) + "?" + string.Join('&', query);
    }
}

/// <summary>The page of a music artist (DRAFT, <c>d_kuenstler</c>): A everything under each other with the facts at the right, B tabs as on a title's page. The head is the title pages' (<see cref="MediaHero"/>), the covers are square.</summary>
internal static class TitleArtist
{
    public const string Over = "over", Albums = "albums", Missing = "missing";

    public static void Define(PageBody page, ArtistView a)
    {
        page.HeadInPage(MediaCards.Plain(a.Texts, "title.role.artist")).Back(a.Back);
        page.Place(LibraryKind.PlaceOf(DiscoverQuery.Route, LibraryKind.Of(MediaType.Music, null)));
        page.Add(a.Draft.Panel(open: false));
        page.Add(FavoriteHearts.Script);
        page.Add(Head(a));
        page.Add(a.Draft["kuenstler"] == 'b' ? Tabbed(a) : new TabPanel(null, new PanelCols(
            [.. new IComponent?[] { AlbumsPart(a), SinglesPart(a), MissingPart(a), OthersPart(a) }.OfType<IComponent>()], [Facts(a)])));
    }

    private static TabPanel Tabbed(ArtistView a)
    {
        NavLink Link(string key, string text) => new(a.Href(key), "", key == a.Tab) { Text = MediaCards.Plain(a.Texts, text) };
        var bar = new Tabs("title.tabs", Link(Over, "title.tab.over"), Link(Albums, "artist.albums"), Link(Missing, "artist.missing"));
        IComponent[] shown = a.Tab switch
        {
            Albums => [AlbumsPart(a), SinglesPart(a)],
            Missing => [MissingPart(a)],
            _ => [new PanelCols([.. new IComponent?[] { SongsPart(a), NewestPart(a), OthersPart(a) }.OfType<IComponent>()], [Facts(a)])],
        };
        return new TabPanel(bar, shown) { Name = "artist" };
    }

    private static string KindWord(ArtistView a) => MediaCards.Plain(a.Texts, a.Music.Artist.ArtistKindId switch { ArtistKind.Person => "artist.kind.person", ArtistKind.Group => "artist.kind.group", _ => "title.role.artist" });

    private static string? Picture(ArtistView a) => a.Music.Artist.PictureUrl ?? a.PictureFallback;

    private static MediaHero Head(ArtistView a)
    {
        var here = a.Href();
        var door = PersonPlayPage.Door(a.Id);
        PostButton Key(string key, ButtonKind kind, string icon, bool shuffle) => new(door, key) { Kind = kind, Mini = false, IconName = icon, Fields = [("back", here), .. shuffle ? new[] { ("shuffle", "1") } : []] };
        // DRAFT: wire to the follow service of dev
        IComponent follow = a.Follows
            ? new Menu("artist.following",
                MenuItem.Link("artist.load_now", a.Href(now: !a.LoadsNow), Ic.Download, current: a.LoadsNow),
                MenuItem.Link("artist.unfollow", a.Href(follows: false), Ic.X)) { Kind = ButtonKind.Neutral, ShowLabel = true, IconName = Ic.Check, AlignStart = true }
            : new LinkButton(a.Href(follows: true), "artist.follow", ButtonKind.Neutral) { IconName = Ic.Plus };
        var picture = Picture(a);
        var more = a.Music.Artist.PicturePageUrl is { Length: > 0 } source && source.StartsWith("https://", StringComparison.Ordinal)
            ? new[] { MenuItem.Link("artist.picture_source", source, Ic.Globe) with { NewTab = true } } : [];
        return new MediaHero(a.Music.Artist.Name, "")
        {
            Look = MediaHeroLook.Wide, Poster = picture, SquarePoster = true, Back = a.Back, Byline = KindWord(a),
            Tags = [new MediaTag(MediaCards.Fill(a.Texts, "artist.albums_of", a.Music.OwnAlbumCount, a.Music.AllAlbumCount)), .. a.Genres.Select(x => new MediaTag(x))],
            PrimaryPost = Key("title.play", ButtonKind.Primary, "play", false), Actions = [Key("title.shuffle", ButtonKind.Neutral, Ic.Shuffle, true), follow], MenuItems = more,
        };
    }

    private static FactGroups Facts(ArtistView a)
    {
        var lines = new List<(string, IComponent)>(4) { ("artist.fact.kind", new Text(KindWord(a))), ("artist.albums", new Text(MediaCards.Fill(a.Texts, "artist.of", a.Music.OwnAlbumCount, a.Music.AllAlbumCount))) };
        if (a.Genres.Count > 0) lines.Add(("title.fact.genres", new Text(string.Join(", ", a.Genres))));
        if (a.Music.Artist.PictureAuthor is { Length: > 0 } author) lines.Add(("artist.fact.picture", new Text(a.Music.Artist.PictureLicense is { Length: > 0 } license ? author + " · " + license : author)));
        return new FactGroups(new FactGroup(Ic.Music, "artist.about", [.. lines])) { Look = FactGroupsLook.Sheet };
    }

    private static bool IsShort(MusicArtistAlbumV1 x) => x.AlbumKindId is AlbumKind.Ep or AlbumKind.Single;

    private static IComponent Covers(ArtistView a, IEnumerable<MusicArtistAlbumV1> albums, bool oneRow = false)
    {
        var from = a.Href();
        var row = new MediaRow([.. albums.Select(x => new MediaCard(x.Title, TitlePage.AddressOf(x.WorkId) + "?from=" + Uri.EscapeDataString(from))
        {
            Image = MediaCards.Image(x.PosterUrl, MediaCards.PosterWidth), Sources = MediaCards.Sources(x.PosterUrl, MediaCards.PosterWidth), KindIcon = Ic.Music, Year = x.Year?.ToString(CultureInfo.InvariantCulture),
        })]) { Wrap = !oneRow, Size = a.Size, EagerFirst = 8 };
        return new SquareCovers(row);
    }

    private static PanelPart AlbumsPart(ArtistView a)
    {
        var albums = a.Music.Albums.Where(x => !IsShort(x)).OrderByDescending(x => x.Year).ToArray();
        return new PanelPart("artist.albums", albums.Length == 0 ? new EmptyState(Ic.Music, "artist.no_albums") { Compact = true } : Covers(a, albums));
    }

    private static PanelPart SinglesPart(ArtistView a)
    {
        var singles = a.Music.Albums.Where(IsShort).OrderByDescending(x => x.Year).ToArray();
        return new PanelPart("artist.singles", singles.Length == 0 ? new EmptyState(Ic.Music, "artist.no_singles") { Compact = true } : Covers(a, singles));
    }

    private static PanelPart NewestPart(ArtistView a) => new("artist.newest_albums", a.Music.Albums.Count == 0 ? new EmptyState(Ic.Music, "artist.no_albums") { Compact = true }
        : Covers(a, a.Music.Albums.OrderByDescending(x => x.Year).Take(10), oneRow: true)) { MoreHref = a.Href(Albums) };

    private static PanelPart MissingPart(ArtistView a)
    {
        var missing = a.Music.Missing.OrderByDescending(x => x.FirstReleaseDate, StringComparer.Ordinal).ToArray();
        if (missing.Length == 0) return new PanelPart("artist.missing", new EmptyState(Ic.Check, "artist.none_missing") { Compact = true });
        var cards = missing.Select(x =>
        {
            var year = x.FirstReleaseDate is { Length: >= 4 } date ? date[..4] : null;
            var word = MediaCards.Plain(a.Texts, x.AlbumKindId switch { AlbumKind.Ep => "artist.release.ep", AlbumKind.Single => "artist.release.single", _ => "artist.release.album" });
            return new TakeCard(x.Title)
            {
                Square = true, KindIcon = Ic.Music, Image = x.CoverUrl + "?w=250", Sub = new Text(year is null ? word : year + " · " + word),
                Key = new PostButton(PersonWishPage.Door(a.Id), "artist.wish") { Kind = ButtonKind.Neutral, Mini = false, IconName = Ic.Plus, Fields = [("release", x.ReleaseGroupId), ("back", a.Href())] },
            };
        });
        return new PanelPart("artist.missing", new SquareCovers(new TakeGrid([.. cards]))) { Note = missing.Length.ToString(CultureInfo.InvariantCulture) };
    }

    private static PanelPart SongsPart(ArtistView a)
    {
        var here = a.Href();
        var albums = a.Music.Albums.ToDictionary(x => x.WorkId, x => x.Title);
        var tracks = a.Songs.Select((x, at) =>
        {
            var id = x.WorkUnitId.ToString(CultureInfo.InvariantCulture);
            var door = TitlePlayPage.Door(x.AlbumWorkId);
            return new Track((at + 1).ToString(CultureInfo.InvariantCulture), string.IsNullOrWhiteSpace(x.Title) ? MediaCards.UnitText(a.Texts, WorkUnitType.Track, x.Number, null)! : x.Title,
                "/Player/" + x.MediaAssetId!.Value.ToString(CultureInfo.InvariantCulture), x.DurationMs is > 0 and { } length ? TitleUnits.Clock(length) : null)
            {
                Id = "u" + id, Artists = albums.GetValueOrDefault(x.AlbumWorkId), Heart = new MediaHeart(SongHeartPage.Door(x.WorkUnitId), x.IsLiked, ("back", here)),
                MenuItems = [MenuItem.Post("title.play_next", door, Ic.SkipNext, false, ("back", here), ("next", id)), MenuItem.Post("title.play_later", door, Ic.List, false, ("back", here), ("later", id))],
            };
        }).ToArray();
        return new PanelPart("artist.newest_songs", tracks.Length == 0 ? new EmptyState(Ic.Music, "title.no_units") { Compact = true } : new TrackList(tracks));
    }

    private static PanelPart? OthersPart(ArtistView a) => a.Others.Count == 0 ? null
        : new PanelPart("artist.others", new MediaRow([.. a.Others.Select(x => TitleShelf.Card(x, a.Texts, a.Profile, a.Href()))]) { Wrap = true, Size = a.Size });

    // the covers of music are square; base's cards are upright (stopgap until base has a square shape, rule in listen-player.css)
    private sealed class SquareCovers(IComponent child) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Use("listen-player.css");
            h.Open(Tag.Div); h.Class("square-covers"u8);
            child.Write(ref h);
            h.Close(Tag.Div);
        }
    }
}

/// <summary>The post door that plays an artist: all their songs here become the person's queue (<c>shuffle=1</c> mixed). With script the bar's player takes the post and the person stays; without it the player opens.</summary>
[Page(PersonPage.Start + "{id}/play", Base.Service.Permissions.Session, MaxBody = 1024, PostOnly = true), Budget(Calls = 2, Trips = 16)]
public sealed class PersonPlayPage(BaseSessionBridge bridge, StartPlayQueueV1 start, ReadPlayQueueV1 read) : Page
{
    public static string Door(long person) => PersonPage.AddressOf(person) + "/play";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<Base.Ui.PageResult> Post(PageContext c, FormData form)
    {
        if (!TitlePage.TryId(c.Route("id"), out var id)) return Base.Ui.PageResult.Fail(Error.NotFound("person_not_found", "No such person."));
        var back = RequestChecks.LocalOrNull(form.Get("back")) ?? PersonPage.AddressOf(id);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return Base.Ui.PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            await start.ExecuteAsync<PlayQueueVersionV1>(new MusicParametersV1(), new StartPlayQueueDataV1(artistId: id, shuffle: form.Get("shuffle") == "1"), c.Ct);
            var queue = await read.ExecuteAsync<PlayQueueV1>(new MusicParametersV1(), c.Ct);
            return Base.Ui.PageResult.Redirect(queue.Items.FirstOrDefault(x => x.ItemId == queue.CurrentItemId)?.Song.MediaAssetId is { } asset ? "/Player/" + asset.ToString(CultureInfo.InvariantCulture) : back);
        }
        catch (KeyNotFoundException) { return Base.Ui.PageResult.Fail(Error.NotFound("person_not_found", "No such person.")); }
        catch (DataValidationException) { return Base.Ui.PageResult.Redirect(back, "title.hint.play_none"); }
        catch (SecurityException) { return Base.Ui.PageResult.Fail(Error.Forbidden("module_off", "Playback is off.")); }
        catch (UnauthorizedAccessException) { return Base.Ui.PageResult.Fail(Error.Forbidden("no_account")); }
    }

    public override void Define(PageBody page) { }
}

/// <summary>"Wünschen" on a missing album: the album becomes a title (the same one however often asked) and its page opens, where it is asked for.</summary>
[Page(PersonPage.Start + "{id}/wish", Base.Service.Permissions.Session, MaxBody = 1024, PostOnly = true), Budget(Calls = 1, Trips = 24)]
public sealed class PersonWishPage(BaseSessionBridge bridge, OpenMissingAlbumV1 open) : Page
{
    public static string Door(long person) => PersonPage.AddressOf(person) + "/wish";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<Base.Ui.PageResult> Post(PageContext c, FormData form)
    {
        if (!TitlePage.TryId(c.Route("id"), out var id) || form.Get("release") is not { Length: > 0 and <= 64 } release) return Base.Ui.PageResult.Fail(Error.NotFound("album_not_found", "No such album."));
        var back = RequestChecks.LocalOrNull(form.Get("back")) ?? PersonPage.AddressOf(id);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return Base.Ui.PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            var work = await open.ExecuteAsync<MusicAlbumWorkV1>(new MusicMissingAlbumParametersV1(id, release), default(NoData), c.Ct);
            return Base.Ui.PageResult.Redirect(TitlePage.AddressOf(work.WorkId) + "?from=" + Uri.EscapeDataString(back));
        }
        catch (KeyNotFoundException) { return Base.Ui.PageResult.Fail(Error.NotFound("album_not_found", "No such album.")); }
        catch (SecurityException) { return Base.Ui.PageResult.Fail(Error.Forbidden("module_off", "The library is off.")); }
        catch (UnauthorizedAccessException) { return Base.Ui.PageResult.Fail(Error.Forbidden("no_account")); }
    }

    public override void Define(PageBody page) { }
}
