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
using Jularr.Backend.Service.User.Music.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// An album. The seam for the music pages: <see cref="HeadKeys"/> are its keys in the head (Play, Shuffle), <see cref="Overview"/> its panel (the tracks with heart and menu, the artist, the facts), <see cref="ArtistHref"/> the one place that says where an artist's name leads.
/// The songs are <see cref="ReadAlbumSongsV1"/>'s, also those without a file; playing goes through the person's queue (<see cref="TitlePlayPage"/>), so a player bar only has to follow the queue.
/// </summary>
internal static class TitleAlbum
{
    /// <summary>The page of an artist. It is the person's page until the music pages have one of their own.</summary>
    public static string ArtistHref(long person, string? from = null) => PersonPage.AddressOf(person, from);

    /// <summary>Play and Shuffle for the head, the first the main key; none when no song is here.</summary>
    public static (PostButton Play, PostButton Shuffle)? HeadKeys(WorkDetailsV1 work, IReadOnlyList<WorkUnitItemV1> units, string here)
    {
        if (work.MediaTypeId != MediaType.Music || units.All(x => x.MediaAssetId is null)) return null;
        PostButton Key(string key, ButtonKind kind, string icon, bool shuffle) => new(TitlePlayPage.Door(work.Id), key) { Kind = kind, Mini = false, IconName = icon, Fields = [("back", here), .. shuffle ? new[] { ("shuffle", "1") } : []] };
        return (Key("title.play", ButtonKind.Primary, "play", false), Key("title.shuffle", ButtonKind.Neutral, Ic.Shuffle, true));
    }

    public static IComponent[] Overview(TitleBody t)
    {
        var side = new List<IComponent>(2);
        var by = t.Artists.Select(artist => new MediaCredit(artist.Name, MediaCards.Plain(t.Texts, "title.artist_page"), MediaCards.Image(artist.PersonId == t.Artist?.PersonId ? t.ArtistPicture : artist.ImageUrl, 500), ArtistHref(artist.PersonId, t.Href()))).ToArray();
        if (by.Length > 0) side.Add(new PanelPart("title.role.artist", new PanelCard(new MediaPeople(new PeopleGroup("title.role.artist", Ic.Music, by)) { Look = PeopleLook.Lines })));
        side.Add(new FactGroups(TitleOverview.Facts(t)) { Look = FactGroupsLook.Sheet });
        if (t.Songs.Count == 0) return [new PanelCols([new EmptyState(Ic.Music, "title.no_units") { Compact = true }], [.. side])];
        var length = t.Songs.Sum(x => x.DurationMs ?? 0);
        var note = MediaCards.Fill(t.Texts, "card.fact.tracks", t.Songs.Count) + (length > 0 ? " \u00b7 " + TitleHead.Length(t.Texts, (int)(length / 60000)) : "");
        var discs = t.Songs.Select(x => x.DiscNumber ?? 1).Distinct().ToArray();
        return [new PanelCols([.. discs.Select(disc => new PanelPart("title.tracks", new TrackList([.. t.Songs.Where(x => (x.DiscNumber ?? 1) == disc).Select(x => Row(t, x))]))
            { Note = discs.Length == 1 ? note : MediaCards.Fill(t.Texts, "title.disc", disc) })], [.. side])];
    }

    private static Track Row(TitleBody t, SongV1 x)
    {
        var id = x.WorkUnitId.ToString(CultureInfo.InvariantCulture); var here = t.Href(); var door = TitlePlayPage.Door(t.Work.Id);
        var name = string.IsNullOrWhiteSpace(x.Title) ? MediaCards.UnitText(t.Texts, WorkUnitType.Track, x.Number, null)! : x.Title;
        var artists = string.Join(", ", x.Artists);
        var album = string.Join(", ", t.Artists.Select(artist => artist.Name));
        return new Track(TitleUnits.Number(x.Number), name, x.MediaAssetId is { } asset ? "/Player/" + asset.ToString(CultureInfo.InvariantCulture) : null, x.DurationMs is > 0 and { } length ? TitleUnits.Clock(length) : null)
        {
            Id = "u" + id, Current = t.Song is { } asked ? x.WorkUnitId == asked : x.WorkUnitId == t.Known.Next?.UnitId && t.Work.ProgressStateId == ProgressStateType.InProgress, Artists = artists.Length > 0 && artists != album ? artists : null, Note = MediaCards.Plain(t.Texts, "title.unit.missing"),
            Heart = new MediaHeart(SongHeartPage.Door(x.WorkUnitId), x.IsLiked, ("back", here)),
            MenuItems =
            [
                .. x.MediaAssetId is null ? [] : new[]
                {
                    MenuItem.Post("title.play_from_here", door, "play", false, ("back", here), ("start", id)),
                    MenuItem.Post("title.play_next", door, Ic.SkipNext, false, ("back", here), ("next", id)),
                    MenuItem.Post("title.play_later", door, Ic.List, false, ("back", here), ("later", id)),
                    MenuItem.Link("listen.add", PlaylistAddPage.Song(x.WorkUnitId, here), Ic.Plus, dialog: true),
                },
                .. x.ArtistRefs.Select(artist => TitleArtist.ArtistLink(t.Texts, artist, here)),
            ],
        };
    }
}

/// <summary>The one post door that plays an album: from its start, shuffled (<c>shuffle=1</c>) or from one song on (<c>start</c>) it becomes the person's queue and the player opens; <c>next</c> and <c>later</c> put one song into the queue and the person stays.</summary>
[Page(Start + "{id}" + End, Base.Service.Permissions.Session, MaxBody = 1024, PostOnly = true), Budget(Calls = 3, Trips = 16)]
public sealed class TitlePlayPage(BaseSessionBridge bridge, StartPlayQueueV1 start, AddPlayQueueItemsV1 add, ReadPlayQueueV1 read) : Page
{
    private const string Start = TitlePage.Path, End = "/play";

    public static string Door(long work) => Start + work.ToString(CultureInfo.InvariantCulture) + End;

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<Base.Ui.PageResult> Post(PageContext c, FormData form)
    {
        if (!TitlePage.TryId(c.Route("id"), out var id)) return Base.Ui.PageResult.Fail(Error.NotFound("title_not_found", "No such title."));
        var back = RequestChecks.LocalOrNull(form.Get("back")) ?? TitlePage.AddressOf(id);
        long? Song(string name) => TitlePage.TryId(form.Get(name), out var song) ? song : null;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return Base.Ui.PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            var next = Song("next");
            if ((next ?? Song("later")) is { } song)
            {
                await add.ExecuteAsync<PlayQueueVersionV1>(new MusicParametersV1(), new AddPlayQueueDataV1(workUnitIds: [song], next: next is not null), c.Ct);
                return Base.Ui.PageResult.Redirect(back, next is not null ? "title.hint.play_next" : "title.hint.play_later");
            }
            await start.ExecuteAsync<PlayQueueVersionV1>(new MusicParametersV1(), new StartPlayQueueDataV1(albumWorkId: id, startWorkUnitId: Song("start"), shuffle: form.Get("shuffle") == "1"), c.Ct);
            var queue = await read.ExecuteAsync<PlayQueueV1>(new MusicParametersV1(), c.Ct);
            return Base.Ui.PageResult.Redirect(queue.Items.FirstOrDefault(x => x.ItemId == queue.CurrentItemId)?.Song.MediaAssetId is { } asset ? "/Player/" + asset.ToString(CultureInfo.InvariantCulture) : back);
        }
        catch (KeyNotFoundException) { return Base.Ui.PageResult.Fail(Error.NotFound("title_not_found", "No such title.")); }
        catch (DataValidationException) { return Base.Ui.PageResult.Redirect(back, "title.hint.play_none"); }
        catch (SecurityException) { return Base.Ui.PageResult.Fail(Error.Forbidden("module_off", "Playback is off.")); }
        catch (UnauthorizedAccessException) { return Base.Ui.PageResult.Fail(Error.Forbidden("no_account")); }
    }

    public override void Define(PageBody page) { }
}

/// <summary>The heart of a song: <c>liked=true</c> likes it, <c>false</c> takes that back (base's <see cref="MediaHeart"/>, so <c>heart.js</c> changes it in place).</summary>
[Page(Start + "{id}", Base.Service.Permissions.Session, MaxBody = 1024, PostOnly = true), Budget(Calls = 1, Trips = 6)]
public sealed class SongHeartPage(BaseSessionBridge bridge, LikeSongV1 like, UnlikeSongV1 unlike) : Page
{
    private const string Start = "/song-heart/";

    public static string Door(long unit) => Start + unit.ToString(CultureInfo.InvariantCulture);

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<Base.Ui.PageResult> Post(PageContext c, FormData form)
    {
        if (!TitlePage.TryId(c.Route("id"), out var id)) return Base.Ui.PageResult.Fail(Error.NotFound("song_not_found", "No such song."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return Base.Ui.PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            if (MediaHeart.Wanted(form)) await like.ExecuteAsync<UpdateResult>(new MusicSongParametersV1(id), default(NoData), c.Ct);
            else await unlike.ExecuteAsync<UpdateResult>(new MusicSongParametersV1(id), default(NoData), c.Ct);
        }
        catch (KeyNotFoundException) { return Base.Ui.PageResult.Fail(Error.NotFound("song_not_found", "No such song.")); }
        catch (SecurityException) { return Base.Ui.PageResult.Fail(Error.Forbidden("module_off", "The library is off.")); }
        catch (UnauthorizedAccessException) { return Base.Ui.PageResult.Fail(Error.Forbidden("no_account")); }
        return Base.Ui.PageResult.Redirect(FavoriteHeartPage.Back(form.Get("back")));
    }

    public override void Define(PageBody page) { }
}
