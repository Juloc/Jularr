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
/// Read only: pausing, moving and removing stay on the old page (/Admin/Downloads). The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
[Page("/downloads", Permission)]
public sealed class DownloadsPage(BaseSessionBridge bridge, ReadDownloadClientsV1 readClients, ReadActivityV1 readActivity) : Page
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

    private static string ClientKey(DownloadClientV1 client) => ReadDownloadClientsV1.Key(client.DownloadClientKindId, client.AcquisitionConnectionId);

    public override void Define(PageBody page)
    {
        page.Title("downloads.title");
        page.Action(new LinkButton(OldPage, "downloads.old_page", ButtonKind.Quiet));
        if (_clients.Count == 0) { page.Add(new EmptyState(Ic.Inbox, "downloads.no_clients", "downloads.no_clients_text")); return; }

        page.Add(new Muted(new Compose((ref Html h) => Summary(ref h))));
        if (_clients.Any(client => client.NetworkPath == NetworkPathType.Vpn && Tunnel(client) == TunnelState.None))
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

    private static string Address(string? client, int page) =>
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
            chips.Add(new Chip(Address(ClientKey(client), 1), null, string.Equals(ClientKey(client), _client, StringComparison.OrdinalIgnoreCase), ClientName(ref h, client) + " · " + PathText(ref h, client), Count: client.QueueCount));
        new Chips("downloads.clients", [.. chips]).Write(ref h);
    }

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

    /// <summary>"VPN · NL", "VPN · connecting", "no VPN tunnel", "direct" or "own network": where this client's traffic goes.</summary>
    private static string PathText(ref Html h, DownloadClientV1 client) => client.NetworkPath switch
    {
        NetworkPathType.Vpn => Tunnel(client) switch
        {
            TunnelState.Connected => client.ExitCountryCode is { Length: > 0 } country ? h.Plain("downloads.path.vpn").Replace("{country}", country.ToUpperInvariant(), StringComparison.Ordinal) : h.Plain("downloads.path.vpn_plain"),
            TunnelState.Connecting => h.Plain("downloads.path.connecting"),
            _ => h.Plain("downloads.path.no_tunnel"),
        },
        NetworkPathType.External when client.ExternalExit == ExternalExitCheck.OwnVpn => h.Plain("downloads.path.own_vpn"),
        NetworkPathType.External when client.ExternalExit == ExternalExitCheck.SameAsHost => h.Plain("downloads.path.same_as_host"),
        NetworkPathType.External => h.Plain("downloads.path.external"),
        _ => h.Plain("downloads.path.direct"),
    };

    // ---- the rows ----

    private DownloadClientV1? ClientOf(ActivityItemV1 item) => item.DownloadClientKindId is { } kind
        ? _clients.FirstOrDefault(client => client.DownloadClientKindId == kind && (client.AcquisitionConnectionId is null || client.AcquisitionConnectionId == item.AcquisitionConnectionId))
        : null;

    private static string TitleOf(ActivityItemV1 item) => item.WorkTitle is { Length: > 0 } work ? work : item.Title;

    // "<client> · <path> · <done>/<size> · <ETA>": a piece that is not known is left out.
    private void SubLine(ref Html h, ActivityItemV1 item, bool open)
    {
        var client = ClientOf(item);
        var pieces = new List<string>();
        if ((client is not null ? ClientName(ref h, client) : item.ConnectionName) is { Length: > 0 } name) pieces.Add(name);
        if (client is not null) pieces.Add(PathText(ref h, client));
        if (item.SizeBytes is { } size)
            pieces.Add(open && item.RemainingBytes is { } left ? Fmt.Bytes(ref h, Math.Max(0, size - left)) + "/" + Fmt.Bytes(ref h, size) : Fmt.Bytes(ref h, size));
        if (open && item.EtaSeconds is { } eta and > 0) pieces.Add(Fmt.Duration(ref h, TimeSpan.FromSeconds(eta)));
        h.Text(string.Join(" · ", pieces));
    }

    private void QueueRow(ref Html h, ActivityItemV1 item)
    {
        var (key, tone) = State(item);
        var percent = Math.Clamp(item.ProgressPercent ?? 0, 0, 100);
        var speed = item.BytesPerSecond is > 0 and var rate ? " · " + Fmt.Rate(ref h, rate) : "";
        var meter = new Meter(percent, 100) { Text = Fmt.Percent(ref h, percent / 100.0) + speed, Tone = tone == "fail" ? "danger" : "" };
        var line = new Compose((ref Html w) => SubLine(ref w, item, true));
        new ListRow(null, new Text(TitleOf(item)), line, Chip(key, tone)) { Extra = [meter] }.Write(ref h);
    }

    private void HistoryRow(ref Html h, ActivityItemV1 item)
    {
        var (key, tone) = State(item);
        var line = new Compose((ref Html w) => SubLine(ref w, item, false));
        new ListRow(null, new Text(TitleOf(item)), line, new StateChip(key, tone)).Write(ref h);
    }

    // StateChip has wait, ok and fail only (its wait ring turns); a paused download is not working, so it is the quiet badge "no" (a pause) instead.
    private static IComponent Chip(string key, string tone) => key == "downloads.state.paused" ? Badge.No(key) : new StateChip(key, tone);

    /// <summary>The words and the kind of the state chip: failed (fail), done (ok), everything else is on its way (wait).</summary>
    private static (string Key, string Tone) State(ActivityItemV1 item)
    {
        if (item.OperationStatusTypeId == OperationStatusType.Failed) return ("downloads.state.failed", "fail");
        if (item.IsWaiting) return ("downloads.state.waiting", "wait");
        if (item.DownloadStateTypeId == DownloadStateType.Completed || item.OperationStatusTypeId == OperationStatusType.Completed) return ("downloads.state.completed", "ok");
        return item.DownloadStateTypeId switch
        {
            DownloadStateType.Downloading => ("downloads.state.downloading", "wait"),
            DownloadStateType.Paused => ("downloads.state.paused", "wait"),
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
