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
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Music.V1;

namespace Jularr.Web.Pages;

/// <summary>What <see cref="PersonPage"/> has read of a music artist. <see cref="Follow"/> is null without the right to follow.</summary>
internal sealed record ArtistView(MusicArtistV1 Music, TextSet Texts, string Back, IReadOnlyList<string> Genres, IReadOnlyList<SongV1> Songs, IReadOnlyList<LibraryItemV1> Others,
    ReadProfileResultV1? Profile, int Size, MusicFollowV1? Follow, bool MayRequest)
{
    public long Id => Music.Artist.Id;

    /// <summary>The page's own address, with its way back.</summary>
    public string Here => PersonPage.AddressOf(Id, Back);
}

/// <summary>
/// The page of a music artist, everything on one page: the head of a title's page (square picture), the most played songs, then albums, singles, live records and compilations as cover rows with what the library lacks among them
/// (paler, can be asked for), then what else the artist is in. A section without content is not there.
/// </summary>
internal static class TitleArtist
{
    public static void Define(PageBody page, ArtistView a)
    {
        // a phone's bar names the place ("Music"), as on a title's page
        var kind = LibraryKind.Of(MediaType.Music, null);
        page.HeadInPage(MediaCards.Plain(a.Texts, kind?.TextKey ?? "mylibrary.all")).Back(a.Back);
        page.Place(LibraryKind.PlaceOf(DiscoverQuery.Route, kind));
        page.Add(FavoriteHearts.Script);
        page.Add(Head(a));
        var own = a.Music.Albums.Select(x => Own(a, x));
        var missing = a.Music.Missing.OrderByDescending(x => x.FirstReleaseDate, StringComparer.Ordinal).Select((x, at) => Lacking(a, x, at + 1));
        var releases = own.Concat(missing).ToArray();
        page.Add(new TabPanel(null, [.. new IComponent?[]
        {
            MostPlayed(a),
            Releases(a, releases, Group.Albums, "artist.albums"), Releases(a, releases, Group.Singles, "artist.singles"),
            Releases(a, releases, Group.Live, "artist.live"), Releases(a, releases, Group.Compilations, "artist.compilations"),
            a.Others.Count == 0 ? null : new PanelPart("artist.others", new MediaRow([.. a.Others.Select(x => TitleShelf.Card(x, a.Texts, a.Profile, a.Here))]) { Size = a.Size }),
        }.OfType<IComponent>()]));
    }

    private static MediaHero Head(ArtistView a)
    {
        var artist = a.Music.Artist;
        var door = PersonPlayPage.Door(a.Id);
        PostButton Play(string key, ButtonKind kind, string icon, bool shuffle) => new(door, key) { Kind = kind, Mini = false, IconName = icon, Fields = [("back", a.Here), .. shuffle ? new[] { ("shuffle", "1") } : []] };
        var keys = new List<IComponent>(2) { Play("title.shuffle", ButtonKind.Neutral, Ic.Shuffle, true) };
        if (a.Follow is { } follow) keys.Add(FollowKey(a, follow));

        var tags = new List<MediaTag>(6);
        var years = a.Music.Albums.Select(x => x.Year).Concat(a.Music.Missing.Select(x => YearOf(x.FirstReleaseDate))).OfType<int>().Order().ToArray();
        if (years.Length > 0) tags.Add(new MediaTag(years[0] == years[^1] ? years[0].ToString(CultureInfo.InvariantCulture) : $"{years[0]}\u2013{years[^1]}"));
        if (a.Music.AllAlbumCount > 0) tags.Add(new MediaTag(MediaCards.Fill(a.Texts, "artist.albums_of", a.Music.OwnAlbumCount, a.Music.AllAlbumCount)));
        tags.AddRange(a.Genres.Select(x => new MediaTag(x)));
        // a Wikimedia picture names its author and licence
        if (artist.PictureAuthor is { Length: > 0 } author)
            tags.Add(new MediaTag(MediaCards.Fill(a.Texts, "artist.picture_by", artist.PictureLicense is { Length: > 0 } license ? author + ", " + license : author),
                Href: artist.PicturePageUrl is { } source && source.StartsWith("https://", StringComparison.Ordinal) ? source : null));

        var word = artist.ArtistKindId switch { ArtistKind.Person => "artist.kind.person", ArtistKind.Group => "artist.kind.group", _ => "title.role.artist" };
        return new MediaHero(artist.Name, "")
        {
            Look = MediaHeroLook.Wide, Poster = artist.PictureUrl is { } picture ? picture + "?w=500" : null,
            PosterSources = artist.PictureUrl is { } own ? [new(250, own + "?w=250"), new(500, own + "?w=500")] : [], SquarePoster = true, Back = a.Back, Byline = MediaCards.Plain(a.Texts, word),
            Tags = [.. tags], PrimaryPost = Play("title.play", ButtonKind.Primary, "play", false), Actions = [.. keys],
        };
    }

    // not followed: one key; followed: a menu with the switch that loads new albums at once, and the way out
    private static IComponent FollowKey(ArtistView a, MusicFollowV1 follow)
    {
        var door = PersonFollowPage.Door(a.Id);
        if (!follow.IsFollowing) return new PostButton(door, "artist.follow") { Mini = false, IconName = Ic.Plus, Fields = [("back", a.Here), ("do", PersonFollowPage.Follow)] };
        return new Menu("artist.following",
            MenuItem.Post("artist.load_now", door, Ic.Download, false, ("back", a.Here), ("do", follow.LoadsAtOnce ? PersonFollowPage.Propose : PersonFollowPage.AtOnce)) with { Current = follow.LoadsAtOnce },
            MenuItem.Post("artist.unfollow", door, Ic.X, false, ("back", a.Here), ("do", PersonFollowPage.Unfollow))) { Kind = ButtonKind.Neutral, ShowLabel = true, IconName = Ic.Check, AlignStart = true };
    }

    private enum Group { Albums, Singles, Live, Compilations }

    private sealed record Release(Group Group, int? Year, MediaCard Card);

    private static Group GroupOf(AlbumKind? kind, AlbumSecondaryKind[] secondary) =>
        secondary.Contains(AlbumSecondaryKind.Compilation) ? Group.Compilations : secondary.Contains(AlbumSecondaryKind.Live) ? Group.Live
        : kind is AlbumKind.Ep or AlbumKind.Single ? Group.Singles : Group.Albums;

    private static int? YearOf(string? date) => date is { Length: >= 4 } && int.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year) ? year : null;

    // newest first; ours and the missing stand in one row
    private static PanelPart? Releases(ArtistView a, Release[] releases, Group group, string titleKey)
    {
        var cards = releases.Where(x => x.Group == group).OrderByDescending(x => x.Year).Select(x => x.Card).ToArray();
        return cards.Length == 0 ? null : new PanelPart(titleKey, new MediaRow(cards) { Size = a.Size, EagerFirst = group == Group.Albums ? 6 : 0 });
    }

    private static Release Own(ArtistView a, MusicArtistAlbumV1 x) => new(GroupOf(x.AlbumKindId, x.SecondaryKindIds), x.Year,
        new MediaCard(x.Title, TitlePage.AddressOf(x.WorkId) + "?from=" + Uri.EscapeDataString(a.Here))
        {
            Shape = MediaShape.Square, Image = MediaCards.Image(x.PosterUrl, MediaCards.PosterWidth), Sources = MediaCards.Sources(x.PosterUrl, MediaCards.PosterWidth), KindIcon = Ic.Music,
            Year = x.Year?.ToString(CultureInfo.InvariantCulture),
        });

    private static Release Lacking(ArtistView a, MusicArtistReleaseV1 x, int at)
    {
        var year = YearOf(x.FirstReleaseDate);
        var id = "missing-" + at.ToString(CultureInfo.InvariantCulture);
        var door = PersonWishPage.Door(a.Id);
        (string, string)[] fields = [("release", x.ReleaseGroupId), ("back", a.Here)];
        var word = MediaCards.Plain(a.Texts, "artist.not_here");
        // one that is no title yet has no page of its own: its name stays on this one
        return new(GroupOf(x.AlbumKindId, x.SecondaryKindIds), year, new MediaCard(x.Title, x.WorkId is { } work ? TitlePage.AddressOf(work) + "?from=" + Uri.EscapeDataString(a.Here) : a.Here + "#" + id)
        {
            Id = id, Shape = MediaShape.Square, Dimmed = true, KindIcon = Ic.Music, Image = x.CoverUrl + "?w=250", Sources = [new(250, x.CoverUrl + "?w=250"), new(500, x.CoverUrl + "?w=500")],
            Year = year is null ? word : year.Value.ToString(CultureInfo.InvariantCulture) + " \u00b7 " + word,
            Availability = a.MayRequest ? MediaAvailability.Requestable : MediaAvailability.Missing,
            CoverPost = a.MayRequest ? new MediaPost(door, fields) : null, CoverKey = a.MayRequest ? "media.cover.request" : "media.cover.play",
            MenuItems = a.MayRequest ? [MenuItem.Post("artist.wish", door, Ic.Plus, false, fields)] : null,
        });
    }

    // the songs of this artist the profile has played most, as the rows of an album; none played: no section
    private static PanelPart? MostPlayed(ArtistView a)
    {
        if (a.Songs.Count == 0) return null;
        var play = PersonPlayPage.Door(a.Id);
        var tracks = a.Songs.Select((x, at) =>
        {
            var id = x.WorkUnitId.ToString(CultureInfo.InvariantCulture);
            var album = TitlePlayPage.Door(x.AlbumWorkId);
            return new Track((at + 1).ToString(CultureInfo.InvariantCulture), string.IsNullOrWhiteSpace(x.Title) ? MediaCards.UnitText(a.Texts, WorkUnitType.Track, x.Number, null)! : x.Title,
                "/Player/" + x.MediaAssetId!.Value.ToString(CultureInfo.InvariantCulture), x.DurationMs is > 0 and { } length ? TitleUnits.Clock(length) : null)
            {
                Id = "u" + id, Artists = x.AlbumTitle, Heart = new MediaHeart(SongHeartPage.Door(x.WorkUnitId), x.IsLiked, ("back", a.Here)),
                MenuItems =
                [
                    MenuItem.Post("title.play_from_here", play, "play", false, ("back", a.Here), ("start", id)),
                    MenuItem.Post("title.play_next", album, Ic.SkipNext, false, ("back", a.Here), ("next", id)),
                    MenuItem.Post("title.play_later", album, Ic.List, false, ("back", a.Here), ("later", id)),
                    MenuItem.Link("artist.to_album", TitlePage.AddressOf(x.AlbumWorkId) + "?from=" + Uri.EscapeDataString(a.Here), Ic.Music),
                ],
            };
        }).ToArray();
        return new PanelPart("artist.most_played", new TrackList(tracks));
    }
}

/// <summary>The post door that plays an artist: all their songs here become the person's queue (<c>shuffle=1</c> mixed, <c>start</c> from one song). With script the bar's player takes the post and the person stays; without it the player opens.</summary>
[Page(PersonPage.Start + "{id}/play", Base.Service.Permissions.Session, MaxBody = 1024, PostOnly = true), Budget(Calls = 2, Trips = 16)]
public sealed class PersonPlayPage(BaseSessionBridge bridge, StartPlayQueueV1 start, ReadPlayQueueV1 read) : Page
{
    public static string Door(long person) => PersonPage.Start + person.ToString(CultureInfo.InvariantCulture) + "/play";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<Base.Ui.PageResult> Post(PageContext c, FormData form)
    {
        if (!TitlePage.TryId(c.Route("id"), out var id)) return Base.Ui.PageResult.Fail(Error.NotFound("person_not_found", "No such person."));
        var back = RequestChecks.LocalOrNull(form.Get("back")) ?? PersonPage.AddressOf(id);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return Base.Ui.PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            long? from = TitlePage.TryId(form.Get("start"), out var song) ? song : null;
            await start.ExecuteAsync<PlayQueueVersionV1>(new MusicParametersV1(), new StartPlayQueueDataV1(artistId: id, startWorkUnitId: from, shuffle: form.Get("shuffle") == "1"), c.Ct);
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

/// <summary>Follow, the switch "load new albums at once" and unfollow (<c>do</c>), by the artist follow services; the other switches of a follow stay as they are.</summary>
[Page(PersonPage.Start + "{id}/follow", Base.Service.Permissions.Session, MaxBody = 1024, PostOnly = true), Budget(Calls = 2, Trips = 12)]
public sealed class PersonFollowPage(BaseSessionBridge bridge, ReadMusicFollowV1 read, SaveMusicFollowV1 save, DeleteMusicFollowV1 delete) : Page
{
    public const string Follow = "follow", AtOnce = "load", Propose = "propose", Unfollow = "unfollow";

    public static string Door(long person) => PersonPage.Start + person.ToString(CultureInfo.InvariantCulture) + "/follow";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<Base.Ui.PageResult> Post(PageContext c, FormData form)
    {
        var wanted = form.Get("do");
        if (!TitlePage.TryId(c.Route("id"), out var id) || wanted is not (Follow or AtOnce or Propose or Unfollow)) return Base.Ui.PageResult.Fail(Error.NotFound("person_not_found", "No such person."));
        var back = RequestChecks.LocalOrNull(form.Get("back")) ?? PersonPage.AddressOf(id);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return Base.Ui.PageResult.Fail(Error.Forbidden("no_account"));
        var artist = new MusicArtistParametersV1(id);
        try
        {
            if (wanted == Unfollow) await delete.ExecuteAsync<UpdateResult>(artist, default(NoData), c.Ct);
            else
            {
                var now = await read.ExecuteAsync<MusicFollowV1>(artist, c.Ct);
                var atOnce = wanted == AtOnce || wanted == Follow && now.LoadsAtOnce;
                await save.ExecuteAsync<UpdateResult>(artist, new SaveMusicFollowDataV1(atOnce, now.IncludesAlbums, now.IncludesEps, now.IncludesSingles, now.IncludesLive, now.IncludesCompilations), c.Ct);
            }
        }
        catch (KeyNotFoundException) { return Base.Ui.PageResult.Fail(Error.NotFound("person_not_found", "No such person.")); }
        catch (SecurityException) { return Base.Ui.PageResult.Fail(Error.Forbidden("not_allowed", "Not allowed.")); }
        catch (UnauthorizedAccessException) { return Base.Ui.PageResult.Fail(Error.Forbidden("no_account")); }
        return Base.Ui.PageResult.Redirect(back, "artist.hint." + wanted);
    }

    public override void Define(PageBody page) { }
}

/// <summary>"Request" on a missing album: the album becomes a title (the same one however often asked) and its page opens, where it is asked for.</summary>
[Page(PersonPage.Start + "{id}/wish", Base.Service.Permissions.Session, MaxBody = 1024, PostOnly = true), Budget(Calls = 1, Trips = 24)]
public sealed class PersonWishPage(BaseSessionBridge bridge, OpenMissingAlbumV1 open) : Page
{
    public static string Door(long person) => PersonPage.Start + person.ToString(CultureInfo.InvariantCulture) + "/wish";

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
