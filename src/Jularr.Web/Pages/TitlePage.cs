using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The page of a title (stage 2, user page), slice 1: what it reads and its head, base's <see cref="MediaHero"/> with the tags, the summary, how far the person is and the button for what comes next (<see cref="TitleHead"/>).
/// Episodes, languages, facts, similar titles and the forms (watchlist, seen, request) follow; until then "Alles zum Titel" and the request buttons lead to the old host's page, so nothing is out of reach.
/// Open to every signed-in role: the backend checks its own right (<c>profile.media.read</c>) for the mapped account and shows a title only to a profile that may see it.
/// </summary>
// the mapped account, the title, its seasons and one season's episodes (or its files), the mark that it was opened; a catalog title opened for the first time takes its details once and is read again
[Page(Path + "{id}", Base.Service.Permissions.Session), Budget(Calls = 2, Trips = 14)]
public sealed class TitlePage(BaseSessionBridge bridge, OpenWorkV1 open, ReadWorkV1 read, ReadWorkSeasonsV1 readSeasons, ReadWorkEpisodesV1 readEpisodes, ReadWorkAvailabilityV1 readFiles,
    ReadWorkCreditsV1 readCredits) : Page
{
    public const string Path = "/title/";

    private const string DefaultBack = MyLibraryPage.Path;

    private WorkDetailsV1? _work;
    private IReadOnlyList<WorkSeasonV1> _seasons = [];
    private TitleNext? _next;
    private string _authors = "";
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
            else _next = TitleHead.NextFile((await readFiles.ExecuteAsync<PageResult<WorkAvailabilityV1>>(new ReadWorkAvailabilityParametersV1(id, page: 1, pageSize: Jularr.Backend.Data.PageRequest.MaximumPageSize), c.Ct)).Items);
            // the request dialog of a book names who wrote it
            if (work.MediaTypeId == MediaType.Book && work.IsRequestable)
                _authors = string.Join(", ", (await readCredits.ExecuteAsync<BaseDataList<WorkCreditV1>>(title, c.Ct)).Where(person => person.PersonRoleId == PersonRole.Author).Select(person => person.Name));
            _work = work;
        }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("title_not_found", "No such title.")); }
        // the Library module is off or the right is missing: the title is not there for this person
        catch (SecurityException) { c.Fail(Error.NotFound("title_not_found", "No such title.")); }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    public override void Define(PageBody page)
    {
        if (_work is not { } work) { page.Title("title.title"); return; }
        page.TitleOf(work.CanonicalTitle);
        page.WithoutHead();     // the banner is the head: the name stands once
        page.Add(new Compose((ref Html h) =>
        {
            // a book has no backdrop of its own: its cover stands in, blurred like the head of an album (title.css)
            var cover = work.MediaTypeId == MediaType.Book && MediaCards.Image(work.BackdropUrl) is null && MediaCards.Image(work.PosterUrl) is not null;
            if (cover) { h.Use("title.css"); h.Open(Tag.Div); h.Class("title-cover-head"u8); }
            Hero(work, h.Texts).Write(ref h);
            if (cover) h.Close(Tag.Div);
        }));
        if (work.MediaTypeId == MediaType.Book && work.IsRequestable) page.Add(BookWishPage.Dialog(work.Id, work.CanonicalTitle, _authors, MediaCards.Image(work.PosterUrl)));
    }

    private MediaHero Hero(WorkDetailsV1 work, TextSet texts)
    {
        var old = "/Details/" + work.Id.ToString(CultureInfo.InvariantCulture);
        var plex = _next is null && Uri.TryCreate(work.PlexUrl, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps ? work.PlexUrl : null;
        var book = work.MediaTypeId == MediaType.Book;
        var ask = book ? BottomSheet.Opener(BookWishPage.Sheet) : old;
        // a book's audiobook opens the new page and is "Hören"
        var main = _next is { } heard && book && heard.Asset == MediaAssetType.Audio
            ? new LinkButton(AudiobooksPage.Path + "/" + heard.AssetId.ToString(CultureInfo.InvariantCulture), heard.Started ? "title.listen_on_plain" : "title.hear", true) { IconName = Ic.Headphones }
            : _next is { } next ? TitleHead.Main(work, next, texts)
            : plex is not null ? new LinkButton(plex, "title.plex", true) { IconName = "play", NewTab = true }
            : work.IsRequestable ? new LinkButton(ask, book ? "music.request" : "title.request", true) { IconName = Ic.Plus } : null;
        var more = new List<LinkButton>();
        if (work.TrailerKey is { Length: > 0 } trailer) more.Add(new LinkButton("https://www.youtube.com/watch?v=" + Uri.EscapeDataString(trailer), "title.trailer", ButtonKind.Neutral) { IconName = Ic.Video, NewTab = true });
        if (work.IsRequestable && (_next is not null || plex is not null)) more.Add(new LinkButton(ask, book ? "music.request" : "title.request_missing", ButtonKind.Neutral) { IconName = Ic.Plus });
        more.Add(new LinkButton(old, "title.all", ButtonKind.Neutral) { IconName = Ic.List });
        return new MediaHero(work.CanonicalTitle, TitleHead.Synopsis(work.Overview))
        {
            Image = MediaCards.Image(work.BackdropUrl) ?? (book ? MediaCards.Image(work.PosterUrl) : null), Poster = MediaCards.Image(work.PosterUrl), Back = _back,
            Tags = [.. TitleHead.Tags(work, _seasons.Where(season => season.SeasonNumber != 0).Sum(season => season.EpisodeCount), texts)],
            Progress = TitleHead.Progress(work, _seasons, _next, texts),
            Primary = main, More = [.. more],
        };
    }
}
