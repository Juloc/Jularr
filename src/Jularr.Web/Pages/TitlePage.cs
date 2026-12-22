using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Game.V1;
using Jularr.Backend.Service.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The page of a title (stage 2, user page), slice 1: what it reads and its head, base's <see cref="MediaHero"/> with the tags, the summary, how far the person is and the button for what comes next (<see cref="TitleHead"/>).
/// Episodes, languages, facts, similar titles and the forms (watchlist, seen, request) follow; until then "Alles zum Titel" and the request buttons lead to the old host's page, so nothing is out of reach.
/// A game has its own page (<see cref="GameTitleView"/>): play buttons, save states, versions and details.
/// Open to every signed-in role: the backend checks its own right (<c>profile.media.read</c>) for the mapped account and shows a title only to a profile that may see it.
/// </summary>
// the mapped account, the title, its seasons and one season's episodes (or its files), the mark that it was opened; a catalog title opened for the first time takes its details once and is read again.
// A game reads its versions instead and the states of each of its save sets (rarely more than two).
[Page(Path + "{id}", Base.Service.Permissions.Session), Budget(Calls = 6, Trips = 16)]
public sealed class TitlePage(BaseSessionBridge bridge, OpenWorkV1 open, ReadWorkV1 read, ReadWorkSeasonsV1 readSeasons, ReadWorkEpisodesV1 readEpisodes, ReadWorkAvailabilityV1 readFiles,
    ReadGameVersionsV1 readVersions, ReadGameSaveEntriesV1 readSaves) : Page
{
    public const string Path = "/title/";

    private const string DefaultBack = MyLibraryPage.Path;

    private WorkDetailsV1? _work;
    private IReadOnlyList<WorkSeasonV1> _seasons = [];
    private TitleNext? _next;
    private GameTitle? _game;
    private string _back = DefaultBack;

    public override async ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) { c.Fail(Error.NotFound("title_not_found", "No such title.")); return; }
        // without script "Back" follows this address: the list the person came from, never another host
        _back = RequestChecks.LocalOrNull(c.Query("from")) ?? DefaultBack;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        var title = new WorkParametersV1(id);
        try
        {
            var work = await read.ExecuteAsync<WorkDetailsV1>(title, c.Ct);
            // opening counts as viewed; a title that has only its catalog row takes its details here, so the page comes whole (when the catalog cannot give them it shows the row)
            var opened = await open.ExecuteAsync<OpenedWorkV1>(title, default(NoData), c.Ct);
            if (work.AwaitsDetails && !opened.AreDetailsUnavailable) work = await read.ExecuteAsync<WorkDetailsV1>(title, c.Ct);
            if (work.MediaTypeId == MediaType.Series)
            {
                _seasons = await readSeasons.ExecuteAsync<BaseDataList<WorkSeasonV1>>(title, c.Ct);
                if (TitleHead.CurrentSeason(_seasons) is { } season)
                    _next = TitleHead.NextEpisode(await readEpisodes.ExecuteAsync<BaseDataList<WorkEpisodeV1>>(new ReadWorkEpisodesParametersV1(id, season), c.Ct));
            }
            else if (work.MediaTypeId == MediaType.Game && await GameAsync(title, c.Ct) is { } game) _game = game;
            else _next = TitleHead.NextFile((await readFiles.ExecuteAsync<PageResult<WorkAvailabilityV1>>(new ReadWorkAvailabilityParametersV1(id, page: 1, pageSize: Jularr.Backend.Data.PageRequest.MaximumPageSize), c.Ct)).Items);
            _work = work;
        }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("title_not_found", "No such title.")); }
        // the Library module is off or the right is missing: the title is not there for this person
        catch (SecurityException) { c.Fail(Error.NotFound("title_not_found", "No such title.")); }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    // null where this person has no games to play (the module is off, the right is missing): the page is then the plain one
    private async ValueTask<GameTitle?> GameAsync(WorkParametersV1 title, CancellationToken ct)
    {
        try
        {
            var versions = await readVersions.ExecuteAsync<BaseDataList<GameVersionV1>>(title, ct);
            var states = new List<GameState>();
            foreach (var version in GameTitle.SaveSets([.. versions]))
                states.AddRange((await readSaves.ExecuteAsync<BaseDataList<GameSaveEntryV1>>(new GameParametersV1(version.MediaAssetId), ct)).Select(entry => new GameState(version, entry)));
            return GameTitle.Of([.. versions], states);
        }
        catch (SecurityException) { return null; }
    }

    public override void Define(PageBody page)
    {
        if (_work is not { } work) { page.Title("title.title"); return; }
        page.TitleOf(work.CanonicalTitle);
        page.WithoutHead();     // the banner is the head: the name stands once
        if (_game is { } game) page.Add(GameView(game, work));
        else page.Add(new Compose((ref Html h) => Hero(work, h.Texts).Write(ref h)));
    }

    // what the game's own buttons do not cover: the trailer, a request for what is missing, and for a game the browser cannot play the old host's page
    private GameTitleView GameView(GameTitle game, WorkDetailsV1 work)
    {
        var old = OldPage(work);
        var main = game.Main is not null ? null
            : PlexOf(work) is { } plex ? new LinkButton(plex, "title.plex", true) { IconName = "play", NewTab = true }
            : work.IsRequestable ? new LinkButton(old, "title.request", true) { IconName = Ic.Plus } : null;
        var more = new List<LinkButton>();
        if (Trailer(work) is { } trailer) more.Add(trailer);
        if (work.IsRequestable && game.Main is not null) more.Add(new LinkButton(old, "title.request_missing", ButtonKind.Outline) { IconName = Ic.Plus });
        if (game.Main is null) more.Add(new LinkButton(old, "title.all", ButtonKind.Outline) { IconName = Ic.List });
        return new GameTitleView(game, work, _back, more, main);
    }

    private static string OldPage(WorkDetailsV1 work) => "/Details/" + work.Id.ToString(CultureInfo.InvariantCulture);

    private static string? PlexOf(WorkDetailsV1 work) => Uri.TryCreate(work.PlexUrl, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps ? work.PlexUrl : null;

    private static LinkButton? Trailer(WorkDetailsV1 work) => work.TrailerKey is { Length: > 0 } key
        ? new LinkButton("https://www.youtube.com/watch?v=" + Uri.EscapeDataString(key), "title.trailer", ButtonKind.Neutral) { IconName = Ic.Video, NewTab = true } : null;

    private MediaHero Hero(WorkDetailsV1 work, TextSet texts)
    {
        var old = OldPage(work);
        var plex = _next is null ? PlexOf(work) : null;
        var main = _next is { } next ? TitleHead.Main(work, next, texts)
            : plex is not null ? new LinkButton(plex, "title.plex", true) { IconName = "play", NewTab = true }
            : work.IsRequestable ? new LinkButton(old, "title.request", true) { IconName = Ic.Plus } : null;
        var more = new List<LinkButton>();
        if (Trailer(work) is { } trailer) more.Add(trailer);
        if (work.IsRequestable && (_next is not null || plex is not null)) more.Add(new LinkButton(old, "title.request_missing", ButtonKind.Neutral) { IconName = Ic.Plus });
        more.Add(new LinkButton(old, "title.all", ButtonKind.Neutral) { IconName = Ic.List });
        return new MediaHero(work.CanonicalTitle, TitleHead.Synopsis(work.Overview))
        {
            Image = MediaCards.Image(work.BackdropUrl), Poster = MediaCards.Image(work.PosterUrl), Back = _back,
            Tags = [.. TitleHead.Tags(work, _seasons.Where(season => season.SeasonNumber != 0).Sum(season => season.EpisodeCount), texts)],
            Progress = TitleHead.Progress(work, _seasons, _next, texts),
            Primary = main, More = [.. more],
        };
    }
}
