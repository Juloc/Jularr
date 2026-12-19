using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Service.Admin.Activity.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>The question before a download is taken out (DIALOG-01): its partial files go with it, and the release may also be blocked so it is not picked again (the choices of the old page). Called as the mapped account like <see cref="DownloadsPage"/>.</summary>
[Page("/downloads/remove/{id}", DownloadsPage.Permission, MaxBody = 4096)]
public sealed class DownloadRemovePage(BaseSessionBridge bridge, RemoveActivityDownloadV1 remove) : Page
{
    private static readonly CheckRow[] Choices = [new("1", "downloads.remove.block")];

    internal static string Address(long id, string? client, int page)
    {
        var query = string.Join('&', new[] { client is null ? null : "client=" + Uri.EscapeDataString(client), page > 1 ? "page=" + page : null }.OfType<string>());
        return "/downloads/remove/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture) + (query.Length == 0 ? "" : "?" + query);
    }

    private long _id;
    private string? _client;
    private int _page = 1;

    public override ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("id"), out _id) || _id <= 0) c.Fail(Error.NotFound("download_not_found", "No such download."));
        _client = c.Query("client") is { Length: > 0 } client ? client : null;
        _page = Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000);
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), out var id) || id <= 0) return PageResult.Fail(Error.NotFound("download_not_found", "No such download."));
        var client = form.Get("client") is { Length: > 0 } named ? named : null;
        var page = int.TryParse(form.Get("page"), out var n) ? Math.Clamp(n, 1, 1000) : 1;
        if (!CheckList.TryRead(form, "block", Choices, out var ticked)) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        await remove.ExecuteAsync<UpdateResult>(new ActivityOperationParametersV1(id), new RemoveActivityDownloadDataV1(ticked.Count > 0), c.Ct);
        return PageResult.Redirect(DownloadsPage.Address(client, page), "downloads.hint.done");
    }

    public override void Define(PageBody page) =>
        page.Title("downloads.remove").AddDialog(new ConfirmDialog("downloads.remove", [new Muted("downloads.remove.text")], "downloads.remove",
            "/downloads/remove/" + _id.ToString(System.Globalization.CultureInfo.InvariantCulture), DownloadsPage.Address(_client, _page), icon: Ic.Trash, problem: Form.Problem)
        {
            Fields = [new CheckList("block", "downloads.remove.choice", Form, Choices), new HiddenField("client", _client ?? ""), new HiddenField("page", _page.ToString(System.Globalization.CultureInfo.InvariantCulture))]
        });
}
