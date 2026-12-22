using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.Network.V1;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Service.Admin.Activity.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>What the pages of the Downloads area share: the clients' names and paths, a download's state, the tab row, the filters in an address and one read of the activity list. The overview, the queue and the history all use these, so a badge or a state reads the same everywhere.</summary>
internal static class DownloadViews
{
    public const string Overview = "/downloads", Queue = "/downloads/queue", History = "/downloads/history", Vpn = "/downloads/vpn", Blocked = "/downloads/blocked", Settings = "/downloads/settings";

    /// <summary>A page of the queue and the history holds this many rows.</summary>
    public const int PageSize = 25;

    // ---- the tab row: one part for every page of the area ----

    /// <summary>The tabs of the Downloads area (the owner, 21 Dec): the overview, the downloads, the history, the blocked releases, the VPN, and one tab "Einstellungen" that leads to the download settings
    /// (servers, speed and schedule, external clients, download storage; still the old host's pages until they are rebuilt).</summary>
    public static IComponent Tabs(string current) => new Base.Ui.Tabs("downloads.tabs",
        new NavLink(Overview, "downloads.tab.overview", current == Overview),
        new NavLink(Queue, "downloads.tab.queue", current == Queue),
        new NavLink(History, "downloads.tab.history", current == History),
        new NavLink(Blocked, "downloads.tab.blocked", current == Blocked),
        new NavLink(Vpn, "downloads.tab.vpn", current == Vpn),
        new NavLink(Settings, "downloads.tab.settings", current == Settings)) { Wrap = true };

    /// <summary>The play triangle of the base's icon sprite for "resume" (base has no <c>Ic</c> name for it yet; the chevron <c>Ic.Right</c> read as "next", the owner, 21 Dec).</summary>
    public const string PlayIcon = "play";

    internal static string ClientKey(DownloadClientV1 client) => ReadDownloadClientsV1.Key(client.DownloadClientKindId, client.AcquisitionConnectionId);

    /// <summary>A client that goes (wholly or in part) through the VPN but has no working tunnel.</summary>
    internal static bool NoTunnel(DownloadClientV1 client) => client.NetworkPath is NetworkPathType.Vpn or NetworkPathType.Mixed && Tunnel(client) == TunnelState.None;

    // SABnzbd and qBittorrent go by their connection's name; Jularr's own Usenet, torrent and direct clients by their kind (their name would be one server's or source's).
    internal static string ClientName(ref Html h, DownloadClientV1 client) => client.DownloadClientKindId switch
    {
        DownloadClientKind.Usenet => h.Plain("downloads.client.usenet"),
        DownloadClientKind.Torrent => h.Plain("downloads.client.torrent"),
        DownloadClientKind.Direct => h.Plain("downloads.client.direct"),
        _ => client.Name
    };

    internal enum TunnelState { None, Connecting, Connected }

    internal static TunnelState Tunnel(DownloadClientV1 client) => client.TunnelPhase switch
    {
        VpnTunnelPhase.Connected => TunnelState.Connected,
        VpnTunnelPhase.Connecting => TunnelState.Connecting,
        _ => TunnelState.None,
    };

    /// <summary>The words of a path and the badge kind that tones them.</summary>
    internal readonly record struct PathMark(string Text, BadgeKind Kind);

    /// <summary>"VPN · NL", "VPN · connecting" or "no VPN tunnel": the tunnel a client that goes (wholly or in part) through the VPN uses.</summary>
    internal static PathMark TunnelMark(ref Html h, DownloadClientV1 client, bool brief = false) => Tunnel(client) switch
    {
        TunnelState.Connected => new(client.ExitCountryCode is { Length: > 0 } country ? h.Plain("downloads.path.vpn").Replace("{country}", country.ToUpperInvariant(), StringComparison.Ordinal) : h.Plain("downloads.path.vpn_plain"), BadgeKind.Ok),
        TunnelState.Connecting => new(h.Plain("downloads.path.connecting"), BadgeKind.Wait),
        _ => new(h.Plain(brief ? "downloads.path.no_tunnel_short" : "downloads.path.no_tunnel"), BadgeKind.Gone),
    };

    /// <summary>"VPN · NL", "mixed", "direct" or "own network": where this client's traffic goes.</summary>
    internal static PathMark PathOf(ref Html h, DownloadClientV1 client, bool brief = false) => client.NetworkPath switch
    {
        NetworkPathType.Vpn => TunnelMark(ref h, client, brief),
        NetworkPathType.Mixed => new(h.Plain("downloads.path.mixed"), BadgeKind.Neutral),
        NetworkPathType.External when client.ExternalExit == ExternalExitCheck.OwnVpn => new(h.Plain("downloads.path.own_vpn"), BadgeKind.Ok),
        NetworkPathType.External when client.ExternalExit == ExternalExitCheck.SameAsHost => new(h.Plain("downloads.path.same_as_host"), BadgeKind.Danger),
        NetworkPathType.External => new(h.Plain("downloads.path.external"), BadgeKind.Neutral),
        _ => new(h.Plain("downloads.path.direct"), BadgeKind.Neutral),
    };

    /// <summary>One download's path: the choice of its own connection (the client's tunnel when it goes through the VPN), else its client's.</summary>
    internal static PathMark? PathOf(ref Html h, ActivityItemV1 item, DownloadClientV1? client, bool brief = false) => item.NetworkPath switch
    {
        NetworkPathType.Vpn => client is { NetworkPath: NetworkPathType.Vpn or NetworkPathType.Mixed } ? TunnelMark(ref h, client, brief) : new(h.Plain("downloads.path.vpn_plain"), BadgeKind.Ok),
        NetworkPathType.Direct => new(h.Plain("downloads.path.direct"), BadgeKind.Neutral),
        NetworkPathType.External => client is not null ? PathOf(ref h, client) : new(h.Plain("downloads.path.external"), BadgeKind.Neutral),
        _ => client is not null ? PathOf(ref h, client) : null,
    };

    internal static DownloadClientV1? ClientOf(IReadOnlyList<DownloadClientV1> clients, ActivityItemV1 item) => item.DownloadClientKindId is { } kind
        ? clients.FirstOrDefault(client => client.DownloadClientKindId == kind && (client.AcquisitionConnectionId is null || client.AcquisitionConnectionId == item.AcquisitionConnectionId))
        : null;

    internal static string TitleOf(ActivityItemV1 item) => item.WorkTitle is { Length: > 0 } work ? work : item.Title;

    /// <summary>The words and the kind of the state chip: failed (fail), done (ok), everything else is on its way (wait).</summary>
    internal static (string Key, string Tone) State(ActivityItemV1 item)
    {
        if (item.OperationStatusTypeId == OperationStatusType.Failed) return ("downloads.state.failed", "fail");
        if (item.IsWaiting) return ("downloads.state.waiting", "wait");
        if (item.DownloadStateTypeId == DownloadStateType.Completed || item.OperationStatusTypeId == OperationStatusType.Completed) return ("downloads.state.completed", "ok");
        return item.DownloadStateTypeId switch
        {
            DownloadStateType.Downloading => ("downloads.state.downloading", "wait"),
            DownloadStateType.Paused => ("downloads.state.paused", "paused"),
            DownloadStateType.Verifying => ("downloads.state.verifying", "wait"),
            DownloadStateType.Repairing => ("downloads.state.repairing", "wait"),
            DownloadStateType.Extracting => ("downloads.state.extracting", "wait"),
            DownloadStateType.Moving => ("downloads.state.moving", "wait"),
            DownloadStateType.PostProcessing => ("downloads.state.processing", "wait"),
            DownloadStateType.Resolving => ("downloads.state.resolving", "wait"),
            _ => ("downloads.state.queued", "wait"),
        };
    }

    // ---- state, as the tag of a table cell ----

    /// <summary>The download is held back because its VPN tunnel is not there (the backend's hint <c>vpn_unavailable</c>): it waits and never goes direct.</summary>
    public static bool WaitsForVpn(ActivityItemV1 item) => item.OperationStatusTypeId != OperationStatusType.Failed && string.Equals(item.ReasonKey, "vpn_unavailable", StringComparison.Ordinal);

    /// <summary>The state as one tag of the same width everywhere (icon and word, UI-08).</summary>
    public static void StateTagOf(ref Html h, ActivityItemV1 item)
    {
        if (WaitsForVpn(item)) { StateTag.Write(ref h, "warn", "downloads.state.vpn", null, Ic.Clock); return; }
        var (key, tone) = State(item);
        var (kind, icon) = (tone, item.DownloadStateTypeId) switch
        {
            ("fail", _) => ("blocked", Ic.X),
            ("ok", _) => ("ok", Ic.CheckCircle),
            ("paused", _) => ("hidden", Ic.Pause),
            (_, DownloadStateType.Downloading) => ("ok", Ic.Down),
            (_, DownloadStateType.PostProcessing or DownloadStateType.Verifying or DownloadStateType.Repairing or DownloadStateType.Extracting or DownloadStateType.Moving) => ("waiting", Ic.Refresh),
            _ => ("waiting", Ic.Clock),
        };
        StateTag.Write(ref h, kind, key, null, icon);
    }

    /// <summary>
    /// The progress of a download as one meter: the share on the left, how much of how much is loaded on the right ("3,2 GB / 7 GB"), so the size stands in the same cell (the owner, 21 Dec).
    /// What step it is in (loading, checking, repairing, unpacking, moving, importing) says the state column.
    /// </summary>
    public static void ProgressCell(ref Html h, ActivityItemV1 item)
    {
        var percent = Math.Clamp(item.ProgressPercent ?? 0, 0, 100);
        string? size = item.SizeBytes is not { } total ? null
            : item.RemainingBytes is { } left && left > 0 ? Fmt.Bytes(ref h, Math.Max(0, total - left)) + " / " + Fmt.Bytes(ref h, total) : Fmt.Bytes(ref h, total);
        new Meter(percent, 100)
        {
            LabelText = percent.ToString(System.Globalization.CultureInfo.InvariantCulture) + " %",
            Text = size ?? "–",
            Tone = item.OperationStatusTypeId == OperationStatusType.Failed ? "danger" : "",
        }.Write(ref h);
    }

    /// <summary>One cell: the path badge of a download.</summary>
    public static void PathCell(ref Html h, ActivityItemV1 item, IReadOnlyList<DownloadClientV1> clients)
    {
        if (PathOf(ref h, item, ClientOf(clients, item), brief: true) is { } mark) Badge.Text(ref h, mark.Text, KindName(mark.Kind), PathIcon(mark.Kind));
    }

    // the way's tag always carries an icon, never a dot (the owner, 21 Dec: no dots as a sign of a state): a shield for the VPN, a warning for a fault, a globe for direct
    internal static string PathIcon(BadgeKind kind) => kind switch
    {
        BadgeKind.Ok => Ic.Shield,
        BadgeKind.Neutral => Ic.Globe,
        _ => Ic.Alert,
    };

    internal static string KindName(BadgeKind kind) => kind switch
    {
        BadgeKind.Ok => "ok", BadgeKind.Wait => "wait", BadgeKind.Danger => "danger", BadgeKind.Gone => "gone", BadgeKind.No => "no", BadgeKind.Fail => "fail", BadgeKind.Info => "info", _ => "",
    };

    public static void ClientCell(ref Html h, ActivityItemV1 item, IReadOnlyList<DownloadClientV1> clients)
    {
        var client = ClientOf(clients, item);
        h.Text((client is not null ? ClientName(ref h, client) : item.ConnectionName) ?? "");
    }

    /// <summary>The work of a download: its title (a link to the work's page on the old host) and, under a series or a book, the episode or volume and chapter, as the old queue wrote them.</summary>
    public static void WorkCell(ref Html h, ActivityItemV1 item)
    {
        var title = item.WorkTitle is { Length: > 0 } work ? work : null;
        if (title is not null && item.WorkId is { } id) { h.Open(Tag.A); h.Set(Attr.Href, "/Admin/Works/" + Number(id)); h.Text(title); h.Close(Tag.A); }
        else h.Text(title ?? "–");
        var unit = UnitText(ref h, item);
        if (unit.Length > 0) h.Text(" · " + unit);
        if (item.UnitTitle is { Length: > 0 } named) h.Text(" · " + named);
    }

    // S01E05, S01E05–E07 or the season of a pack; a volume and its chapter for books; a film has none.
    private static string UnitText(ref Html h, ActivityItemV1 item)
    {
        static string Two(int number) => number.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
        if (item.MediaTypeId == MediaType.Series)
        {
            if (item.ParentUnitNumber is not { } season) return "";
            return item.UnitStart is { } first ? "S" + Two(season) + "E" + Two(first) + (item.UnitEnd is { } last && last != first ? "–E" + Two(last) : "") : "S" + Two(season);
        }

        var parts = new List<string>();
        if (item.ParentUnitNumber is { } volume) parts.Add(h.Plain("downloads.volume").Replace("{0}", Number(volume), StringComparison.Ordinal));
        if (item.UnitStart is { } start) parts.Add(h.Plain("downloads.chapter").Replace("{0}", Number(start) + (item.UnitEnd is { } end && end != start ? "–" + Number(end) : ""), StringComparison.Ordinal));
        return string.Join(" · ", parts);
    }

    /// <summary>Why a download stands where it stands: the backend's reason (what it needs a person for, what failed, what it waits for) in words; a download that waits without a known reason says it waits for the import.</summary>
    public static void ReasonCell(ref Html h, ActivityItemV1 item)
    {
        if (item.ReasonKey is { Length: > 0 } key && h.Texts.Has("downloads.reason." + key)) h.T("downloads.reason." + key);
        else if (item.IsWaiting) h.T("downloads.reason.waiting_import");
    }

    // ---- the filters in an address ----

    /// <summary>The address of a list with its filters (a value left out is not written) and, for the next rows, the cursor.</summary>
    public static string Address(string path, string? client = null, MediaType? category = null, string? q = null, string? status = null, long after = 0)
    {
        var parts = new List<string>(5);
        if (client is { Length: > 0 }) parts.Add("client=" + Uri.EscapeDataString(client));
        if (category is { } c) parts.Add("category=" + ((int)c).ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (q is { Length: > 0 }) parts.Add("q=" + Uri.EscapeDataString(q));
        if (status is { Length: > 0 }) parts.Add("status=" + Uri.EscapeDataString(status));
        if (after > 0) parts.Add("after=" + after.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return parts.Count == 0 ? path : path + "?" + string.Join('&', parts);
    }

    private static readonly MediaType[] Categories = [MediaType.Movie, MediaType.Series, MediaType.Book, MediaType.Music, MediaType.Game];

    public static MediaType? CategoryOf(string? value) => int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && Categories.Contains((MediaType)n) ? (MediaType)n : null;

    public static string CategoryKey(MediaType type) => "downloads.category." + type.ToString().ToLowerInvariant();

    /// <summary>The place a post goes back to: the address it was sent from when that is a local address of the same list, else the list itself.</summary>
    public static string Back(string? next, string list) =>
        next is { Length: > 0 } && RequestChecks.LocalOrNull(next) is { } local && (local == list || local.StartsWith(list + "?", StringComparison.Ordinal) || local == Overview || local.StartsWith(Overview + "?", StringComparison.Ordinal)) ? local : list;

    private static readonly string[] Statuses = ["failed", "importing", "done"];

    private static string StatusKey(string status) => status switch { "failed" => "downloads.state.failed", "importing" => "downloads.state.importing", _ => "downloads.state.completed" };

    private static string? ClientKeyOf(DownloadClientV1 c) => c.DownloadClientKindId switch
    {
        DownloadClientKind.Usenet => "usenet",
        DownloadClientKind.Torrent => "torrent",
        DownloadClientKind.Direct => "direct",
        _ => null
    };

    /// <summary>
    /// The one bar of a list (UI-20): the search, then one filter button each for the client, the category (and the status of the history), and the chips of the filters that are on, with a link that takes each off. A filter button is a menu of
    /// links with the chosen entry marked, so the choice lives in the address and works without script.
    /// </summary>
    public static IComponent Bar(string path, string barKey, IReadOnlyList<DownloadClientV1> clients, string? client, MediaType? category, string q, string? status, bool withStatus = false)
    {
        var keep = new List<(string, string)>();
        if (client is not null) keep.Add(("client", client));
        if (category is { } kept) keep.Add(("category", ((int)kept).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if (status is not null) keep.Add(("status", status));

        var clientItems = new List<MenuItem> { MenuItem.Link("downloads.all", Address(path, null, category, q, status), current: client is null) };
        foreach (var c in clients)
            clientItems.Add(MenuItem.Link(ClientKeyOf(c) is { } kind ? "downloads.client." + kind : null, Address(path, ClientKey(c), category, q, status), current: string.Equals(ClientKey(c), client, StringComparison.OrdinalIgnoreCase), text: c.Name));
        var categoryItems = new List<MenuItem> { MenuItem.Link("downloads.all", Address(path, client, null, q, status), current: category is null) };
        foreach (var t in Categories) categoryItems.Add(MenuItem.Link(CategoryKey(t), Address(path, client, t, q, status), current: category == t));
        var buttons = new List<IComponent>
        {
            new Menu("downloads.filter.client", [MenuItem.Heading("downloads.filter.client"), .. clientItems]) { IconName = Ic.Cpu },
            new Menu("downloads.filter.category", [MenuItem.Heading("downloads.filter.category"), .. categoryItems]) { IconName = Ic.Grid },
        };
        if (withStatus)
            buttons.Add(new Menu("downloads.filter.status", [MenuItem.Heading("downloads.filter.status"), MenuItem.Link("downloads.all", Address(path, client, category, q), current: status is null),
                .. Statuses.Select(x => MenuItem.Link(StatusKey(x), Address(path, client, category, q, x), current: status == x))]) { IconName = Ic.List });

        var chips = new List<ToolbarChip>();
        if (clients.FirstOrDefault(c => string.Equals(ClientKey(c), client, StringComparison.OrdinalIgnoreCase)) is { } on)
            chips.Add(ClientKeyOf(on) is { } kindKey ? new ToolbarChip("", Address(path, null, category, q, status), "downloads.chip.client." + kindKey)
                : new ToolbarChip("", Address(path, null, category, q, status), "downloads.chip.client", [("name", on.Name)]));
        if (category is { } shown) chips.Add(new ToolbarChip("", Address(path, client, null, q, status), "downloads.chip.category." + shown.ToString().ToLowerInvariant()));
        if (status is not null) chips.Add(new ToolbarChip("", Address(path, client, category, q), "downloads.chip.status." + status));
        return new Toolbar(barKey, path)
        {
            SearchPlaceholderKey = "downloads.search", SearchValue = q, Keep = keep, Chips = [.. chips],
            Menu = new El(Tag.Span, [.. buttons]),
        };
    }

    // ---- one read of the list ----

    internal sealed record Listing(IReadOnlyList<ActivityItemV1> Items, string? Next);

    /// <summary>
    /// One page of the activity list as the service gives it: the filters, the search and the status are SQL, so they cover every row, and the cursor <c>after</c> is the id of the last row of the page before (a keyset, LIST-01), never a page number.
    /// </summary>
    public static async Task<Listing> ReadAsync(ReadActivityV1 read, ActivityFilterType filter, DownloadClientV1? client, MediaType? category, string q, int? historyStatus, long after,
        Func<long, string> nextAddress, CancellationToken ct, int pageSize = PageSize)
    {
        var page = await read.ExecuteAsync<PageResult<ActivityItemV1>>(new ReadActivityParametersV1(filter, 1, pageSize, downloadsOnly: true,
            downloadClientKindId: client?.DownloadClientKindId, acquisitionConnectionId: client?.AcquisitionConnectionId, mediaTypeId: category,
            search: q, afterId: after > 0 ? after : null, historyStatus: historyStatus), ct);
        return new(page.Items, page.Items.Count == pageSize ? nextAddress(page.Items[^1].Id) : null);
    }

    /// <summary>Pause or resume the queue of the chosen client (a SABnzbd or qBittorrent by its connection), or all of it: the one door of the "all" buttons of the overview and of the queue.</summary>
    public static async Task PauseAllAsync(ReadDownloadClientsV1 readClients, PauseActivityQueueV1 pauseQueue, string? client, bool pause, CancellationToken ct)
    {
        var picked = (await readClients.ExecuteAsync<BaseDataList<DownloadClientV1>>(new ReadDownloadClientsParametersV1(), ct)).FirstOrDefault(x => string.Equals(ClientKey(x), client, StringComparison.OrdinalIgnoreCase));
        await pauseQueue.ExecuteAsync<UpdateResult>(new PauseActivityQueueParametersV1(picked?.DownloadClientKindId,
            picked?.DownloadClientKindId is DownloadClientKind.Sabnzbd or DownloadClientKind.Qbittorrent ? picked.AcquisitionConnectionId : null), new PauseActivityDownloadDataV1(pause), ct);
    }

    /// <summary>
    /// The columns of the open downloads: the queue tab writes all of them, the overview's small table only the few that <see cref="OverviewQueueKeys"/> names. The widths are chosen so the fixed ones leave the work (the title column) room on a table of about
    /// 1100 px: the others stand from a width on (<see cref="ColumnFrom"/>), the ones of least use only from 1200 px.
    /// </summary>
    public static Column<ActivityItemV1>[] QueueColumns(IReadOnlyList<DownloadClientV1> clients) =>
    [
        new("downloads.col.work", static (ref Html h, ActivityItemV1 r) => WorkCell(ref h, r)) { KeepWide = true },
        new("downloads.col.release", static (ref Html h, ActivityItemV1 r) => h.Text(r.Title)) { PhoneHide = true, From = ColumnFrom.Xl, Priority = ColumnPriority.Low, Hideable = true },
        new("downloads.col.client", (ref Html h, ActivityItemV1 r) => ClientCell(ref h, r, clients)) { PhoneHide = true, Width = ColumnWidth.Narrow, From = ColumnFrom.L, Priority = ColumnPriority.Medium },
        new("downloads.col.path", (ref Html h, ActivityItemV1 r) => PathCell(ref h, r, clients)) { Width = ColumnWidth.Narrow, PhoneHide = true },
        new("downloads.col.quality", static (ref Html h, ActivityItemV1 r) => h.Text(r.QualityKey ?? "–")) { PhoneHide = true, Width = ColumnWidth.Narrow, From = ColumnFrom.Xl },
        new("downloads.col.language", static (ref Html h, ActivityItemV1 r) => h.Text(r.Languages.Length > 0 ? string.Join(", ", r.Languages) : "–")) { PhoneHide = true, Width = ColumnWidth.Narrow, From = ColumnFrom.Xl },
        new("downloads.col.state", static (ref Html h, ActivityItemV1 r) => StateTagOf(ref h, r)) { State = true },
        new("downloads.col.reason", static (ref Html h, ActivityItemV1 r) => ReasonCell(ref h, r)) { PhoneHide = true, From = ColumnFrom.Xl, Priority = ColumnPriority.Low, Hideable = true },
        new("downloads.col.progress", static (ref Html h, ActivityItemV1 r) => ProgressCell(ref h, r)) { PhoneText = static r => Math.Clamp(r.ProgressPercent ?? 0, 0, 100).ToString(System.Globalization.CultureInfo.InvariantCulture) + " %", Width = ColumnWidth.Medium },
        new("downloads.col.speed", static (ref Html h, ActivityItemV1 r) => h.Text(r.BytesPerSecond is > 0 and var rate ? Fmt.Rate(ref h, rate) : "–")) { Width = ColumnWidth.Narrow, End = true, From = ColumnFrom.L },
        new("downloads.col.rest", static (ref Html h, ActivityItemV1 r) => h.Text(r.EtaSeconds is > 0 and var eta ? Fmt.Duration(ref h, TimeSpan.FromSeconds(eta)) : "–")) { PhoneHide = true, Width = ColumnWidth.Narrow, End = true, From = ColumnFrom.Xl },
    ];

    /// <summary>The columns the overview's small table of downloads keeps: what the download is, its way, its state, its progress and speed.</summary>
    private static readonly string[] OverviewQueueKeys = ["downloads.col.work", "downloads.col.path", "downloads.col.state", "downloads.col.progress", "downloads.col.speed"];

    public static Column<ActivityItemV1>[] OverviewQueueColumns(IReadOnlyList<DownloadClientV1> clients) =>
        [.. QueueColumns(clients).Where(c => OverviewQueueKeys.Contains(c.HeaderKey))];

    /// <summary>The columns of the finished downloads: the history tab and the overview's small table.</summary>
    public static Column<ActivityItemV1>[] HistoryColumns(IReadOnlyList<DownloadClientV1> clients) =>
    [
        new("downloads.col.name", static (ref Html h, ActivityItemV1 r) => h.Text(TitleOf(r))) { KeepWide = true },
        new("downloads.col.client", (ref Html h, ActivityItemV1 r) => ClientCell(ref h, r, clients)) { PhoneHide = true, Width = ColumnWidth.Narrow },
        new("downloads.col.state", static (ref Html h, ActivityItemV1 r) => StateTagOf(ref h, r)) { State = true },
        new("downloads.col.size", static (ref Html h, ActivityItemV1 r) => h.Text(r.SizeBytes is { } size ? Fmt.Bytes(ref h, size) : "–")) { PhoneHide = true, Width = ColumnWidth.Narrow, End = true, From = ColumnFrom.M },
        new("downloads.col.finished", static (ref Html h, ActivityItemV1 r) =>
        {
            if (r.FinishedAt is { } at) h.Ago(new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc))); else h.Text("–");
        }) { Width = ColumnWidth.Medium, From = ColumnFrom.M },
    ];

    /// <summary>
    /// The one action a queue row shows (base's rule: at most one action in a row; the others are done by choosing rows and the bar at the bottom): pause a running download, resume a paused one.
    /// Priority, retrying the import and removing stand in the bar for the chosen rows.
    /// </summary>
    public static void QueueRowActions(ref Html h, ActivityItemV1 item, string here)
    {
        var id = Number(item.Id);
        if (!item.CanPause) { RowAction.Gap(ref h); return; }
        if (item.DownloadStateTypeId == DownloadStateType.Paused) RowAction.Post(ref h, Queue + "?id=", id, "", "downloads.resume", PlayIcon, RowKind.Quiet, "do", "resume", here);
        else RowAction.Post(ref h, Queue + "?id=", id, "", "downloads.pause", Ic.Pause, RowKind.Quiet, "do", "pause", here);
    }

    /// <summary>The one action a history row shows: try a failed download or its import again. Removing stands in the bar for the chosen rows.</summary>
    public static void HistoryRowActions(ref Html h, ActivityItemV1 item, string here)
    {
        var id = Number(item.Id);
        if (item.CanRetry) RowAction.Post(ref h, DownloadViews.History + "?id=", id, "", "downloads.retry", Ic.Refresh, RowKind.Quiet, "do", "retry", here);
        else if (item.CanRetryImport) RowAction.Post(ref h, DownloadViews.History + "?id=", id, "", "downloads.retry", Ic.Refresh, RowKind.Quiet, "do", "retry_import", here);
        else RowAction.Gap(ref h);
    }

    public static long[] Ids(PageContext c, FormData form) =>
        [.. form.GetAll("id").Append(c.Query("id") ?? "").Select(x => long.TryParse(x, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0).Where(n => n > 0).Distinct().Take(500)];

    public static string Number(long id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The pause-all and resume-all forms and the buttons that name them: one main action and the rest in the "⋮" (UI-30).</summary>
    public static IEnumerable<IComponent> PauseForms(string path, string? client) =>
        new[] { ("queue-pause", "queue_pause"), ("queue-resume", "queue_resume") }
            .Select(f => (IComponent)new Form(path, new HiddenField("do", f.Item2), new HiddenField("client", client ?? "")) { Id = f.Item1, Layout = "" });

}

internal delegate void WriteInto(ref Html h);

/// <summary>A part made of what one row or line writes at once (a text with sizes and speeds in the person's language, which only the writer knows): it adds no markup of its own.</summary>
internal sealed class Compose(WriteInto write) : IComponent
{
    public void Write(ref Html h) => write(ref h);
}
