using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Service.Admin.Activity.V1;
using Jularr.Backend.Service.Core;
using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>
/// The Verlauf tab: every finished, failed or importing download, endless like <see cref="DownloadQueuePage"/>. The chips filter the status (failed, importing, done); a failed download can be tried again, any entry can be taken out of the history.
/// The same services as the old page, called as the mapped account (<see cref="BaseSessionBridge"/>).
/// </summary>
[Page(DownloadViews.History, DownloadsPage.Permission, MaxBody = 4096)]
public sealed class DownloadHistoryPage(BaseSessionBridge bridge, ReadDownloadClientsV1 readClients, ReadActivityV1 readActivity, RetryActivityV1 retry, RetryActivityImportV1 retryImport,
    DeleteActivityHistoryV1 delete) : Page
{
    private const string Failed = "failed", Importing = "importing", Done = "done";

    private IReadOnlyList<DownloadClientV1> _clients = [];
    private Listing _list = new([], null);
    private string? _client, _status;
    private MediaType? _category;
    private string _q = "", _here = DownloadViews.History;

    public override async ValueTask Load(PageContext c)
    {
        _q = (c.Query("q") ?? "").Trim();
        if (_q.Length > 100) _q = _q[..100];
        _category = CategoryOf(c.Query("category"));
        _status = c.Query("status") is { } named && named is Failed or Importing or Done ? named : null;
        _here = c.Here;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _clients = [.. await readClients.ExecuteAsync<BaseDataList<DownloadClientV1>>(new ReadDownloadClientsParametersV1(), c.Ct)];
        var chosen = _clients.FirstOrDefault(x => string.Equals(ClientKey(x), c.Query("client"), StringComparison.OrdinalIgnoreCase));
        _client = chosen is null ? null : ClientKey(chosen);
        int? status = _status switch { Failed => ActivityHistoryStatus.Failed, Importing => ActivityHistoryStatus.Importing, Done => ActivityHistoryStatus.Done, _ => null };
        _list = await ReadAsync(readActivity, ActivityFilterType.History, chosen, _category, _q, status, long.TryParse(c.Query("after"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var after) ? after : 0,
            next => Address(DownloadViews.History, _client, _category, _q, _status, next), c.Ct);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var action = form.Get("do");
        var ids = Ids(c, form);
        if (action is not ("retry" or "retry_import" or "remove") || ids.Length != 1) return PageResult.Fail(Error.Invalid("invalid", "Unknown action."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        switch (action)
        {
            case "retry": await retry.ExecuteAsync<UpdateResult>(new ActivityOperationParametersV1(ids[0]), default, c.Ct); break;
            case "retry_import": await retryImport.ExecuteAsync<UpdateResult>(new ActivityOperationParametersV1(ids[0]), default, c.Ct); break;
            default: await delete.ExecuteAsync<UpdateResult>(new ApplyActivityDownloadsParametersV1(), new DeleteActivityHistoryDataV1([ids[0]]), c.Ct); break;
        }
        return PageResult.Redirect(Back(form.Get("next"), DownloadViews.History), "downloads.hint.done");
    }

    public override void Define(PageBody page)
    {
        page.Title("downloads.title");
        page.Add(Tabs(DownloadViews.History));
        if (_clients.Count == 0) { page.Add(new EmptyState(Ic.Inbox, "downloads.no_clients", "downloads.no_clients_text")); return; }

        var clients = _clients;
        var here = _here;
        Column<ActivityItemV1>[] columns =
        [
            new("downloads.col.name", static (ref Html h, ActivityItemV1 r) => h.Text(TitleOf(r))),
            new("downloads.col.client", (ref Html h, ActivityItemV1 r) => ClientCell(ref h, r, clients)) { Width = ColumnWidth.Medium },
            new("downloads.col.state", static (ref Html h, ActivityItemV1 r) => StateTagOf(ref h, r)) { State = true },
            new("downloads.col.size", static (ref Html h, ActivityItemV1 r) => h.Text(r.SizeBytes is { } size ? Fmt.Bytes(ref h, size) : "–")) { Width = ColumnWidth.Narrow, End = true, From = ColumnFrom.M },
            new("downloads.col.finished", static (ref Html h, ActivityItemV1 r) =>
            {
                if (r.FinishedAt is { } at) h.Ago(new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc))); else h.Text("–");
            }) { Width = ColumnWidth.Medium, From = ColumnFrom.M },
        ];
        var table = new Table<ActivityItemV1>(_list.Items, columns, "downloads.history_empty")
        {
            Explorer = true, Key = "downloads-history", Head = Bar(DownloadViews.History, "downloads.history.bar", _clients, _client, _category, _q, _status, withStatus: true), KeepHeadWhenEmpty = true,
            ShowActionsOnPhone = true, Foot = new Pager(_list.Next),
            Empty = new EmptyState(Ic.Inbox, "downloads.history_empty", "downloads.history_empty_text"),
            Actions = (ref Html h, ActivityItemV1 r) => RowActions(ref h, r, here),
        };
        // the old page stays reachable from the "⋮"; this tab has no main action of its own
        page.Add(new ActionBar(null, null, new LinkButton(DownloadsPage.OldPage, "downloads.old_page", ButtonKind.Quiet)));
        page.Add(table);
    }

    // Retry stands in the first column of icons and only a failed download (or one whose import can be tried again) has it; remove is in the second (UI-19).
    private static void RowActions(ref Html h, ActivityItemV1 item, string here)
    {
        var id = Number(item.Id);
        if (item.CanRetry) RowAction.Post(ref h, DownloadViews.History + "?id=", id, "", "downloads.retry", Ic.Refresh, RowKind.Quiet, "do", "retry", here);
        else if (item.CanRetryImport) RowAction.Post(ref h, DownloadViews.History + "?id=", id, "", "downloads.retry", Ic.Refresh, RowKind.Quiet, "do", "retry_import", here);
        else RowAction.Gap(ref h);
        RowAction.Post(ref h, DownloadViews.History + "?id=", id, "", "downloads.remove_history", Ic.Trash, RowKind.Danger, "do", "remove", here);
    }
}
