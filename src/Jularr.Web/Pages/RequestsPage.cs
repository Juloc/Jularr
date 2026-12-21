using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Request.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// "My requests" (stage 2, read-only): the requests of the signed-in person, as tabs Open / Available / All (<c>?list=</c>) and one row per request: the cover (this host's own address only, else the first letter), the title, "kind · asked ... ago" and a tag with its state.
/// Every signed-in role may open it (<see cref="Permissions.Session"/>); the backend checks <c>profile.requests.read</c> itself for the mapped account, and a person with no mapped Jularr account gets the same "no account" answer as the work page.
/// The title leads to the work page only for a person that page allows (the base administrator). There is no progress figure in a request's data, so no meter. Data: <see cref="ReadRequestsV1"/> inside <see cref="BaseSessionBridge"/>.
/// </summary>
// the account, and one read per filter (Open is two: waiting for approval, and being fetched)
[Budget(Calls = 3, Trips = 8)]
[Page(Path, Permissions.Session)]
public sealed class RequestsPage(BaseSessionBridge bridge, ReadRequestsV1 read) : Page
{
    public const string Path = "/requests";
    public const int PageSize = 25;

    private string _list = "open";
    private int _number = 1;
    private bool _more, _canOpen;
    private IReadOnlyList<RequestDetailsV1> _items = [];

    /// <summary>The list a <c>?list=</c> value names: "open", "done" or "all"; anything else is "open".</summary>
    public static string ListOf(string? value) => value is "done" or "all" ? value : "open";

    /// <summary>The filters of the service a list reads: Open is waiting for approval plus being fetched, Available is what is there, All is everything.</summary>
    public static RequestListFilterType[] Filters(string? list) => ListOf(list) switch
    {
        "done" => [RequestListFilterType.Available],
        "all" => [RequestListFilterType.All],
        _ => [RequestListFilterType.Awaiting, RequestListFilterType.Active],
    };

    public override async ValueTask Load(PageContext c)
    {
        _list = ListOf(c.Query("list"));
        var number = c.QueryInt("page") ?? 1;
        _number = number is >= 1 and <= 10000 ? number : 1;
        _canOpen = c.Allows(WorkPage.Permission);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        // each filter is paged on its own, so a request shows on exactly one page; the rows of one page are put in order of their date
        var rows = new List<RequestDetailsV1>();
        try
        {
            foreach (var filter in Filters(_list))
            {
                var result = await read.ExecuteAsync<Jularr.Backend.Data.PageResult<RequestDetailsV1>>(new ReadRequestsParametersV1(_number, PageSize, filter), c.Ct);
                rows.AddRange(result.Items);
                _more |= result.Items.Count == PageSize;
            }
        }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); return; }
        _items = [.. rows.OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id)];
    }

    public override void Define(PageBody page)
    {
        page.Title("requests.title");
        page.Place(Path);
        page.Add(new Tabs("requests.tabs",
            new NavLink(Path + "?list=open", "requests.tab.open", _list == "open"),
            new NavLink(Path + "?list=done", "requests.tab.done", _list == "done"),
            new NavLink(Path + "?list=all", "requests.tab.all", _list == "all")));
        if (_items.Count == 0) { page.Add(new EmptyState(Ic.Inbox, "requests.empty", "requests.empty_text", "/discover", "requests.discover", Ic.Search)); return; }
        page.Add(new RowList(_items.Select(Row)));
        page.Add(new Pager(_more ? Path + "?list=" + _list + "&page=" + (_number + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : null));
    }

    private IComponent Row(RequestDetailsV1 request)
    {
        // a cover is shown only from this host's own address (the page's images are 'self' only)
        var cover = new Avatar(request.CanonicalTitle) { Square = true, Image = request.PosterUrl is { } url && url.StartsWith("/api/v1/covers/", StringComparison.Ordinal) ? url : null };
        var line = new Compose((ref Html h) =>
        {
            h.T(WorkPage.KindKey(request.MediaTypeId)); h.Text(" · "); h.T("requests.asked"); h.Text(" ");
            h.Ago(new DateTimeOffset(DateTime.SpecifyKind(request.CreatedAt, DateTimeKind.Utc)));
        });
        return new ListRow(cover, new Text(request.CanonicalTitle), line, Status(request.AcquisitionRequestStatusTypeId))
        {
            Href = _canOpen ? WorkPage.Path + request.WorkId.ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
        };
    }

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
