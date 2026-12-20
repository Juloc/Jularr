using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.Network.V1;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Service.Admin.Activity.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// The Downloads page (stage 2, first admin page): what is being downloaded, by which client, and over which network, so a download that should go through the VPN never hides that it does not.
/// Per download: pause or resume, put first, remove (after a question, <see cref="DownloadRemovePage"/>); for the queue: pause all, resume all (of the chosen client). Only what the download's client can do is offered. The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
[Page("/downloads", Permission)]
public sealed class DownloadsPage(BaseSessionBridge bridge, ReadDownloadClientsV1 readClients, ReadActivityV1 readActivity, ApplyActivityDownloadsV1 apply,
    PauseActivityQueueV1 pauseQueue, PauseActivityDownloadV1 pause) : Page
{
    /// <summary>Only the base administrator (no other role names it): the backend then checks its own right for the mapped account.</summary>
    public const string Permission = "downloads.read";

    public const string OldPage = "/Admin/Downloads";

    private const int PageSize = 25;

    private IReadOnlyList<DownloadClientV1> _clients = [];
    private IReadOnlyList<ActivityItemV1> _queue = [], _history = [];
    private string? _client;
    private int _pageNumber = 1;
    private bool _hasNext;

    public override async ValueTask Load(PageContext c)
    {
        _client = c.Query("client");
        _pageNumber = Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }

        _clients = [.. await readClients.ExecuteAsync<BaseDataList<DownloadClientV1>>(new ReadDownloadClientsParametersV1(), c.Ct)];
        var chosen = _clients.FirstOrDefault(client => string.Equals(ClientKey(client), _client, StringComparison.OrdinalIgnoreCase));
        _client = chosen is null ? null : ClientKey(chosen);
        var queue = await readActivity.ExecuteAsync<PageResult<ActivityItemV1>>(new ReadActivityParametersV1(ActivityFilterType.All, _pageNumber, PageSize, downloadsOnly: true,
            downloadClientKindId: chosen?.DownloadClientKindId, acquisitionConnectionId: chosen?.AcquisitionConnectionId), c.Ct);
        _queue = queue.Items;
        _hasNext = queue.Items.Count == PageSize;
        _history = (await readActivity.ExecuteAsync<PageResult<ActivityItemV1>>(new ReadActivityParametersV1(ActivityFilterType.History, 1, PageSize, downloadsOnly: true,
            downloadClientKindId: chosen?.DownloadClientKindId, acquisitionConnectionId: chosen?.AcquisitionConnectionId), c.Ct)).Items;
    }

    // ---- the actions: one post door, the field "do" says which (PRG back to the same filter and page) ----

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var client = form.Get("client");
        var page = int.TryParse(form.Get("page"), out var n) ? Math.Clamp(n, 1, 1000) : 1;
        var action = form.Get("do");
        var operation = long.TryParse(form.Get("id"), out var id) && id > 0 ? id : 0;
        if (action is not ("pause" or "resume" or "top" or "queue_pause" or "queue_resume") || (action is "pause" or "resume" or "top" && operation == 0))
            return PageResult.Fail(Error.Invalid("invalid", "Unknown action."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));

        switch (action)
        {
            case "pause" or "resume":
                await pause.ExecuteAsync<UpdateResult>(new ActivityOperationParametersV1(operation), new PauseActivityDownloadDataV1(action == "pause"), c.Ct);
                break;
            case "top":
                await apply.ExecuteAsync<UpdateResult>(new ApplyActivityDownloadsParametersV1(), new ApplyActivityDownloadsDataV1([operation], DownloadBulkActionType.MoveToTop), c.Ct);
                break;
            default:
                // the chosen client's part of the queue (a SABnzbd or qBittorrent by its connection), or all of it
                var picked = (await readClients.ExecuteAsync<BaseDataList<DownloadClientV1>>(new ReadDownloadClientsParametersV1(), c.Ct)).FirstOrDefault(x => string.Equals(ClientKey(x), client, StringComparison.OrdinalIgnoreCase));
                await pauseQueue.ExecuteAsync<UpdateResult>(new PauseActivityQueueParametersV1(picked?.DownloadClientKindId,
                    picked?.DownloadClientKindId is DownloadClientKind.Sabnzbd or DownloadClientKind.Qbittorrent ? picked.AcquisitionConnectionId : null), new PauseActivityDownloadDataV1(action == "queue_pause"), c.Ct);
                break;
        }
        return PageResult.Redirect(Address(client.Length == 0 ? null : client, page), "downloads.hint.done");
    }

    private static string ClientKey(DownloadClientV1 client) => ReadDownloadClientsV1.Key(client.DownloadClientKindId, client.AcquisitionConnectionId);

    public override void Define(PageBody page)
    {
        page.Title("downloads.title");
        page.Action(new LinkButton(OldPage, "downloads.old_page", ButtonKind.Quiet));
        page.Action(new LinkButton(VpnPage.Path, "downloads.vpn_settings", ButtonKind.Quiet));
        if (_clients.Count == 0) { page.Add(new EmptyState(Ic.Inbox, "downloads.no_clients", "downloads.no_clients_text")); return; }

        // pause all / resume all: two small forms of the page, their buttons stand in the page's bar (a button names its form by id)
        foreach (var (id, action) in new[] { ("queue-pause", "queue_pause"), ("queue-resume", "queue_resume") })
            page.Add(new Form("/downloads", new HiddenField("do", action), new HiddenField("client", _client ?? ""), new HiddenField("page", _pageNumber.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                { Id = id, Layout = "" });
        page.Action(new Button("downloads.pause_all", ButtonKind.Quiet) { FormId = "queue-pause", IconName = Ic.Pause });
        page.Action(new Button("downloads.resume_all", ButtonKind.Quiet) { FormId = "queue-resume", IconName = Ic.Right });

        page.Add(new Muted(new Compose((ref Html h) => Summary(ref h))));
        if (_clients.Any(NoTunnel))
            page.Add(new Notice(NoticeKind.Warn, new T("downloads.no_tunnel_warning")));
        if (_clients.Any(client => client.ExternalExit == ExternalExitCheck.SameAsHost))
            page.Add(new Notice(NoticeKind.Warn, new T("downloads.same_as_host_warning")));
        page.Add(new Compose((ref Html h) => ClientChips(ref h)));

        var rows = _queue.Select(item => (IComponent)new Compose((ref Html h) => QueueRow(ref h, item))).ToArray();
        page.Add(rows.Length == 0
            ? new EmptyState(Ic.Inbox, "downloads.empty", "downloads.empty_text")
            : new Card(null, new RowList(rows)) { Flush = true });
        page.Add(new Pager(_hasNext ? Address(_client, _pageNumber + 1) : null));

        var history = _history.Select(item => (IComponent)new Compose((ref Html h) => HistoryRow(ref h, item))).ToArray();
        page.Add(new FoldCard("downloads.history", history.Length == 0 ? new Muted("downloads.history_empty") : new RowList(history)));
    }

    internal static string Address(string? client, int page) =>
        "/downloads" + (client is null && page <= 1 ? "" : "?" + string.Join('&', new[] { client is null ? null : "client=" + Uri.EscapeDataString(client), page > 1 ? "page=" + page : null }.OfType<string>()));

    // ---- the status line: sums over the clients ----

    private void Summary(ref Html h)
    {
        var speed = _clients.Sum(client => client.BytesPerSecond);
        var remaining = _clients.Sum(client => client.RemainingBytes);
        h.T("downloads.summary", ("speed", Fmt.Rate(ref h, speed)), ("remaining", Fmt.Bytes(ref h, remaining)),
            ("eta", speed > 0 && remaining > 0 ? Fmt.Duration(ref h, TimeSpan.FromSeconds(remaining / speed)) : h.Plain("downloads.eta_none")));
    }

    // ---- the chips: all, then one per client with its count and its path ----

    private void ClientChips(ref Html h)
    {
        var chips = new List<Chip> { new(Address(null, 1), "downloads.all", _client is null, Count: _clients.Sum(client => client.QueueCount)) };
        foreach (var client in _clients)
        {
            var tone = client.ExternalExit == ExternalExitCheck.SameAsHost ? "danger" : NoTunnel(client) ? "warn" : null;
            chips.Add(new Chip(Address(ClientKey(client), 1), null, string.Equals(ClientKey(client), _client, StringComparison.OrdinalIgnoreCase), ClientName(ref h, client) + " · " + PathOf(ref h, client).Text,
                tone is null ? null : Ic.Alert, Count: client.QueueCount, Tone: tone));
        }
        new Chips("downloads.clients", [.. chips]) { Wrap = true }.Write(ref h);
    }

    /// <summary>A client that goes (wholly or in part) through the VPN but has no working tunnel.</summary>
    private static bool NoTunnel(DownloadClientV1 client) => client.NetworkPath is NetworkPathType.Vpn or NetworkPathType.Mixed && Tunnel(client) == TunnelState.None;

    // SABnzbd and qBittorrent go by their connection's name; Jularr's own Usenet, torrent and direct clients by their kind (their name would be one server's or source's).
    private static string ClientName(ref Html h, DownloadClientV1 client) => client.DownloadClientKindId switch
    {
        DownloadClientKind.Usenet => h.Plain("downloads.client.usenet"),
        DownloadClientKind.Torrent => h.Plain("downloads.client.torrent"),
        DownloadClientKind.Direct => h.Plain("downloads.client.direct"),
        _ => client.Name
    };

    private enum TunnelState { None, Connecting, Connected }

    private static TunnelState Tunnel(DownloadClientV1 client) => client.TunnelPhase switch
    {
        VpnTunnelPhase.Connected => TunnelState.Connected,
        VpnTunnelPhase.Connecting => TunnelState.Connecting,
        _ => TunnelState.None,
    };

    /// <summary>The words of a path and the badge kind that tones them.</summary>
    private readonly record struct PathMark(string Text, BadgeKind Kind);

    /// <summary>"VPN · NL", "VPN · connecting" or "no VPN tunnel": the tunnel a client that goes (wholly or in part) through the VPN uses.</summary>
    private static PathMark TunnelMark(ref Html h, DownloadClientV1 client) => Tunnel(client) switch
    {
        TunnelState.Connected => new(client.ExitCountryCode is { Length: > 0 } country ? h.Plain("downloads.path.vpn").Replace("{country}", country.ToUpperInvariant(), StringComparison.Ordinal) : h.Plain("downloads.path.vpn_plain"), BadgeKind.Ok),
        TunnelState.Connecting => new(h.Plain("downloads.path.connecting"), BadgeKind.Wait),
        _ => new(h.Plain("downloads.path.no_tunnel"), BadgeKind.Gone),
    };

    /// <summary>"VPN · NL", "mixed", "direct" or "own network": where this client's traffic goes.</summary>
    private static PathMark PathOf(ref Html h, DownloadClientV1 client) => client.NetworkPath switch
    {
        NetworkPathType.Vpn => TunnelMark(ref h, client),
        NetworkPathType.Mixed => new(h.Plain("downloads.path.mixed"), BadgeKind.Neutral),
        NetworkPathType.External when client.ExternalExit == ExternalExitCheck.OwnVpn => new(h.Plain("downloads.path.own_vpn"), BadgeKind.Ok),
        NetworkPathType.External when client.ExternalExit == ExternalExitCheck.SameAsHost => new(h.Plain("downloads.path.same_as_host"), BadgeKind.Danger),
        NetworkPathType.External => new(h.Plain("downloads.path.external"), BadgeKind.Neutral),
        _ => new(h.Plain("downloads.path.direct"), BadgeKind.Neutral),
    };

    /// <summary>One download's path: the choice of its own connection (the client's tunnel when it goes through the VPN), else its client's.</summary>
    private static PathMark? PathOf(ref Html h, ActivityItemV1 item, DownloadClientV1? client) => item.NetworkPath switch
    {
        NetworkPathType.Vpn => client is { NetworkPath: NetworkPathType.Vpn or NetworkPathType.Mixed } ? TunnelMark(ref h, client) : new(h.Plain("downloads.path.vpn_plain"), BadgeKind.Ok),
        NetworkPathType.Direct => new(h.Plain("downloads.path.direct"), BadgeKind.Neutral),
        NetworkPathType.External => client is not null ? PathOf(ref h, client) : new(h.Plain("downloads.path.external"), BadgeKind.Neutral),
        _ => client is not null ? PathOf(ref h, client) : null,
    };

    // ---- the rows ----

    private DownloadClientV1? ClientOf(ActivityItemV1 item) => item.DownloadClientKindId is { } kind
        ? _clients.FirstOrDefault(client => client.DownloadClientKindId == kind && (client.AcquisitionConnectionId is null || client.AcquisitionConnectionId == item.AcquisitionConnectionId))
        : null;

    private static string TitleOf(ActivityItemV1 item) => item.WorkTitle is { Length: > 0 } work ? work : item.Title;

    // "<client> · <path badge> · <done>/<size> · <ETA>": a piece that is not known is left out.
    private void SubLine(ref Html h, ActivityItemV1 item, bool open)
    {
        var client = ClientOf(item);
        var before = new List<string>();
        var after = new List<string>();
        if ((client is not null ? ClientName(ref h, client) : item.ConnectionName) is { Length: > 0 } name) before.Add(name);
        var path = PathOf(ref h, item, client);
        if (item.SizeBytes is { } size)
            after.Add(open && item.RemainingBytes is { } left ? Fmt.Bytes(ref h, Math.Max(0, size - left)) + "/" + Fmt.Bytes(ref h, size) : Fmt.Bytes(ref h, size));
        if (open && item.EtaSeconds is { } eta and > 0) after.Add(Fmt.Duration(ref h, TimeSpan.FromSeconds(eta)));
        if (before.Count > 0) { h.Text(string.Join(" · ", before)); if (path is not null || after.Count > 0) h.Text(" · "); }
        if (path is { } mark) { Badge.OfText(mark.Text, mark.Kind).Write(ref h); if (after.Count > 0) h.Text(" · "); }
        h.Text(string.Join(" · ", after));
    }

    private void QueueRow(ref Html h, ActivityItemV1 item)
    {
        var (key, tone) = State(item);
        var percent = Math.Clamp(item.ProgressPercent ?? 0, 0, 100);
        var speed = item.BytesPerSecond is > 0 and var rate ? " · " + Fmt.Rate(ref h, rate) : "";
        var meter = new Meter(percent, 100) { Text = Fmt.Percent(ref h, percent / 100.0) + speed, Tone = tone == "fail" ? "danger" : "" };
        var line = new Compose((ref Html w) => SubLine(ref w, item, true));
        new ListRow(null, new Text(TitleOf(item)), line, new StateChip(key, tone), new Menu("downloads.actions", [.. Actions(item)])) { Extra = [meter] }.Write(ref h);
    }

    /// <summary>What this download's client can do: pause or resume only where the client pauses (<c>CanPause</c>: not the direct sources), put first wherever the client is known.</summary>
    internal static IEnumerable<MenuItem> Actions(ActivityItemV1 item, string? client, int page)
    {
        var id = item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var back = new[] { ("id", id), ("client", client ?? ""), ("page", page.ToString(System.Globalization.CultureInfo.InvariantCulture)) };
        if (item.CanPause)
            yield return item.DownloadStateTypeId == DownloadStateType.Paused
                ? MenuItem.Post("downloads.resume", "/downloads", Ic.Right, false, [("do", "resume"), .. back])
                : MenuItem.Post("downloads.pause", "/downloads", Ic.Pause, false, [("do", "pause"), .. back]);
        if (item.DownloadClientKindId is not null) yield return MenuItem.Post("downloads.top", "/downloads", Ic.Sort, false, [("do", "top"), .. back]);
        yield return MenuItem.Link("downloads.remove", DownloadRemovePage.Address(item.Id, client, page), Ic.Trash, danger: true, dialog: true);
    }

    private IEnumerable<MenuItem> Actions(ActivityItemV1 item) => Actions(item, _client, _pageNumber);

    private void HistoryRow(ref Html h, ActivityItemV1 item)
    {
        var (key, tone) = State(item);
        var line = new Compose((ref Html w) => SubLine(ref w, item, false));
        new ListRow(null, new Text(TitleOf(item)), line, new StateChip(key, tone)).Write(ref h);
    }

    /// <summary>The words and the kind of the state chip: failed (fail), done (ok), everything else is on its way (wait).</summary>
    private static (string Key, string Tone) State(ActivityItemV1 item)
    {
        if (item.OperationStatusTypeId == OperationStatusType.Failed) return ("downloads.state.failed", "fail");
        if (item.IsWaiting) return ("downloads.state.waiting", "wait");
        if (item.DownloadStateTypeId == DownloadStateType.Completed || item.OperationStatusTypeId == OperationStatusType.Completed) return ("downloads.state.completed", "ok");
        return item.DownloadStateTypeId switch
        {
            DownloadStateType.Downloading => ("downloads.state.downloading", "wait"),
            DownloadStateType.Paused => ("downloads.state.paused", "paused"),
            DownloadStateType.PostProcessing or DownloadStateType.Verifying or DownloadStateType.Repairing or DownloadStateType.Extracting or DownloadStateType.Moving => ("downloads.state.processing", "wait"),
            DownloadStateType.Resolving => ("downloads.state.resolving", "wait"),
            _ => ("downloads.state.queued", "wait"),
        };
    }
}

internal delegate void WriteInto(ref Html h);

/// <summary>A part made of what one row or line writes at once (a text with sizes and speeds in the person's language, which only the writer knows): it adds no markup of its own.</summary>
internal sealed class Compose(WriteInto write) : IComponent
{
    public void Write(ref Html h) => write(ref h);
}
