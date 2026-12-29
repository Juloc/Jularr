using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Library.V1;
using Jularr.Backend.Service.User.Music.V1;

namespace Jularr.Web.Pages;

/// <summary>What the start of the music page reads: the person's queue, the begun and last heard, new records of followed artists and the playlists.</summary>
public sealed class MusicHomeReads(ReadPlayQueueV1 queue, ReadRecentMusicV1 recent, ReadMusicNewReleasesV1 releases, ReadMusicFollowingV1 following, ReadPlaylistsV1 playlists, ReadLikedSongsV1 liked)
{
    private const int Most = 12;

    public async ValueTask<MusicHome> ReadAsync(PageContext c, ReadContinueV1 continuing)
    {
        var home = new MusicHome();
        // a row whose right or module is missing is not there
        async Task Try(Func<Task> one)
        {
            try { await one(); }
            catch (SecurityException) { }
        }

        await Task.WhenAll(
            Try(async () => home.Queue = await queue.ExecuteAsync<PlayQueueV1>(new MusicParametersV1(), c.Ct)),
            Try(async () => home.Begun = [.. (await continuing.ExecuteAsync<BaseDataList<ContinueItemV1>>(new ReadContinueParametersV1([MediaType.Music, MediaType.Book]), c.Ct))
                .Where(x => x.MediaTypeId == MediaType.Music || x.MediaAssetTypeId == MediaAssetType.Audio).Take(Most)]),
            Try(async () => home.Recent = (await recent.ExecuteAsync<Jularr.Backend.Data.PageResult<RecentAlbumV1>>(new ReadRecentMusicParametersV1(pageSize: Most), c.Ct)).Items),
            Try(async () =>
            {
                home.Releases = (await releases.ExecuteAsync<Jularr.Backend.Data.PageResult<MusicNewReleaseV1>>(new MusicFollowPageParametersV1(pageSize: Most), c.Ct)).Items;
                if (home.Releases.Count == 0) home.FollowsNone = (await following.ExecuteAsync<Jularr.Backend.Data.PageResult<MusicFollowedArtistV1>>(new MusicFollowPageParametersV1(pageSize: 1), c.Ct)).Items.Count == 0;
            }),
            Try(async () => home.Playlists = [.. (await playlists.ExecuteAsync<Jularr.Backend.Data.PageResult<PlaylistV1>>(new ReadPlaylistsParametersV1(), c.Ct)).Items.Where(x => x.IsOwn)]),
            Try(async () => home.Liked = (await liked.ExecuteAsync<Jularr.Backend.Data.PageResult<SongV1>>(new ReadLikedSongsParametersV1(), c.Ct)).Items));
        return home;
    }
}

/// <summary>The rows over the albums of the music page: go on listening, new from followed artists, the playlists.</summary>
public sealed class MusicHome
{
    public PlayQueueV1? Queue { get; set; }
    public IReadOnlyList<ContinueItemV1> Begun { get; set; } = [];
    public IReadOnlyList<RecentAlbumV1> Recent { get; set; } = [];
    public IReadOnlyList<MusicNewReleaseV1> Releases { get; set; } = [];
    public bool FollowsNone { get; set; }
    public IReadOnlyList<PlaylistV1> Playlists { get; set; } = [];
    public IReadOnlyList<SongV1> Liked { get; set; } = [];

    public void Add(PageBody page, MediaListQuery query, TextSet texts)
    {
        var resume = Resume(query, texts);
        if (resume.Length > 0) page.Add(new MediaRow(resume) { TitleKey = "explore.continue.listen", EagerFirst = MediaListQuery.FirstSeen });
        if (Releases.Count > 0) page.Add(new MediaRow([.. Releases.Select(x => New(x, query, texts))]) { TitleKey = "music.new" });
        else if (FollowsNone) page.Add(new Muted("music.follow_how"));
        page.Add(new MediaRow([Liking(texts), .. Playlists.Select(x => Playlist(x, texts)), NewCard(texts)]) { TitleKey = "music.playlists" });
    }

    // the queue that runs or stood last first, then what is begun, then what was heard last; a title once
    private MediaCard[] Resume(MediaListQuery query, TextSet texts)
    {
        var cards = new List<MediaCard>();
        var seen = new HashSet<long>();
        if (Queue is { } queue && queue.Items.FirstOrDefault(x => x.ItemId == queue.CurrentItemId)?.Song is { } song && seen.Add(song.AlbumWorkId))
        {
            cards.Add(new MediaCard(song.Title ?? song.AlbumTitle, ListenPage.Path)
            {
                Shape = MediaShape.Square, KindIcon = Ic.Music, Image = MediaCards.Image(song.CoverUrl, MediaCards.PosterWidth), Sources = MediaCards.Sources(song.CoverUrl, MediaCards.PosterWidth), Kind = song.AlbumTitle,
                Progress = song.DurationMs is > 0 and { } length ? (int)Math.Clamp(queue.PositionMs * 100 / length, 0, 100) : null,
            });
        }
        cards.AddRange(Begun.Where(x => seen.Add(x.WorkId)).Select(x => StartedTitles.Card(x, query, texts)));
        cards.AddRange(Recent.Where(x => seen.Add(x.WorkId)).Select(x => new MediaCard(x.Title, TitlePage.AddressOf(x.WorkId) + "?from=" + Uri.EscapeDataString(query.Here))
        {
            Shape = MediaShape.Square, KindIcon = Ic.Music, Image = MediaCards.Image(x.CoverUrl, MediaCards.PosterWidth), Sources = MediaCards.Sources(x.CoverUrl, MediaCards.PosterWidth), Kind = string.Join(", ", x.Artists),
            CoverPost = new MediaPost(TitlePlayPage.Door(x.WorkId), ("back", query.Here)),
        }));
        return [.. cards.Take(Most)];
    }

    private const int Most = 12;

    // as on the artist's page: name and picture lead to the record's own page, the menu asks for it or puts the proposal away for good
    private static MediaCard New(MusicNewReleaseV1 x, MediaListQuery query, TextSet texts)
    {
        var fields = new[] { ("release", x.ReleaseGroupId), ("back", query.Here), (PersonWishPage.Ask, "1") };
        var asks = x.WorkId is null;
        var page = x.WorkId is { } work ? TitlePage.AddressOf(work) + "?from=" + Uri.EscapeDataString(query.Here) : MusicReleasePage.AddressOf(x.PersonId, x.ReleaseGroupId, query.Here);
        return new MediaCard(x.Title, page)
        {
            Shape = MediaShape.Square, KindIcon = Ic.Music, Image = x.CoverUrl + "?w=250", Sources = [new(250, x.CoverUrl + "?w=250"), new(500, x.CoverUrl + "?w=500")], Kind = x.ArtistName,
            Availability = asks ? MediaAvailability.Requestable : MediaAvailability.None, CoverHref = asks ? page : null, CoverKey = asks ? "artist.open_release" : "media.cover.play",
            MenuItems =
            [
                .. asks ? new[] { MenuItem.Post("artist.wish", PersonWishPage.Door(x.PersonId), Ic.Plus, false, fields) } : [],
                MenuItem.Post("music.hide_release", MusicReleaseHidePage.Door(x.Id), Ic.X, false, ("back", query.Here)),
            ],
        };
    }

    private MediaCard Liking(TextSet texts)
    {
        var count = Liked.Count.ToString(CultureInfo.InvariantCulture) + (Liked.Count == Jularr.Backend.Data.PageRequest.MaximumPageSize ? "+" : "");
        var cover = Liked.Select(x => x.CoverUrl).FirstOrDefault(x => x is not null);
        return new MediaCard(MediaCards.Plain(texts, "playlist.liked"), PlaylistPage.LikedPath)
        {
            Shape = MediaShape.Square, KindIcon = "heart", Image = MediaCards.Image(cover, MediaCards.PosterWidth), Sources = MediaCards.Sources(cover, MediaCards.PosterWidth), Year = MediaCards.Fill(texts, "listen.playlist_count", count),
        };
    }

    private static MediaCard Playlist(PlaylistV1 x, TextSet texts)
    {
        var cover = x.CoverUrls.FirstOrDefault();
        return new MediaCard(x.Name, PlaylistPage.AddressOf(x.Id))
        {
            Shape = MediaShape.Square, KindIcon = Ic.Music, Image = MediaCards.Image(cover, MediaCards.PosterWidth), Sources = MediaCards.Sources(cover, MediaCards.PosterWidth), Year = MediaCards.Fill(texts, "listen.playlist_count", x.SongCount),
        };
    }

    private static MediaCard NewCard(TextSet texts) => new(MediaCards.Plain(texts, "playlist.new"), PlaylistEditPage.NewPath) { Shape = MediaShape.Square, KindIcon = Ic.Plus };
}

/// <summary>"Do not show again" on a new record of a followed artist.</summary>
[Page(Start + "{id}", Base.Service.Permissions.Session, MaxBody = 1024, PostOnly = true), Budget(Calls = 1, Trips = 8)]
public sealed class MusicReleaseHidePage(BaseSessionBridge bridge, DismissMusicNewReleaseV1 dismiss) : Page
{
    private const string Start = "/music-release/";

    public static string Door(long release) => Start + release.ToString(CultureInfo.InvariantCulture);

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<Base.Ui.PageResult> Post(PageContext c, FormData form)
    {
        if (!TitlePage.TryId(c.Route("id"), out var id)) return Base.Ui.PageResult.Fail(Error.NotFound("release_not_found", "No such release."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return Base.Ui.PageResult.Fail(Error.Forbidden("no_account"));
        try { await dismiss.ExecuteAsync<UpdateResult>(new MusicNewReleaseParametersV1(id), default(NoData), c.Ct); }
        catch (KeyNotFoundException) { return Base.Ui.PageResult.Fail(Error.NotFound("release_not_found", "No such release.")); }
        catch (SecurityException) { return Base.Ui.PageResult.Fail(Error.Forbidden("module_off", "The library is off.")); }
        catch (UnauthorizedAccessException) { return Base.Ui.PageResult.Fail(Error.Forbidden("no_account")); }
        return Base.Ui.PageResult.Redirect(FavoriteHeartPage.Back(form.Get("back")), "music.hint.hidden");
    }

    public override void Define(PageBody page) { }
}
