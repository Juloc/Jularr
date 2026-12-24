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
/// The Downloads tab: every open download as a card (<see cref="DownloadCards"/>), also what is being checked, unpacked or sorted in, endless (the next by a link with the cursor <c>after</c>, LIST-01). Chips filter by what the downloads do
/// (<c>?phase=</c>), the bar by search, client and category. Chosen cards are paused, resumed, put first, retried or removed together. The same services as the old queue, called as the account the base admin maps to
/// (<see cref="BaseSessionBridge"/>); a removal asks first (<see cref="DownloadRemovePage"/>).
/// </summary>
[Page(DownloadViews.Queue, DownloadsPage.Permission, MaxBody = 8192)]
public sealed class DownloadQueuePage(BaseSessionBridge bridge, ReadDownloadClientsV1 readClients, ReadActivityV1 readActivity, ApplyActivityDownloadsV1 apply,
    PauseActivityQueueV1 pauseQueue, PauseActivityDownloadV1 pause) : Page
{
    /// <summary>The manual import of a folder (a long dialog flow of the old queue: read the folder, fix each file, import) stays on the old page for now.</summary>
    private const string ImportFolderPage = "/Admin/Queue?import=true";

    private IReadOnlyList<DownloadClientV1> _clients = [];
    private Listing _list = new([], null);
    private string? _client;
    private MediaType? _category;
    private string _q = "", _here = DownloadViews.Queue;
    private int _phase;

    private static readonly string[] Phases = ["all", "loading", "processing", "waiting", "attention"];

    private string At(int phase, long after = 0)
    {
        var address = Address(DownloadViews.Queue, _client, _category, _q, null, after);
        return phase == 0 ? address : address + (address.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "phase=" + Phases[phase];
    }

    public override async ValueTask Load(PageContext c)
    {
        _q = (c.Query("q") ?? "").Trim();
        if (_q.Length > 100) _q = _q[..100];
        _category = CategoryOf(c.Query("category"));
        _here = c.Here;
        _phase = Math.Max(0, Array.IndexOf(Phases, c.Query("phase")));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _clients = [.. await readClients.ExecuteAsync<BaseDataList<DownloadClientV1>>(new ReadDownloadClientsParametersV1(), c.Ct)];
        var chosen = _clients.FirstOrDefault(x => string.Equals(ClientKey(x), c.Query("client"), StringComparison.OrdinalIgnoreCase));
        _client = chosen is null ? null : ClientKey(chosen);
        var cursor = long.TryParse(c.Query("after"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var after) ? after : 0;
        _list = await ReadAsync(readActivity, ActivityFilterType.All, chosen, _category, _q, null, cursor, next => At(_phase, next), c.Ct, openPhase: _phase);
    }

    // The row buttons, the selection and the two "all" buttons post here: the field "do" says which (PRG back to the list the person was on).
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var action = form.Get("do");
        // the bulk form posts to the address of the list, so its filters travel with it
        var back = Back(form.Get("next") is { Length: > 0 } sent ? sent : c.Here, DownloadViews.Queue);
        if (action is not ("pause" or "resume" or "top" or "remove" or "retry_import" or "queue_pause" or "queue_resume")) return PageResult.Fail(Error.Invalid("invalid", "Unknown action."));
        var ids = Ids(c, form);
        if (action is "pause" or "resume" or "top" or "remove" or "retry_import" && ids.Length == 0) return PageResult.Fail(Error.Invalid("invalid", "No download chosen."));
        if (action == "remove") return PageResult.Redirect(DownloadRemovePage.Address(ids, back));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));

        switch (action)
        {
            case "pause" or "resume" or "top" or "retry_import":
                // retry_import is the bulk "Retry" of the service: it reads a waiting import again, as the old queue's button did
                var type = action switch { "pause" => DownloadBulkActionType.Pause, "resume" => DownloadBulkActionType.Resume, "retry_import" => DownloadBulkActionType.Retry, _ => DownloadBulkActionType.MoveToTop };
                if (ids.Length == 1 && type is DownloadBulkActionType.Pause or DownloadBulkActionType.Resume)
                    await pause.ExecuteAsync<UpdateResult>(new ActivityOperationParametersV1(ids[0]), new PauseActivityDownloadDataV1(action == "pause"), c.Ct);
                else
                    await apply.ExecuteAsync<UpdateResult>(new ApplyActivityDownloadsParametersV1(), new ApplyActivityDownloadsDataV1(ids, type), c.Ct);
                break;
            default:
                await PauseAllAsync(readClients, pauseQueue, form.Get("client"), action == "queue_pause", c.Ct);
                break;
        }
        return PageResult.Redirect(back, "downloads.hint.done");
    }

    public override void Define(PageBody page)
    {
        DownloadViews.Head(page, DownloadViews.Queue);
        if (_clients.Count == 0) { page.Add(new EmptyState(Ic.Inbox, "downloads.no_clients", "downloads.no_clients_text")); return; }

        var chips = Phases.Select((name, index) => new Chip(At(index), "downloads.phase." + name, index == _phase)).ToArray();
        page.Add(new Chips("downloads.phase.label", chips) { Wrap = true });
        page.Add(Bar(DownloadViews.Queue, "downloads.queue.bar", _clients, _client, _category, _q, null));

        // pause all and resume all: two small forms of the page; the first button is the one main action, the rest stands in the "⋮" (UI-30)
        BulkAction[] bulk = [new("downloads.pause", "pause", Ic.Pause), new("downloads.resume", "resume", DownloadViews.PlayIcon), new("downloads.top", "top", Ic.Sort), new("downloads.retry_import", "retry_import", Ic.Refresh),
            new("downloads.remove", "remove", Ic.Trash, ButtonKind.QuietDanger)];
        IComponent[] Keys() => [.. bulk.Select(a => new Button(a.LabelKey, a.Kind) { IconName = a.Icon, FormId = DownloadCards.SelectionForm, Name = "do", Value = a.Value })];
        page.Add(new ActionBar(null, null, new Button("downloads.pause_all", ButtonKind.Primary) { FormId = "queue-pause", IconName = Ic.Pause },
            new Button("downloads.resume_all", ButtonKind.Quiet) { FormId = "queue-resume", IconName = DownloadViews.PlayIcon },
            new LinkButton(ImportFolderPage, "downloads.import_folder", ButtonKind.Quiet),
            new LinkButton(DownloadsPage.OldPage, "downloads.old_page", ButtonKind.Quiet)) { Pill = true, SelectionForm = DownloadCards.SelectionForm, SelectionActions = Keys() });
        if (_list.Items.Count == 0) page.Add(new EmptyState(Ic.Inbox, "downloads.empty", "downloads.empty_text"));
        else
        {
            page.Add(DownloadCards.List(_list.Items, _clients, _here, choose: true));
            page.Add(new Pager(_list.Next));
            // without script these buttons act on the chosen cards; with script the bar of the page holds copies of them and the stylesheet hides this row
            page.Add(new Form(At(_phase), new El(Tag.Div, Keys()).Class("bulk-actions")) { Id = DownloadCards.SelectionForm, Layout = "" });
        }
        foreach (var form in PauseForms(DownloadViews.Queue, _client)) page.Add(form);   // last: an empty form in the stack would add a gap above the cards
    }
}
