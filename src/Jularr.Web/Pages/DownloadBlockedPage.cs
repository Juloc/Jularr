using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.Wanted.V1;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Service.Admin.Activity.V1;
using Jularr.Backend.Service.Admin.Wanted.V1;
using Jularr.Backend.Service.Core;
using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>
/// The Blockiert tab: the releases that are not taken again (blocked by hand, or by a fault that blocks like it) in one explorer table, newest first, endless (the next rows by a link with the page number). Per row the icon "Freigeben" lifts the block, ticked rows
/// are freed together. The same services as the old Activity page (<see cref="ReadBlockedReleasesV1"/>, <see cref="MarkWantedReleaseV1"/>), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
[Page(DownloadViews.Blocked, DownloadsPage.Permission, MaxBody = 16384)]
public sealed class DownloadBlockedPage(BaseSessionBridge bridge, ReadBlockedReleasesV1 read, MarkWantedReleaseV1 mark) : Page
{
    private IReadOnlyList<BlockedReleaseV1> _items = [];
    private int _number = 1;
    private string _here = DownloadViews.Blocked;

    // A release is named by its target and its own id ("12-345"): the value of a row's check box and of its icon.
    private static string KeyOf(BlockedReleaseV1 item) => Number(item.WantedItemId) + "-" + Number(item.Id);

    private static string Address(int page) => page > 1 ? DownloadViews.Blocked + "?page=" + page.ToString(System.Globalization.CultureInfo.InvariantCulture) : DownloadViews.Blocked;

    public override async ValueTask Load(PageContext c)
    {
        _number = int.TryParse(c.Query("page"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 100000 ? n : 1;
        _here = c.Here;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _items = (await read.ExecuteAsync<PageResult<BlockedReleaseV1>>(new ReadBlockedReleasesParametersV1(_number, PageSize), c.Ct)).Items;
    }

    // The icon of a row and the selection post here: the field "do" is "unblock", the ids are "target-release" pairs (PRG back to the list the person was on).
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (form.Get("do") != "unblock") return PageResult.Fail(Error.Invalid("invalid", "Unknown action."));
        var pairs = form.GetAll("id").Append(c.Query("id") ?? "").Select(Pair).Where(x => x is not null).Select(x => x!.Value).Distinct().Take(200).ToArray();
        if (pairs.Length == 0) return PageResult.Fail(Error.Invalid("invalid", "No release chosen."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        foreach (var (wanted, release) in pairs)
            await mark.ExecuteAsync<UpdateResult>(new WantedReleaseParametersV1(wanted, release), new MarkWantedReleaseDataV1(AcquisitionReleaseStatusType.Allowed), c.Ct);
        return PageResult.Redirect(Back(form.Get("next"), DownloadViews.Blocked), "downloads.hint.done");
    }

    private static (long Wanted, long Release)? Pair(string text)
    {
        var parts = text.Split('-');
        return parts.Length == 2 && long.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var w) && w > 0
            && long.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var r) && r > 0 ? (w, r) : null;
    }

    public override void Define(PageBody page)
    {
        page.Title("downloads.title");
        page.Add(Tabs(DownloadViews.Blocked));

        var here = _here;
        var selection = new TableSelection<BlockedReleaseV1>(DownloadViews.Blocked, "id", static (ref Html h, BlockedReleaseV1 r) => h.Set(Attr.Value, KeyOf(r)),
            new BulkAction("blocked.unblock", "unblock", Ic.Check));
        Column<BlockedReleaseV1>[] columns =
        [
            new("blocked.col.release", static (ref Html h, BlockedReleaseV1 r) => h.Text(r.Title)),
            new("blocked.col.work", static (ref Html h, BlockedReleaseV1 r) =>
            {
                if (r.WorkTitle is not { Length: > 0 } title) { h.Text("–"); return; }
                if (r.WorkId is { } id) { h.Open(Tag.A); h.Set(Attr.Href, "/Admin/Works/" + Number(id)); h.Text(title); h.Close(Tag.A); }
                else h.Text(title);
            }) { From = ColumnFrom.M },
            new("blocked.col.reason", static (ref Html h, BlockedReleaseV1 r) =>
            {
                if (r.ReasonKey is { Length: > 0 } key && h.Texts.Has("downloads.reason." + key)) h.T("downloads.reason." + key); else h.T("blocked.by_hand");
            }) { From = ColumnFrom.L },
            new("blocked.col.at", static (ref Html h, BlockedReleaseV1 r) => h.Ago(new DateTimeOffset(DateTime.SpecifyKind(r.BlockedAt, DateTimeKind.Utc)))) { Width = ColumnWidth.Medium, From = ColumnFrom.M },
        ];
        var table = new Table<BlockedReleaseV1>(_items, columns, "blocked.empty")
        {
            Explorer = true, Key = "downloads-blocked", Selection = selection, ShowActionsOnPhone = true,
            Foot = new Pager(_items.Count == PageSize ? Address(_number + 1) : null),
            Empty = new EmptyState(Ic.Check, "blocked.empty", "blocked.empty_text"),
            Actions = (ref Html h, BlockedReleaseV1 r) => RowAction.Post(ref h, DownloadViews.Blocked + "?id=", KeyOf(r), "", "blocked.unblock", Ic.Check, RowKind.Quiet, "do", "unblock", here),
        };
        // no main action of its own: the ticked rows are freed from the selection bar; the old page stays reachable from the "⋮"
        page.Add(new ActionBar(null, null, new LinkButton(DownloadsPage.OldPage, "downloads.old_page", ButtonKind.Quiet)) { Pill = true, SelectionForm = selection.FormId, SelectionActions = selection.PillActions() });
        page.Add(table);
    }
}
