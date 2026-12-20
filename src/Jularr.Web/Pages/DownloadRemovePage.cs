using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Service.Admin.Activity.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>The question before a download is taken out (DIALOG-01): its partial files go with it, and the release may also be blocked so it is not picked again (the choices of the old page). Called as the mapped account like <see cref="DownloadsPage"/>.</summary>
[Page("/downloads/remove/{id}", DownloadsPage.Permission, MaxBody = 4096)]
public sealed class DownloadRemovePage(BaseSessionBridge bridge, RemoveActivityDownloadV1 remove, ApplyActivityDownloadsV1 apply) : Page
{
    private static readonly CheckRow[] Choices = [new("1", "downloads.remove.block")];

    internal static string Address(long id, string? client, int page)
    {
        var query = string.Join('&', new[] { client is null ? null : "client=" + Uri.EscapeDataString(client), page > 1 ? "page=" + page : null }.OfType<string>());
        return "/downloads/remove/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture) + (query.Length == 0 ? "" : "?" + query);
    }

    /// <summary>The names of the lists a question may send back to: the queue tab (a person can also come from the overview, which has none).</summary>
    public const string QueueList = "queue";

    /// <summary>The question for several downloads (a selection of the queue): the first in the address, the others in <c>more</c>; afterwards back to the list named by <paramref name="to"/>.</summary>
    internal static string Address(IReadOnlyList<long> ids, string to) =>
        "/downloads/remove/" + ids[0].ToString(System.Globalization.CultureInfo.InvariantCulture) + "?to=" + to
        + (ids.Count > 1 ? "&more=" + string.Join(',', ids.Skip(1).Select(x => x.ToString(System.Globalization.CultureInfo.InvariantCulture))) : "");

    private static string ListOf(string? to) => to == QueueList ? DownloadViews.Queue : DownloadsPage.Address(null, 1);

    private static long[] More(string? more) =>
        [.. (more ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Take(500).Select(x => long.TryParse(x, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0).Where(n => n > 0)];

    private long _id;
    private string? _client, _to, _more;
    private int _page = 1;

    public override ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("id"), out _id) || _id <= 0) c.Fail(Error.NotFound("download_not_found", "No such download."));
        _client = c.Query("client") is { Length: > 0 } client ? client : null;
        _to = c.Query("to") == QueueList ? QueueList : null;
        _more = string.Join(',', More(c.Query("more")).Select(x => x.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        _page = Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000);
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), out var id) || id <= 0) return PageResult.Fail(Error.NotFound("download_not_found", "No such download."));
        var client = form.Get("client") is { Length: > 0 } named ? named : null;
        var page = int.TryParse(form.Get("page"), out var n) ? Math.Clamp(n, 1, 1000) : 1;
        if (!CheckList.TryRead(form, "block", Choices, out var ticked)) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        var to = form.Get("to") == QueueList ? QueueList : null;
        var more = More(form.Get("more"));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var blocks = ticked.Count > 0;
        if (more.Length == 0) await remove.ExecuteAsync<UpdateResult>(new ActivityOperationParametersV1(id), new RemoveActivityDownloadDataV1(blocks), c.Ct);
        else await apply.ExecuteAsync<UpdateResult>(new ApplyActivityDownloadsParametersV1(), new ApplyActivityDownloadsDataV1([id, .. more], blocks ? DownloadBulkActionType.RemoveAndBlock : DownloadBulkActionType.Remove), c.Ct);
        return PageResult.Redirect(to is null ? DownloadsPage.Address(client, page) : ListOf(to), "downloads.hint.done");
    }

    public override void Define(PageBody page) =>
        page.Title("downloads.remove").AddDialog(new ConfirmDialog("downloads.remove", [new Muted("downloads.remove.text")], "downloads.remove",
            "/downloads/remove/" + _id.ToString(System.Globalization.CultureInfo.InvariantCulture), _to is null ? DownloadsPage.Address(_client, _page) : ListOf(_to), icon: Ic.Trash, problem: Form.Problem)
        {
            Fields = [new CheckList("block", "downloads.remove.choice", Form, Choices), new HiddenField("client", _client ?? ""), new HiddenField("page", _page.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                new HiddenField("to", _to ?? ""), new HiddenField("more", _more ?? "")]
        });
}
