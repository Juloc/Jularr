using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Service.User.Library.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.System.Media.V1;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Profile.V1;
using Jularr.Backend.Service.User.Music.V1;
using Jularr.Backend.Service.User.Request.V1;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Pages;

/// <summary>What <see cref="PersonPage"/> has read of a music artist. <see cref="Follow"/> is null without the right to follow.</summary>
internal sealed record ArtistView(MusicArtistV1 Music, TextSet Texts, string Back, IReadOnlyList<string> Genres, IReadOnlyList<SongV1> Songs, IReadOnlyList<LibraryItemV1> Others,
    ReadProfileResultV1? Profile, int Size, MusicFollowV1? Follow, bool MayRequest, ArtistReadStatus? Read)
{
    /// <summary>All titles the person is in, the records too: what is liked of them.</summary>
    public IReadOnlyList<LibraryItemV1> Works { get; init; } = [];

    /// <summary>The one row that is shown alone as a grid ("Show all"); null: the whole page.</summary>
    public string? Show { get; init; }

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
    public const string Region = "artist";
    private const string StreamStart = "/api/live/artist-read/", PartStart = "/person-part/";

    public static void Define(PageBody page, ArtistView a)
    {
        // a phone's bar names the place ("Music"), as on a title's page
        var kind = LibraryKind.Of(MediaType.Music, null);
        page.HeadInPage(MediaCards.Plain(a.Texts, kind?.TextKey ?? "mylibrary.all")).Back(a.Back);
        page.Place(LibraryKind.PlaceOf(DiscoverQuery.Route, kind));
        page.Add(FavoriteHearts.Script);
        if (All(a) is { } all)
        {
            // one row of the page, all of it: the way back leads to the artist
            page.Back(a.Here);
            page.Add(all);
            return;
        }
        // while the discography is read, the page's content is asked for again once it is there
        if (a.Read is ArtistReadStatus.Reading)
            page.Add(new LiveRegion(Region, PartStart + a.Id.ToString(CultureInfo.InvariantCulture) + "?from=" + Uri.EscapeDataString(a.Back), StreamStart + a.Id.ToString(CultureInfo.InvariantCulture), Content(a)) { Waiting = true });
        else page.Add(Content(a));
    }

    public static IComponent Content(ArtistView a)
    {
        var releases = Releases(a);
        // two short rows are one: a single album does not take a row of the page
        int live = releases.Count(x => x.Group == Group.Live), compilations = releases.Count(x => x.Group == Group.Compilations);
        var together = live > 0 && compilations > 0 && live + compilations <= 6;
        IComponent[] sections = [.. new IComponent?[]
        {
            a.Read is ArtistReadStatus.Reading ? new Chips("artist.catalog", new Chip(a.Here, null, false, MediaCards.Plain(a.Texts, "artist.loading")) { Waiting = true }) : null,
            a.Read is ArtistReadStatus.Failed ? new EmptyState(Ic.Music, "artist.no_answer", "artist.no_answer_text", a.Here + "&retry=1", "artist.try_again", Ic.Refresh) { Compact = true } : null,
            MostPlayed(a),
            Row(a, releases, "albums", "artist.albums", Group.Albums), Row(a, releases, "singles", "artist.singles", Group.Singles),
            Row(a, releases, "live", together ? "artist.live_compilations" : "artist.live", together ? [Group.Live, Group.Compilations] : [Group.Live]),
            together ? null : Row(a, releases, "compilations", "artist.compilations", Group.Compilations),
            a.Others.Count == 0 ? null : new MediaRow(Others(a)) { TitleKey = "artist.others", AllHref = a.Here + "&show=others", Size = a.Size },
        }.OfType<IComponent>()];
        return new El(Tag.Div, [Head(a), .. sections.Length == 0 ? [] : new IComponent[] { new TabPanel(null, sections) }]).Class("stack");
    }

    /// <summary>Opens the stream an artist's page follows while the discography is read.</summary>
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var hub = endpoints.ServiceProvider.GetRequiredService<LiveHub>();
        endpoints.ServiceProvider.GetRequiredService<ArtistReadRuns>().Changed += name => hub.PublishRegion(Topic(name), Region);
        endpoints.MapLiveStream(StreamStart + "{run}", Base.Service.Permissions.Session, call => Topic(call["run"]), [LiveValue.Check("run", ArtistReadRuns.IsName)]);
    }

    private static string Topic(string name) => "artist-read:" + name;

    private static MediaHero Head(ArtistView a)
    {
        var artist = a.Music.Artist;
        var door = PersonPlayPage.Door(a.Id);
        PostButton Play(string key, ButtonKind kind, string icon, bool shuffle) => new(door, key) { Kind = kind, Mini = false, IconName = icon, Fields = [("back", a.Here), .. shuffle ? new[] { ("shuffle", "1") } : []] };
        var here = a.Music.Albums.Count > 0;
        var keys = new List<IComponent>(2);
        if (here) keys.Add(Play("title.shuffle", ButtonKind.Neutral, Ic.Shuffle, true));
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
            PosterSources = artist.PictureUrl is { } own ? [new(250, own + "?w=250"), new(500, own + "?w=500")] : [], SquarePoster = true, PosterSign = Ic.Music, Byline = MediaCards.Plain(a.Texts, word),
            Tags = [.. tags], PrimaryPost = here ? Play("title.play", ButtonKind.Primary, "play", false) : null, Actions = [.. keys],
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

    // ours and the missing, the missing numbered newest first
    private static Release[] Releases(ArtistView a) =>
    [
        .. a.Music.Albums.Select(x => Own(a, x, a.Works.FirstOrDefault(work => work.Id == x.WorkId)?.IsWatchlisted == true)),
        .. a.Music.Missing.OrderByDescending(x => x.FirstReleaseDate, StringComparer.Ordinal).Select((x, at) => Lacking(a, x, at + 1)),
    ];

    private static MediaCard[] Cards(Release[] releases, Group[] groups) => [.. releases.Where(x => groups.Contains(x.Group)).OrderByDescending(x => x.Year).Select(x => x.Card)];

    private static MediaCard[] Others(ArtistView a) => [.. a.Others.Select(x => TitleShelf.Card(x, a.Texts, a.Profile, a.Here))];

    // newest first; ours and the missing stand in one row, with the arrows and "Show all" of every row
    private static MediaRow? Row(ArtistView a, Release[] releases, string word, string titleKey, params Group[] groups)
    {
        var cards = Cards(releases, groups);
        return cards.Length == 0 ? null : new MediaRow(cards) { TitleKey = titleKey, AllHref = a.Here + "&show=" + word, Size = a.Size, EagerFirst = groups.Contains(Group.Albums) ? 6 : 0 };
    }

    // "Show all": one row of the page as a grid; null for the whole page
    private static MediaRow? All(ArtistView a)
    {
        (string Key, MediaCard[] Cards) one = a.Show switch
        {
            "albums" => ("artist.albums", Cards(Releases(a), [Group.Albums])),
            "singles" => ("artist.singles", Cards(Releases(a), [Group.Singles])),
            "live" => ("artist.live_compilations", Cards(Releases(a), [Group.Live, Group.Compilations])),
            "compilations" => ("artist.compilations", Cards(Releases(a), [Group.Compilations])),
            "others" => ("artist.others", Others(a)),
            _ => ("", []),
        };
        return one.Cards.Length == 0 ? null : new MediaRow(one.Cards) { TitleKey = one.Key, Wrap = true, Size = a.Size, EagerFirst = 8 };
    }

    private static Release Own(ArtistView a, MusicArtistAlbumV1 x, bool liked) => new(GroupOf(x.AlbumKindId, x.SecondaryKindIds), x.Year,
        MusicCards.Album(x.WorkId, x.Title, TitlePage.AddressOf(x.WorkId) + "?from=" + Uri.EscapeDataString(a.Here), x.PosterUrl, a.Here, liked, year: x.Year?.ToString(CultureInfo.InvariantCulture)));

    // what the library lacks is paler and has the plus sign; its name and its picture lead to the record's own page, whether it is there or not
    private static Release Lacking(ArtistView a, MusicArtistReleaseV1 x, int at)
    {
        var door = PersonWishPage.Door(a.Id);
        (string, string)[] fields = [("release", x.ReleaseGroupId), ("back", a.Here), (PersonWishPage.Ask, "1")];
        var release = x.CoverUrl.StartsWith("/api/v1/music/", StringComparison.Ordinal);
        var asks = a.MayRequest && x.WorkId is null;
        var page = x.WorkId is { } work ? TitlePage.AddressOf(work) + "?from=" + Uri.EscapeDataString(a.Here) : MusicReleasePage.AddressOf(a.Id, x.ReleaseGroupId, a.Here);
        return new(GroupOf(x.AlbumKindId, x.SecondaryKindIds), YearOf(x.FirstReleaseDate), new MediaCard(x.Title, page)
        {
            Id = "missing-" + at.ToString(CultureInfo.InvariantCulture), Shape = MediaShape.Square, Dimmed = true, KindIcon = Ic.Music,
            Image = release ? x.CoverUrl + "?w=250" : MediaCards.Image(x.CoverUrl, MediaCards.PosterWidth),
            Sources = release ? [new(250, x.CoverUrl + "?w=250"), new(500, x.CoverUrl + "?w=500")] : MediaCards.Sources(x.CoverUrl, MediaCards.PosterWidth),
            Year = YearOf(x.FirstReleaseDate)?.ToString(CultureInfo.InvariantCulture),
            Availability = asks ? MediaAvailability.Requestable : MediaAvailability.Missing, CoverHref = page, CoverKey = "artist.open_release",
            MenuItems = asks ? [MenuItem.Post("artist.wish", door, Ic.Plus, false, fields)] : null,
        });
    }

    /// <summary>A line of a song's menu that leads to one of its artists.</summary>
    public static MenuItem ArtistLink(TextSet texts, MusicArtistRefV1 artist, string from) =>
        MenuItem.Link(null, PersonPage.AddressOf(artist.Id, from), Ic.User, text: MediaCards.Fill(texts, "artist.go_to", artist.Name));

    // the songs of this artist the profile has played most: the name leads to the song's place on its record, the play key plays on from it; none played: no section
    private static MediaItemList? MostPlayed(ArtistView a)
    {
        if (a.Songs.Count == 0) return null;
        var play = PersonPlayPage.Door(a.Id);
        var items = a.Songs.Select(x =>
        {
            var id = x.WorkUnitId.ToString(CultureInfo.InvariantCulture);
            var album = TitlePlayPage.Door(x.AlbumWorkId);
            var others = x.ArtistRefs.Where(other => other.Id != a.Id).ToArray();
            var name = string.IsNullOrWhiteSpace(x.Title) ? MediaCards.UnitText(a.Texts, WorkUnitType.Track, x.Number, null)! : x.Title;
            var place = TitlePage.AddressOf(x.AlbumWorkId) + "?from=" + Uri.EscapeDataString(a.Here) + "&" + TitleBody.SongWord + "=" + id + "#u" + id;
            return new MediaItem(name, place)
            {
                Image = MediaCards.Image(x.CoverUrl, 250), KindIcon = Ic.Music,
                Kind = others.Length == 0 ? x.AlbumTitle : x.AlbumTitle + " \u00b7 " + string.Join(", ", others.Select(other => other.Name)),
                Year = x.DurationMs is > 0 and { } length ? TitleUnits.Clock(length) : null,
                PrimaryPost = new MediaPost(play, ("back", a.Here), ("start", id)), PrimaryPostKey = "title.play", PrimaryPostIcon = "play",
                Heart = new MediaHeart(SongHeartPage.Door(x.WorkUnitId), x.IsLiked, ("back", a.Here)),
                MenuItems =
                [
                    MenuItem.Post("title.play_next", album, Ic.SkipNext, false, ("back", a.Here), ("next", id)),
                    MenuItem.Post("title.play_later", album, Ic.List, false, ("back", a.Here), ("later", id)),
                    MenuItem.Link("listen.add", PlaylistAddPage.Song(x.WorkUnitId, a.Here), Ic.Plus, dialog: true),
                    .. others.Select(other => ArtistLink(a.Texts, other, a.Here)),
                ],
            };
        }).ToArray();
        return new MediaItemList(items) { TitleKey = "artist.most_played", Size = 0 };
    }
}

/// <summary>What a person's page shows, read once: the page and the part that fills an artist's page in load the same thing.</summary>
public sealed class ArtistPageData(BaseSessionBridge bridge, ReadPersonV1 read, ReadPersonWorksV1 readWorks, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, TextCatalog catalog,
    ReadMusicArtistV1 readArtist, ReadWorkV1 readWork, ReadArtistTopSongsV1 readTop, ReadMusicFollowV1 readFollow, ArtistReadRuns runs)
{
    public PersonV1? Person { get; private set; }
    public IReadOnlyList<LibraryItemV1> Works { get; private set; } = [];
    public ReadProfileResultV1? Profile { get; private set; }
    public TextSet Texts { get; private set; } = TextSet.Empty;
    public string Back { get; private set; } = MyLibraryPage.Path;
    public int Size { get; private set; }
    internal ArtistView? Artist { get; private set; }

    public async ValueTask LoadAsync(PageContext c, string? route, string? from, bool again)
    {
        if (!TitlePage.TryId(route, out var id)) { c.Fail(Error.NotFound("person_not_found", "No such person.")); return; }
        Back = RequestChecks.LocalOrNull(from) ?? MyLibraryPage.Path;
        Texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        Size = await MediaSizes.OfAsync(c);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            Person = await read.ExecuteAsync<PersonV1>(new PersonParametersV1(id), c.Ct);
            Works = [.. (await readWorks.ExecuteAsync<PageResult<LibraryItemV1>>(new ReadPersonWorksParametersV1(id, 1, 100), c.Ct)).Items.OrderByDescending(x => x.ReleaseYear)];
            Profile = await TitleShelf.ProfileAsync(authentication, readProfile, c.Ct);
            Artist = await ReadArtistAsync(c, id, again) is { } artist ? artist with { Show = c.Query("show") } : null;
        }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("person_not_found", "No such person.")); }
        catch (SecurityException) { c.Fail(Error.NotFound("person_not_found", "No such person.")); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    // null when the profile knows the person as no music artist: the page stays the person's
    private async ValueTask<ArtistView?> ReadArtistAsync(PageContext c, long id, bool again)
    {
        var parameters = new MusicArtistParametersV1(id);
        MusicArtistV1 music;
        try { music = await readArtist.ExecuteAsync<MusicArtistV1>(parameters, c.Ct); }
        catch (KeyNotFoundException) { return null; }
        // the page does not wait for the internet: it starts the reading and shows what is known
        ArtistReadStatus? status = music.Artist.IsUnread ? runs.Start(id, again) : null;
        var genres = new List<string>(6);
        foreach (var album in music.Albums.OrderByDescending(x => x.Year).Take(3))
            genres.AddRange(((await readWork.ExecuteAsync<WorkDetailsV1>(new WorkParametersV1(album.WorkId), c.Ct)).Genres ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        IReadOnlyList<SongV1> songs = await readTop.ExecuteAsync<BaseDataList<SongV1>>(parameters, c.Ct);
        // following leads to requests: both need the right to request
        var may = (await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct)).Permissions.Contains("profile.requests.update", StringComparer.Ordinal);
        var follow = may ? await readFollow.ExecuteAsync<MusicFollowV1>(parameters, c.Ct) : null;
        var albums = music.Albums.Select(x => x.WorkId).Concat(music.Missing.Select(x => x.WorkId).OfType<long>()).ToHashSet();
        return new ArtistView(music, Texts, Back, [.. GenreWords.Shown(Texts, genres.Distinct(StringComparer.OrdinalIgnoreCase)).Take(3)], songs,
            [.. Works.Where(x => !albums.Contains(x.Id))], Profile, Size, follow, may, status) { Works = Works };
    }
}

/// <summary>The content of an artist's page, asked for again when the discography has been read.</summary>
[Part("/person-part/{id}", Base.Service.Permissions.Session), Budget(Calls = 12, Trips = 60, Kb = 320)]
public sealed class PersonArtistPart(ArtistPageData data) : Part
{
    public override ValueTask Load(PageContext c) => data.LoadAsync(c, c.Route("id"), c.Query("from"), false);

    public override IComponent Define() => data.Artist is { } artist ? TitleArtist.Content(artist) : new El(Tag.Div);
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

/// <summary>A missing record becomes a title (the same one however often asked) and its page opens; with <see cref="Ask"/> it is asked for at once ("Request" on the record's page and in a card's menu).</summary>
[Page(PersonPage.Start + "{id}/wish", Base.Service.Permissions.Session, MaxBody = 1024, PostOnly = true), Budget(Calls = 3, Trips = 40)]
public sealed class PersonWishPage(BaseSessionBridge bridge, OpenMissingAlbumV1 open, ReadAuthenticationV1 authentication, CreateRequestV1 create, WithdrawRequestV1 withdraw) : Page
{
    public const string Ask = "ask";

    public static string Door(long person) => PersonPage.Start + person.ToString(CultureInfo.InvariantCulture) + "/wish";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<Base.Ui.PageResult> Post(PageContext c, FormData form)
    {
        if (!TitlePage.TryId(c.Route("id"), out var id) || form.Get("release") is not { Length: > 0 and <= 64 } release) return Base.Ui.PageResult.Fail(Error.NotFound("album_not_found", "No such album."));
        var back = RequestChecks.LocalOrNull(form.Get("back")) ?? PersonPage.AddressOf(id);
        long work;
        await using (var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct))
        {
            if (scope is null) return Base.Ui.PageResult.Fail(Error.Forbidden("no_account"));
            try { work = (await open.ExecuteAsync<MusicAlbumWorkV1>(new MusicMissingAlbumParametersV1(id, release), default(NoData), c.Ct)).WorkId; }
            catch (KeyNotFoundException) { return Base.Ui.PageResult.Fail(Error.NotFound("album_not_found", "No such album.")); }
            catch (SecurityException) { return Base.Ui.PageResult.Fail(Error.Forbidden("module_off", "The library is off.")); }
            catch (UnauthorizedAccessException) { return Base.Ui.PageResult.Fail(Error.Forbidden("no_account")); }
        }
        var page = TitlePage.AddressOf(work) + "?from=" + Uri.EscapeDataString(back);
        // asking is the title's own door's work: one place says what a request answers
        return form.Get(Ask) == "1" ? await new TitleRequest(bridge, authentication, create, withdraw).AskAsync(c, work, page, []) : Base.Ui.PageResult.Redirect(page);
    }

    public override void Define(PageBody page) { }
}
