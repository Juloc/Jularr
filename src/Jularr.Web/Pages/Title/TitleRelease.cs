using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.System.Media.V1;
using Jularr.Backend.Service.User.Music.V1;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Pages;

/// <summary>A record of an artist that the library does not have, as its page and the part with its songs read it. Reading it writes nothing: only "Request" makes a title of it.</summary>
public sealed class ReleaseData(BaseSessionBridge bridge, ReadMusicArtistV1 readArtist, ReadAuthenticationV1 authentication, ReleaseSongRuns runs, TextCatalog catalog)
{
    public MusicArtistReleaseV1? Release { get; private set; }
    public MusicArtistHeadV1? Artist { get; private set; }
    public bool MayRequest { get; private set; }
    public TextSet Texts { get; private set; } = TextSet.Empty;
    public string Back { get; private set; } = MyLibraryPage.Path;
    public bool Failed { get; private set; }
    public IReadOnlyList<ReleaseSongV1>? Songs { get; private set; }

    public string Here => MusicReleasePage.AddressOf(Artist!.Id, Release!.ReleaseGroupId, Back);

    public async ValueTask LoadAsync(PageContext c, bool again)
    {
        Texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        if (!TitlePage.TryId(c.Route("id"), out var id) || c.Route("release") is not { } release || !ReleaseSongRuns.IsName(release)) { Missing(c); return; }
        Back = RequestChecks.LocalOrNull(c.Query("from")) ?? PersonPage.AddressOf(id);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            var music = await readArtist.ExecuteAsync<MusicArtistV1>(new MusicArtistParametersV1(id), c.Ct);
            Release = music.Missing.FirstOrDefault(x => x.ReleaseGroupId == release);
            if (Release is null) { Missing(c); return; }
            Artist = music.Artist;
            MayRequest = (await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct)).Permissions.Contains("profile.requests.update", StringComparer.Ordinal);
            // it has a title already: the title's page is the record's page
            if (Release.WorkId is { } work) return;
            (Failed, Songs) = runs.Start(release, again);
        }
        catch (KeyNotFoundException) { Missing(c); }
        catch (SecurityException) { Missing(c); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    private static void Missing(PageContext c) => c.Fail(Error.NotFound("album_not_found", "No such album."));

    public IComponent SongList()
    {
        if (Failed) return new EmptyState(Ic.Music, "artist.no_answer", "release.no_answer_text", Here + "&retry=1", "artist.try_again", Ic.Refresh) { Compact = true };
        if (Songs is null) return new Chips("title.tracks", new Chip(Here, null, false, MediaCards.Plain(Texts, "release.loading")) { Waiting = true });
        if (Songs.Count == 0) return new EmptyState(Ic.Music, "title.no_units") { Compact = true };
        var length = Songs.Sum(x => x.DurationMs ?? 0);
        var note = MediaCards.Fill(Texts, "card.fact.tracks", Songs.Count) + (length > 0 ? " \u00b7 " + TitleHead.Length(Texts, (int)(length / 60000)) : "");
        var discs = Songs.Select(x => x.Disc).Distinct().ToArray();
        return new El(Tag.Div, [.. discs.Select(disc => new PanelPart("title.tracks", new TrackList([.. Songs.Where(x => x.Disc == disc)
            .Select(x => new Track(TitleUnits.Number(x.Number), x.Title, null, x.DurationMs is > 0 and { } ms ? TitleUnits.Clock(ms) : null))]))
            { Note = discs.Length == 1 ? note : MediaCards.Fill(Texts, "title.disc", disc) })]).Class("stack");
    }
}

/// <summary>
/// The page of a record the library does not have (<c>/person/{id}/release/{releaseGroup}</c>), with the look of an album's: cover, artist, year, its songs as MusicBrainz names them (read beside the page) and "Request", which makes
/// the title and asks for it. A record that has a title already leads to that.
/// </summary>
[Page(PersonPage.Start + "{id}/release/{release}", Base.Service.Permissions.Session), Budget(Calls = 2, Trips = 24, Kb = 260)]
public sealed class MusicReleasePage(ReleaseData data) : Page
{
    public const string Region = "release";
    private const string StreamStart = "/api/live/release-read/", PartStart = "/release-part/";

    public static string AddressOf(long person, string release, string? from = null) =>
        PersonPage.Start + person.ToString(CultureInfo.InvariantCulture) + "/release/" + Uri.EscapeDataString(release) + (from is null ? "" : "?from=" + Uri.EscapeDataString(from));

    public override async ValueTask Load(PageContext c)
    {
        await data.LoadAsync(c, c.Query("retry") == "1");
        if (data.Release?.WorkId is { } work) c.Redirect(TitlePage.AddressOf(work) + "?from=" + Uri.EscapeDataString(data.Back));
    }

    public override void Define(PageBody page)
    {
        var release = data.Release!;
        var artist = data.Artist!;
        var kind = LibraryKind.Of(MediaType.Music, null);
        page.TitleOf(release.Title);
        page.HeadInPage(MediaCards.Plain(data.Texts, kind?.TextKey ?? "mylibrary.all")).Back(data.Back);
        page.Place(LibraryKind.PlaceOf(DiscoverQuery.Route, kind));

        var tags = new List<MediaTag>(2) { new(artist.Name, Href: PersonPage.AddressOf(artist.Id, data.Here)) };
        if (release.FirstReleaseDate is { Length: >= 4 } date) tags.Add(new MediaTag(date[..4]));
        var cover = release.CoverUrl.StartsWith("/api/v1/music/", StringComparison.Ordinal);
        var hero = new MediaHero(release.Title, "")
        {
            Look = MediaHeroLook.Wide, Poster = cover ? release.CoverUrl + "?w=500" : MediaCards.Image(release.CoverUrl, MediaCards.PosterWidth),
            PosterSources = cover ? [new(250, release.CoverUrl + "?w=250"), new(500, release.CoverUrl + "?w=500")] : [], SquarePoster = true, PosterSign = Ic.Music, Tags = [.. tags],
            PrimaryPost = data.MayRequest ? new PostButton(PersonWishPage.Door(artist.Id), "artist.wish")
                { Kind = ButtonKind.Primary, IconName = Ic.Plus, Fields = [("release", release.ReleaseGroupId), ("back", data.Back), (PersonWishPage.Ask, "1")] } : null,
        };
        IComponent songs = data.Songs is null && !data.Failed
            ? new LiveRegion(Region, PartStart + artist.Id.ToString(CultureInfo.InvariantCulture) + "/" + release.ReleaseGroupId + "?from=" + Uri.EscapeDataString(data.Back), StreamStart + release.ReleaseGroupId, data.SongList()) { Waiting = true }
            : data.SongList();
        page.Add(new El(Tag.Div, hero, songs).Class("stack"));
    }

    /// <summary>Opens the stream the page follows while the songs are read.</summary>
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var hub = endpoints.ServiceProvider.GetRequiredService<LiveHub>();
        endpoints.ServiceProvider.GetRequiredService<ReleaseSongRuns>().Changed += name => hub.PublishRegion(Topic(name), Region);
        endpoints.MapLiveStream(StreamStart + "{run}", Base.Service.Permissions.Session, call => Topic(call["run"]), [LiveValue.Check("run", ReleaseSongRuns.IsName)]);
    }

    private static string Topic(string name) => "release-read:" + name;
}

/// <summary>The songs of a record, asked for again when they have been read.</summary>
[Part("/release-part/{id}/{release}", Base.Service.Permissions.Session), Budget(Calls = 2, Trips = 24, Kb = 200)]
public sealed class MusicReleasePart(ReleaseData data) : Part
{
    public override ValueTask Load(PageContext c) => data.LoadAsync(c, false);

    public override IComponent Define() => data.Artist is null ? new El(Tag.Div) : data.SongList();
}
