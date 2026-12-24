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

    /// <summary>The start of every tab: no visible heading (the owner, 22 Dec: none on a computer), the page is named for a screen reader and the browser tab, then the tabs.</summary>
    public static void Head(PageBody page, string current)
    {
        page.Title("downloads.title");
        page.WithoutHead().Add(new El(Tag.H1, new T("downloads.title")).Class("sr-only"));
        page.Add(Tabs(current));
    }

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

    /// <summary>The download is held back because its VPN tunnel is not there (the backend's hint <c>vpn_unavailable</c>): it waits and never goes direct.</summary>
    public static bool WaitsForVpn(ActivityItemV1 item) => item.OperationStatusTypeId != OperationStatusType.Failed && string.Equals(item.ReasonKey, "vpn_unavailable", StringComparison.Ordinal);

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
    /// The one bar of a list: base's <see cref="FilterBar"/> with the search and one named choice each for the client and the category (and the status of the history). On a phone, or when the bar is narrow, the choices stand
    /// behind one button "Filter". The choice lives in the address and works without script.
    /// </summary>
    public static IComponent Bar(string path, string barKey, IReadOnlyList<DownloadClientV1> clients, string? client, MediaType? category, string q, string? status, bool withStatus = false)
    {
        var filters = new List<FilterItem>
        {
            FilterItem.Select("client", "downloads.filter.client", [new("", "downloads.all"), .. clients.Select(c => ClientKeyOf(c) is { } kind ? new Choice(ClientKey(c), "downloads.client." + kind) : new Choice(ClientKey(c), "", Text: c.Name))], client ?? ""),
            FilterItem.Select("category", "downloads.filter.category", [new("", "downloads.all"), .. Categories.Select(t => new Choice(((int)t).ToString(System.Globalization.CultureInfo.InvariantCulture), CategoryKey(t)))],
                category is { } kept ? ((int)kept).ToString(System.Globalization.CultureInfo.InvariantCulture) : ""),
        };
        if (withStatus) filters.Add(FilterItem.Select("status", "downloads.filter.status", [new("", "downloads.all"), .. Statuses.Select(x => new Choice(x, StatusKey(x)))], status ?? ""));
        return new FilterBar(barKey, path, [.. filters]) { SearchPlaceholderKey = "downloads.search", SearchValue = q };
    }

    // ---- one read of the list ----

    internal sealed record Listing(IReadOnlyList<ActivityItemV1> Items, string? Next);

    /// <summary>
    /// One page of the activity list as the service gives it: the filters, the search and the status are SQL, so they cover every row, and the cursor <c>after</c> is the id of the last row of the page before (a keyset, LIST-01), never a page number.
    /// </summary>
    public static async Task<Listing> ReadAsync(ReadActivityV1 read, ActivityFilterType filter, DownloadClientV1? client, MediaType? category, string q, int? historyStatus, long after,
        Func<long, string> nextAddress, CancellationToken ct, int pageSize = PageSize, int? openPhase = null)
    {
        var page = await read.ExecuteAsync<PageResult<ActivityItemV1>>(new ReadActivityParametersV1(filter, 1, pageSize, downloadsOnly: true,
            downloadClientKindId: client?.DownloadClientKindId, acquisitionConnectionId: client?.AcquisitionConnectionId, mediaTypeId: category,
            search: q, afterId: after > 0 ? after : null, historyStatus: historyStatus, openPhase: openPhase), ct);
        return new(page.Items, page.Items.Count == pageSize ? nextAddress(page.Items[^1].Id) : null);
    }

    /// <summary>Pause or resume the queue of the chosen client (a SABnzbd or qBittorrent by its connection), or all of it: the one door of the "all" buttons of the overview and of the queue.</summary>
    public static async Task PauseAllAsync(ReadDownloadClientsV1 readClients, PauseActivityQueueV1 pauseQueue, string? client, bool pause, CancellationToken ct)
    {
        var picked = (await readClients.ExecuteAsync<BaseDataList<DownloadClientV1>>(new ReadDownloadClientsParametersV1(), ct)).FirstOrDefault(x => string.Equals(ClientKey(x), client, StringComparison.OrdinalIgnoreCase));
        await pauseQueue.ExecuteAsync<UpdateResult>(new PauseActivityQueueParametersV1(picked?.DownloadClientKindId,
            picked?.DownloadClientKindId is DownloadClientKind.Sabnzbd or DownloadClientKind.Qbittorrent ? picked.AcquisitionConnectionId : null), new PauseActivityDownloadDataV1(pause), ct);
    }

    /// <summary>The columns of the finished downloads: the history tab and the overview's small table.</summary>
    public static Column<ActivityItemV1>[] HistoryColumns(IReadOnlyList<DownloadClientV1> clients) =>
    [
        new("downloads.col.name", static (ref Html h, ActivityItemV1 r) =>
        {
            var what = DownloadCards.What(ref h, r);
            h.Text(what.Length > 0 ? TitleOf(r) + " · " + what : TitleOf(r));
        }) { KeepWide = true },
        new("downloads.col.client", (ref Html h, ActivityItemV1 r) => ClientCell(ref h, r, clients)) { PhoneHide = true, Width = ColumnWidth.Narrow },
        new("downloads.col.state", static (ref Html h, ActivityItemV1 r) => DownloadPhases.Badge(ref h, r)) { State = true },
        new("downloads.col.size", static (ref Html h, ActivityItemV1 r) => h.Text(r.SizeBytes is { } size ? Fmt.Bytes(ref h, size) : "–")) { PhoneHide = true, Width = ColumnWidth.Narrow, End = true, From = ColumnFrom.M },
        new("downloads.col.finished", static (ref Html h, ActivityItemV1 r) =>
        {
            if (r.FinishedAt is { } at) h.Ago(new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc))); else h.Text("–");
        }) { Width = ColumnWidth.Medium, From = ColumnFrom.M },
    ];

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
