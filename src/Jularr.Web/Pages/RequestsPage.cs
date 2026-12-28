using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Request.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The requests of the signed-in person as a list asks for them: the medium (<c>/requests/{kind}</c>), the list (<c>?list=</c>, see <see cref="ListOf"/>) and the page (<c>?page=</c>), read with <see cref="ReadRequestsV1"/> inside <see cref="BaseSessionBridge"/>.
/// </summary>
public sealed record RequestList(LibraryKind? Kind, string List, int Number, int Size)
{
    public const string ListId = "requests-list";
    public const int PageSize = 25;

    public IReadOnlyList<RequestDetailsV1> Items { get; private init; } = [];
    private bool More { get; init; }

    public static RequestList Of(PageContext c, LibraryKind? kind, int size)
    {
        var number = c.QueryInt("page") ?? 1;
        return new(kind, ListOf(c.Query("list")), number is >= 1 and <= 4000 ? number : 1, size);     // 4000 pages: the service refuses an offset above 100000
    }

    /// <summary>The list a <c>?list=</c> value names: "open", "done" or "all"; anything else is "open".</summary>
    public static string ListOf(string? value) => value is "done" or "all" ? value : "open";

    /// <summary>The filters of the service a list reads: Open is waiting for approval plus being fetched, Available is what is there, All is everything.</summary>
    public static RequestListFilterType[] Filters(string? list) => ListOf(list) switch
    {
        "done" => [RequestListFilterType.Available],
        "all" => [RequestListFilterType.All],
        _ => [RequestListFilterType.Awaiting, RequestListFilterType.Active],
    };

    /// <summary>The page's address for a medium and a list.</summary>
    public static string Address(LibraryKind? kind, string list) => RequestsPage.Path + (kind is null ? "" : "/" + kind.Key) + (list == "open" ? "" : "?list=" + list);

    /// <summary>The same list with its requests; null after <see cref="PageContext.Fail"/>.</summary>
    public async Task<RequestList?> ReadAsync(PageContext c, BaseSessionBridge bridge, ReadRequestsV1 read)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return null; }
        // each filter is paged on its own, so a request shows on exactly one page; the rows of one page are put in order of their date
        var rows = new List<RequestDetailsV1>();
        var more = false;
        var (types, subtypes) = MediaPages.Filter(Kind);
        try
        {
            foreach (var filter in Filters(List))
            {
                var result = await read.ExecuteAsync<Jularr.Backend.Data.PageResult<RequestDetailsV1>>(new ReadRequestsParametersV1(Number, PageSize, filter, mediaTypeIds: types, mediaSubtypeIds: subtypes), c.Ct);
                rows.AddRange(result.Items);
                more |= result.Items.Count == PageSize;
            }
        }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); return null; }
        return this with { Items = [.. rows.OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id)], More = more };
    }

    /// <summary>The next requests: the page's own address without script, the part that adds them in place with it.</summary>
    public Pager Next()
    {
        var next = "page=" + (Number + 1).ToString(CultureInfo.InvariantCulture);
        var here = Address(Kind, List);
        return new Pager(More ? here + (here.Contains('?', StringComparison.Ordinal) ? "&" : "?") + next : null)
        {
            Part = More ? RequestsRows.Route + "?" + (Kind is null ? "" : "kind=" + Kind.Key + "&") + "list=" + List + "&" + next : null, Into = ListId,
        };
    }

    public MediaItem[] Rows(TextSet texts) => [.. Items.Select(x => new MediaItem(x.CanonicalTitle, MediaCards.DetailsHref(x.WorkId))
    {
        Image = MediaCards.Image(x.PosterUrl, MediaCards.PosterWidth), Sources = MediaCards.Sources(x.PosterUrl, MediaCards.PosterWidth), Kind = MediaCards.KindWord(texts, x.MediaTypeId, x.MediaSubtypeId),
        KindIcon = MediaCards.KindIcon(x.MediaTypeId, x.MediaSubtypeId), KindAsIcon = Kind is null, State = Status(x.AcquisitionRequestStatusTypeId),
        Line = new Compose((ref Html h) => { if (MediaCards.AskedParts(texts, x.UnitKeys) is { } parts) { h.Text(parts); h.Text(" · "); } h.T("requests.asked"); h.Text(" "); h.Ago(new DateTimeOffset(DateTime.SpecifyKind(x.CreatedAt, DateTimeKind.Utc))); }),
    })];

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
/// "My requests", read-only: the requests of the signed-in person for every medium (<see cref="RequestsPage"/>) or one (<see cref="RequestsKindPage"/>, <c>/requests/{kind}</c>, the word of a <see cref="LibraryKind"/>; an unknown one is 404), as tabs Open / Available / All
/// and one row of media per request (the cover, the title, its kind, when it was asked for and its state) that leads to the title. The next ones are added in place (<see cref="RequestsRows"/>).
/// Every signed-in role may open it (<see cref="Permissions.Session"/>); the backend checks <c>profile.requests.read</c> itself for the mapped account, and a person with no mapped Jularr account gets the same "no account" answer as the title page.
/// </summary>
public abstract class RequestsBase(BaseSessionBridge bridge, ReadRequestsV1 read, TextCatalog catalog) : Page
{
    private RequestList _list = null!;
    private TextSet _texts = TextSet.Empty;

    protected async ValueTask LoadKind(PageContext c, LibraryKind? kind)
    {
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        if (await RequestList.Of(c, kind, await MediaSizes.OfAsync(c)).ReadAsync(c, bridge, read) is { } list) _list = list;
    }

    public override void Define(PageBody page)
    {
        MediaPages.Head(page, "requests.title", RequestsPage.Path, _list.Kind, _texts, k => RequestList.Address(k, _list.List));
        page.Add(new Capsule("requests.tabs", [.. new[] { "open", "done", "all" }.Select(list => new NavLink(RequestList.Address(_list.Kind, list), "requests.tab." + list, _list.List == list))]));
        if (_list.Items.Count == 0) { page.Add(new EmptyState(Ic.Inbox, "requests.empty", "requests.empty_text", LibraryKind.PlaceOf(DiscoverQuery.Route, _list.Kind), "requests.discover", Ic.Search)); return; }
        page.Add(new MediaItemList(_list.Rows(_texts)) { ListId = RequestList.ListId, Beside = true, Size = _list.Size, EagerFirst = MediaListQuery.FirstSeen }).Add(_list.Next());
    }
}

// the account, and one read per filter (Open is two: waiting for approval, and being fetched)
[Budget(Calls = 4, Trips = 9, Kb = 150)]
[Page(Path, Permissions.Session)]
public sealed class RequestsPage(BaseSessionBridge bridge, ReadRequestsV1 read, TextCatalog catalog) : RequestsBase(bridge, read, catalog)
{
    public const string Path = "/requests";

    public override ValueTask Load(PageContext c) => LoadKind(c, null);
}

[Budget(Calls = 4, Trips = 9, Kb = 150)]
[Page(RequestsPage.Path + "/{kind}", Permissions.Session)]
public sealed class RequestsKindPage(BaseSessionBridge bridge, ReadRequestsV1 read, TextCatalog catalog) : RequestsBase(bridge, read, catalog)
{
    public override ValueTask Load(PageContext c)
    {
        if (LibraryKind.TryRead(c.Route("kind"), out var kind)) return LoadKind(c, kind);
        c.Fail(Error.NotFound("requests_kind_not_found", "No such kind."));
        return ValueTask.CompletedTask;
    }
}

/// <summary>The next requests for base's Pager: one list with the rows and, while more may come, the next pager.</summary>
[Budget(Calls = 3, Trips = 8, Kb = 100)]
[Part(Route, Permissions.Session)]
public sealed class RequestsRows(BaseSessionBridge bridge, ReadRequestsV1 read, TextCatalog catalog) : Part
{
    public const string Route = "/requests-rows";

    private RequestList _list = null!;
    private TextSet _texts = TextSet.Empty;

    public override async ValueTask Load(PageContext c)
    {
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        if (await RequestList.Of(c, LibraryKind.All.FirstOrDefault(k => k.Key == c.Query("kind")), MediaView.SizeOf(c)).ReadAsync(c, bridge, read) is { } list) _list = list;
    }

    public override IComponent Define() => new El(Tag.Ul, [.. _list.Rows(_texts).Select(x => (IComponent)new El(Tag.Li, x)), _list.Next()]).Class("media-items");
}
