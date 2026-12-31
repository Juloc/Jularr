using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.User.Live.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Live.V1;
using Jularr.Backend.Service.User.Request.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The requests of the signed-in person as a list asks for them: the medium (<c>/requests/{kind}</c>), the list (<c>?list=</c>, see <see cref="ListOf"/>), the order (<c>?sort=</c>) and the page (<c>?page=</c>), read with <see cref="ReadRequestsV1"/> inside <see cref="BaseSessionBridge"/>.
/// </summary>
public sealed record RequestList(LibraryKind? Kind, string List, int Number, int Size)
{
    public RequestSortType Sort { get; init; } = RequestSortType.Newest;

    /// <summary>The one choice of which requests: the three tabs of before and the single states.</summary>
    public static readonly string[] Lists = ["open", "awaiting", "active", "done", "problems", "history", "all"];

    public static readonly (string Word, RequestSortType Sort)[] Sorts = [("", RequestSortType.Newest), ("oldest", RequestSortType.Oldest), ("status", RequestSortType.Status), ("title", RequestSortType.Title)];

    // "open" is two filters of the service: their requests are read whole, this many at a time and at most this often, and paged here
    private const int WholeSize = Jularr.Backend.Data.PageRequest.MaximumPageSize, WholeReads = 40;

    public const string ListId = "requests-list";
    public const int PageSize = 25;

    /// <summary>The region of the list: the host's live stream names it when one of the person's own requests changes (<c>/live/events</c>), and base asks <see cref="RequestsLive"/> for the list again.</summary>
    public const string Region = "requests", Stream = "/live/events";

    public IReadOnlyList<RequestDetailsV1> Items { get; private init; } = [];
    // the phase and, while it downloads, the percent of the requests that are under way
    private IReadOnlyDictionary<long, LiveRequestV1> Live { get; init; } = new Dictionary<long, LiveRequestV1>();
    private bool More { get; init; }

    public static RequestList Of(PageContext c, LibraryKind? kind, int size)
    {
        var number = c.QueryInt("page") ?? 1;
        return new(kind, ListOf(c.Query("list")), number is >= 1 and <= 4000 ? number : 1, size)     // 4000 pages: the service refuses an offset above 100000
        {
            Sort = Sorts.FirstOrDefault(x => x.Word == c.Query("sort")).Sort is var sort && sort != default ? sort : RequestSortType.Newest,
        };
    }

    /// <summary>The list a <c>?list=</c> value names (one of <see cref="Lists"/>); anything else is "open".</summary>
    public static string ListOf(string? value) => Lists.Contains(value) ? value! : "open";

    /// <summary>The filters of the service a list reads: Open is waiting for approval plus being fetched, Available is what is there, All is everything.</summary>
    public static RequestListFilterType[] Filters(string? list) => ListOf(list) switch
    {
        "awaiting" => [RequestListFilterType.Awaiting],
        "active" => [RequestListFilterType.Active],
        "problems" => [RequestListFilterType.Problems],
        "history" => [RequestListFilterType.History],
        "done" => [RequestListFilterType.Available],
        "all" => [RequestListFilterType.All],
        _ => [RequestListFilterType.Awaiting, RequestListFilterType.Active],
    };

    /// <summary>The page's address for a medium, a list and an order.</summary>
    public static string Address(LibraryKind? kind, string list, RequestSortType sort = RequestSortType.Newest) => ListFilters.Address(RequestsPage.Path + (kind is null ? "" : "/" + kind.Key),
        [("list", list == "open" ? null : list), ("sort", SortWord(sort))]);

    public static string SortWord(RequestSortType sort) => Sorts.First(x => x.Sort == sort).Word;

    /// <summary>The word of an order in the texts.</summary>
    public static string SortName(RequestSortType sort) => SortWord(sort) is { Length: > 0 } word ? word : "newest";

    /// <summary>The same list with its requests; null after <see cref="PageContext.Fail"/>.</summary>
    public async Task<RequestList?> ReadAsync(PageContext c, BaseSessionBridge bridge, ReadRequestsV1 read, ReadLiveV1 live, TextSet texts)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return null; }
        var (types, subtypes) = MediaPages.Filter(Kind);
        var filters = Filters(List);
        try
        {
            async Task<IReadOnlyList<RequestDetailsV1>> Page(RequestListFilterType filter, int number, int size) =>
                (await read.ExecuteAsync<Jularr.Backend.Data.PageResult<RequestDetailsV1>>(new ReadRequestsParametersV1(number, size, filter, Sort, types, subtypes), c.Ct)).Items;

            if (filters.Length == 1)
            {
                var items = await Page(filters[0], Number, PageSize);
                return await UnderWay(this with { Items = items, More = items.Count == PageSize });
            }
            var rows = new List<RequestDetailsV1>();
            foreach (var filter in filters)
                for (var number = 1; number <= WholeReads; number++)
                {
                    var items = await Page(filter, number, WholeSize);
                    rows.AddRange(items);
                    if (items.Count < WholeSize) break;
                }
            var ordered = Ordered(rows.DistinctBy(x => x.Id), texts);
            var from = (Number - 1) * PageSize;
            return await UnderWay(this with { Items = [.. ordered.Skip(from).Take(PageSize)], More = rows.Count > from + PageSize });

            async Task<RequestList> UnderWay(RequestList list) =>
                list.Items.Any(x => x.AcquisitionRequestStatusTypeId < AcquisitionRequestStatusType.Completed)
                    ? list with { Live = (await live.ExecuteAsync<Jularr.Backend.Data.Common.BaseDataList<LiveRequestV1>>(new ReadLiveParametersV1(), c.Ct)).ToDictionary(x => x.Id) }
                    : list;
        }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); return null; }
    }

    // the service's own orders, over the requests of two filters together
    private IEnumerable<RequestDetailsV1> Ordered(IEnumerable<RequestDetailsV1> rows, TextSet texts)
    {
        IOrderedEnumerable<RequestDetailsV1> Newest(IOrderedEnumerable<RequestDetailsV1> by) => by.ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id);
        return Sort switch
        {
            RequestSortType.Oldest => rows.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id),
            RequestSortType.Status => Newest(rows.OrderBy(x => x.AcquisitionRequestStatusTypeId switch
            {
                AcquisitionRequestStatusType.Failed => 0,
                <= AcquisitionRequestStatusType.Completed => (int)x.AcquisitionRequestStatusTypeId,
                _ => 7,
            })),
            RequestSortType.Title => Newest(rows.OrderBy(x => x.CanonicalTitle, PersonOrder.Of(texts))),
            _ => rows.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id),
        };
    }

    /// <summary>The address of <see cref="RequestsLive"/> for this list.</summary>
    public string PartAddress() => RequestsLive.Route + "?" + (Kind is null ? "" : "kind=" + Kind.Key + "&") + "list=" + List + (Sort == RequestSortType.Newest ? "" : "&sort=" + SortWord(Sort)) +
        (Number == 1 ? "" : "&page=" + Number.ToString(CultureInfo.InvariantCulture));

    /// <summary>The next requests: the page's own address without script, the part that adds them in place with it.</summary>
    public Pager Next()
    {
        var next = "page=" + (Number + 1).ToString(CultureInfo.InvariantCulture);
        var here = Address(Kind, List, Sort);
        return new Pager(More ? here + (here.Contains('?', StringComparison.Ordinal) ? "&" : "?") + next : null)
        {
            Part = More ? RequestsRows.Route + "?" + (Kind is null ? "" : "kind=" + Kind.Key + "&") + "list=" + List + "&" + (Sort == RequestSortType.Newest ? "" : "sort=" + SortWord(Sort) + "&") + next : null, Into = ListId,
        };
    }

    /// <summary>The list as the page and <see cref="RequestsLive"/> write it.</summary>
    public IComponent View(TextSet texts) => new MediaItemList(Rows(texts)) { ListId = ListId, Beside = true, Size = Size, EagerFirst = MediaListQuery.FirstSeen }.Add(Next());

    public MediaItem[] Rows(TextSet texts) => [.. Items.Select(Row(texts))];

    private Func<RequestDetailsV1, MediaItem> Row(TextSet texts) => x =>
    {
        var live = Live.GetValueOrDefault(x.Id);
        var status = live?.AcquisitionRequestStatusTypeId ?? x.AcquisitionRequestStatusTypeId;
        int? percent = status == AcquisitionRequestStatusType.Downloading ? live?.ProgressPercent : null;
        return new MediaItem(x.CanonicalTitle, MediaCards.DetailsHref(x.WorkId))
        {
        Image = MediaCards.Image(x.PosterUrl, MediaCards.PosterWidth), Sources = MediaCards.Sources(x.PosterUrl, MediaCards.PosterWidth), Kind = MediaCards.KindWord(texts, x.MediaTypeId, x.MediaSubtypeId),
        KindIcon = MediaCards.KindIcon(x.MediaTypeId, x.MediaSubtypeId), State = percent is null ? Status(status) : null,
        // how far a download is, in base's words for it
        Availability = percent is null ? MediaAvailability.None : MediaAvailability.Downloading, AvailabilityPercent = percent,
        Line = new Compose((ref Html h) => { if (MediaCards.AskedParts(texts, x.UnitKeys) is { } parts) { h.Text(parts); h.Text(" · "); } h.T("requests.asked"); h.Text(" "); h.Ago(new DateTimeOffset(DateTime.SpecifyKind(x.CreatedAt, DateTimeKind.Utc))); }),
        };
    };

    private static Badge Status(AcquisitionRequestStatusType status) => status switch
    {
        AcquisitionRequestStatusType.Open => Badge.Wait("requests.status.open"),
        AcquisitionRequestStatusType.Approved => Badge.Info("requests.status.approved"),
        AcquisitionRequestStatusType.Searching => Badge.Info("requests.status.searching"),
        AcquisitionRequestStatusType.Downloading => Badge.Info("requests.status.downloading"),
        AcquisitionRequestStatusType.Importing => Badge.Info("requests.status.importing"),
        AcquisitionRequestStatusType.Completed => Badge.Ok("requests.status.completed"),
        AcquisitionRequestStatusType.Failed => Badge.Fail("requests.status.failed"),
        AcquisitionRequestStatusType.Rejected => Badge.No("requests.status.rejected"),
        _ => Badge.No("requests.status.cancelled"),
    };
}

/// <summary>
/// "My requests", read-only: the requests of the signed-in person for every medium (<see cref="RequestsPage"/>) or one (<see cref="RequestsKindPage"/>, <c>/requests/{kind}</c>, the word of a <see cref="LibraryKind"/>; an unknown one is 404), as tabs Open / Waiting / Being fetched / Available / Problem / Closed / All with the order beside them
/// and one row of media per request (the cover, the title, its kind, when it was asked for and its state) that leads to the title. The next ones are added in place (<see cref="RequestsRows"/>).
/// Every signed-in role may open it (<see cref="Permissions.Session"/>); the backend checks <c>profile.requests.read</c> itself for the mapped account, and a person with no mapped Jularr account gets the same "no account" answer as the title page.
/// </summary>
public abstract class RequestsBase(BaseSessionBridge bridge, ReadRequestsV1 read, ReadLiveV1 live, TextCatalog catalog) : Page
{
    private RequestList _list = null!;
    private TextSet _texts = TextSet.Empty;

    protected async ValueTask LoadKind(PageContext c, LibraryKind? kind)
    {
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        if (await RequestList.Of(c, kind, await MediaSizes.OfAsync(c)).ReadAsync(c, bridge, read, live, _texts) is { } list) _list = list;
    }

    public override void Define(PageBody page)
    {
        MediaPages.Head(page, "requests.title", RequestsPage.Path, _list.Kind, _texts, k => RequestList.Address(k, _list.List, _list.Sort));
        // one choice for tab and state, so nothing says the same twice; the order beside it
        page.Add(new Tabs("requests.tabs", [.. RequestList.Lists.Select(list => new NavLink(RequestList.Address(_list.Kind, list, _list.Sort), "requests.tab." + list, _list.List == list))]));
        // a menu as the sort key of the media lists; base's filter bar would add a search key to a phone's bar, and requests have no search
        page.Add(new Menu("requests.sort." + RequestList.SortName(_list.Sort), [MenuItem.Heading("requests.sort"),
            .. RequestList.Sorts.Select(x => MenuItem.Link("requests.sort." + RequestList.SortName(x.Sort), RequestList.Address(_list.Kind, _list.List, x.Sort), current: x.Sort == _list.Sort))])
        { IconName = Ic.Sort, ShowLabel = true, Kind = ButtonKind.Neutral, AlignStart = true });
        if (_list.Items.Count == 0) { page.Add(new EmptyState(Ic.Inbox, "requests.empty", "requests.empty_text", LibraryKind.PlaceOf(DiscoverQuery.Route, _list.Kind), "requests.discover", Ic.Search)); return; }
        // the list follows the person's own requests: how far a download is and what state a request is in change without a reload
        page.Add(new LiveRegion(RequestList.Region, _list.PartAddress(), RequestList.Stream, _list.View(_texts)) { Waiting = true });
    }
}

// the account, one read per filter (Open is two: waiting for approval, and being fetched, each read whole) and how far those under way are
[Budget(Calls = 7, Trips = 18, Kb = 150)]
[Page(Path, Permissions.Session)]
public sealed class RequestsPage(BaseSessionBridge bridge, ReadRequestsV1 read, ReadLiveV1 live, TextCatalog catalog) : RequestsBase(bridge, read, live, catalog)
{
    public const string Path = "/requests";

    public override ValueTask Load(PageContext c) => LoadKind(c, null);
}

[Budget(Calls = 7, Trips = 18, Kb = 150)]
[Page(RequestsPage.Path + "/{kind}", Permissions.Session)]
public sealed class RequestsKindPage(BaseSessionBridge bridge, ReadRequestsV1 read, ReadLiveV1 live, TextCatalog catalog) : RequestsBase(bridge, read, live, catalog)
{
    public override ValueTask Load(PageContext c)
    {
        if (LibraryKind.TryRead(c.Route("kind"), out var kind)) return LoadKind(c, kind);
        c.Fail(Error.NotFound("requests_kind_not_found", "No such kind."));
        return ValueTask.CompletedTask;
    }
}

/// <summary>The next requests for base's Pager: one list with the rows and, while more may come, the next pager.</summary>
[Budget(Calls = 4, Trips = 12, Kb = 100)]
[Part(Route, Permissions.Session)]
public sealed class RequestsRows(BaseSessionBridge bridge, ReadRequestsV1 read, ReadLiveV1 live, TextCatalog catalog) : Part
{
    public const string Route = "/requests-rows";

    private RequestList _list = null!;
    private TextSet _texts = TextSet.Empty;

    public override async ValueTask Load(PageContext c)
    {
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        if (await RequestList.Of(c, LibraryKind.All.FirstOrDefault(k => k.Key == c.Query("kind")), MediaView.SizeOf(c)).ReadAsync(c, bridge, read, live, _texts) is { } list) _list = list;
    }

    public override IComponent Define() => new El(Tag.Ul, [.. _list.Rows(_texts).Select(x => (IComponent)new El(Tag.Li, x)), _list.Next()]).Class("media-items");
}

/// <summary>The list of the requests page again, for its live region: the same markup the page wrote.</summary>
[Budget(Calls = 7, Trips = 18, Kb = 150)]
[Part(Route, Permissions.Session)]
public sealed class RequestsLive(BaseSessionBridge bridge, ReadRequestsV1 read, ReadLiveV1 live, TextCatalog catalog) : Part
{
    public const string Route = "/requests-live";

    private RequestList _list = null!;
    private TextSet _texts = TextSet.Empty;

    public override async ValueTask Load(PageContext c)
    {
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        if (await RequestList.Of(c, LibraryKind.All.FirstOrDefault(k => k.Key == c.Query("kind")), await MediaSizes.OfAsync(c)).ReadAsync(c, bridge, read, live, _texts) is { } list) _list = list;
    }

    public override IComponent Define() => _list.Items.Count == 0 ? new El(Tag.Div) : _list.View(_texts);
}
