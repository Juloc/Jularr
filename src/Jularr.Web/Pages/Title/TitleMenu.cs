using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Collection.V1;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Collection.V1;
using Jularr.Backend.Service.User.Discover.V1;
using Jularr.Backend.Service.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// What a right click on a title offers (a card, a row, a season of its page), read when it is asked for, so no card carries it (<c>Assets/context.js</c>): the ways the title's own page has, each back to the page the person is on
/// (<c>back</c>). With <c>season</c> the lines are about that season.
/// </summary>
[Part(Route + "{id}", Base.Service.Permissions.Session), Budget(Calls = 5, Trips = 20)]
public sealed class TitleMenu(BaseSessionBridge bridge, ReadWorkV1 read, ReadWorkSeasonsV1 readSeasons, ReadDiscoverStoredV1 readStored, ReadCollectionsV1 readCollections, TextCatalog catalog) : Part
{
    public const string Route = "/title-menu/";

    private readonly List<MenuItem> _lines = [];
    private string _title = "";
    private TextSet _texts = TextSet.Empty;

    public override async ValueTask Load(PageContext c)
    {
        if (!TitlePage.TryId(c.Route("id"), out var id)) { c.Fail(Error.NotFound("title_not_found", "No such title.")); return; }
        var back = RequestChecks.LocalOrNull(c.Query("back")) ?? TitlePage.AddressOf(id);
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        var admin = c.Caller is { Role: Base.Accounts.Roles.Admin };
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        var title = new WorkParametersV1(id);
        try
        {
            var work = await read.ExecuteAsync<WorkDetailsV1>(title, c.Ct);
            _title = work.CanonicalTitle;
            if (c.Query("season") is not null)
            {
                IReadOnlyList<WorkSeasonV1> seasons = await readSeasons.ExecuteAsync<BaseDataList<WorkSeasonV1>>(title, c.Ct);
                // the address of the season the page opens with does not name it
                var number = c.QueryInt("season") ?? TitleHead.CurrentSeason(seasons);
                if (seasons.FirstOrDefault(x => x.SeasonNumber == number) is { } season) Season(work, season, admin, back);
                return;
            }
            var stored = DiscoverQuery.ScopeOf(work.MediaTypeId, work.MediaSubtypeId) is { } kind
                ? (await readStored.ExecuteAsync<Jularr.Backend.Data.PageResult<DiscoverStoredItemV1>>(new ReadDiscoverStoredDataV1([kind], includeDetails: true, workIds: [id]), c.Ct)).Items.FirstOrDefault() : null;
            Title(work, stored, admin, back);
            await CollectionsAsync(work, back, c.Ct);
        }
        catch (Exception e) when (e is KeyNotFoundException or SecurityException) { c.Fail(Error.NotFound("title_not_found", "No such title.")); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    private void Title(WorkDetailsV1 work, LibraryItemV1? stored, bool admin, string back)
    {
        if (stored is not null && MediaCards.PrimaryLine(stored) is { } play) _lines.Add(play);
        if (TitlePage.IsAsked(work)) _lines.Add(MenuItem.Post("title.withdraw", TitleRequest.UndoAddress(work.Id, work.RequestId!.Value, back), Ic.X));
        else if (work.IsRequestable)
        {
            // a game is asked for one of its platforms, a book in one of its forms: their dialogs have them
            if (work.MediaTypeId == MediaType.Game) _lines.Add(MenuItem.Link("title.request", TitleGameRequestPage.AddressOf(work.Id), Ic.Plus, dialog: true));
            else if (work.MediaTypeId == MediaType.Book) _lines.Add(MenuItem.Link("title.request", TitleBookRequestPage.AddressOf(work.Id), Ic.Plus, dialog: true));
            else
            {
                _lines.Add(MenuItem.Post(stored?.PlayAssetId is null ? "title.request" : "title.request_missing", TitleRequest.Door(work.Id), Ic.Plus, false, TitleRequest.Fields(back)));
                _lines.Add(MenuItem.Link("title.request_with", TitleRequestWithPage.AddressOf(work.Id), Ic.Clipboard, dialog: true));
            }
        }
        _lines.Add(MenuItem.Post(work.IsWatchlisted ? "title.menu.unlike" : "title.menu.like", FavoriteHeartPage.Door(work.Id), work.IsWatchlisted ? "heart" : Ic.HeartLine, false, ("back", back), (MediaHeart.Field, work.IsWatchlisted ? "false" : "true")));
        if (stored?.PlayAssetId is not null && work.MediaTypeId != MediaType.Game) Mark(work, null, work.ProgressStateId == ProgressStateType.Finished, back);
        _collections = _lines.Count;
        _lines.Add(MenuItem.Separator());
        _lines.Add(MenuItem.Link("title.unit.details", TitlePage.AddressOf(work.Id), Ic.Info));
        _lines.Add(MenuItem.Link("title.menu.tab", TitlePage.AddressOf(work.Id), "external") with { NewTab = true });
        if (admin) _lines.Add(MenuItem.Link("title.manage", WorkPage.Path + work.Id.ToString(CultureInfo.InvariantCulture), Ic.Sliders));
    }

    private int _collections;     // where the lines about collections stand

    // from the favourites: into one of the person's collections and out of the one that is shown; the page the person is on takes both (FavoritesPageBase.Post)
    private async Task CollectionsAsync(WorkDetailsV1 work, string back, CancellationToken ct)
    {
        if (!FavoritesPageBase.IsAddress(back, out var shown)) return;
        IReadOnlyList<CollectionV1> lists;
        try { lists = [.. await readCollections.ExecuteAsync<BaseDataList<CollectionV1>>(new CollectionsParametersV1(), ct)]; }
        catch (SecurityException) { return; }     // the module Collections is off
        var id = work.Id.ToString(CultureInfo.InvariantCulture);
        List<MenuItem> lines = [MenuItem.Post("favorites.select.to_collection", back, Ic.Folder, false, ("do", "set"), ("id", id))];
        if (lists.Any(x => x.Id == shown && !x.IsSmart)) lines.Add(MenuItem.Post("title.menu.uncollect", back, Ic.Minus, false, ("do", "remove"), ("id", id)));
        _lines.InsertRange(_collections, lines);
    }

    private void Season(WorkDetailsV1 work, WorkSeasonV1 season, bool admin, string back)
    {
        _title = season.SeasonNumber == 0 ? MediaCards.Plain(_texts, "title.specials") : MediaCards.Fill(_texts, "title.season", season.SeasonNumber);
        if (season.OpenCount > 0 && TitlePage.MayAskParts(work)) _lines.Add(MenuItem.Post("title.season.request", TitleRequest.Door(work.Id), Ic.Plus, false, TitleRequest.Fields(back, season.Id)));
        if (season.EpisodeCount > 0) Mark(work, season.Id, season.WatchedCount >= season.EpisodeCount, back);
        if (admin && work.IsWanted && season.AvailableCount < season.EpisodeCount) _lines.Add(MenuItem.Post("title.season.search", WorkActions.SearchStart(work.Id) + season.Id.ToString(CultureInfo.InvariantCulture), Ic.Search, false, ("back", back)));
    }

    private void Mark(WorkDetailsV1 work, long? unit, bool done, string back)
    {
        var word = TitlePage.Word(work);
        var many = unit is not null || work.MediaTypeId == MediaType.Series;
        _lines.Add(MenuItem.Post(done ? EpisodeSeen.TextKey(word, undo: true) : (many ? "title.all_" : "title.one_") + word.ToString().ToLowerInvariant(), TitleMarkPage.Door(work.Id), done ? Ic.X : many ? Ic.CheckAll : Ic.Check, false, [.. TitleMarkPage.Fields(back, unit, word), (EpisodeSeen.Field, done ? "false" : "true")]));
    }

    public override IComponent Define() => new Menu("media.more", [.. _lines]) { RowName = _title };
}
