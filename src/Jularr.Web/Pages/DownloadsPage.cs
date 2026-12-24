using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.Network.V1;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Data.Enums.Storage;
using Jularr.Backend.Service.Admin.Activity.V1;
using Jularr.Backend.Service.Core;

using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>
/// The Downloads overview: one tile for the whole and one per client (speed, how many run, the path as a tag), the speed of the last day and the week as graphs, the open downloads as cards, the last finished ones, the VPN tunnels and the free space of the download storages. A tile filters the cards to its client (<c>?client=</c>), a second click shows all. The one main action is "pause all" (or "resume all" when everything is paused); the full lists and
/// the actions on single downloads are on the tabs (<see cref="DownloadQueuePage"/>, <see cref="DownloadHistoryPage"/>). The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
[Page("/downloads", Permission, MaxBody = 4096)]
public sealed class DownloadsPage(BaseSessionBridge bridge, ReadDownloadClientsV1 readClients, ReadActivityV1 readActivity, ReadDownloadStatisticsV1 readStatistics,
    PauseActivityQueueV1 pauseQueue) : Page
{
    /// <summary>Only the base administrator (no other role names it): the backend then checks its own right for the mapped account.</summary>
    public const string Permission = "downloads.read";

    public const string OldPage = "/Admin/Downloads";

    private const int CardRows = 4, RecentRows = 5;

    private IReadOnlyList<DownloadClientV1> _clients = [];
    private Listing _open = new([], null);
    private IReadOnlyList<ActivityItemV1> _recent = [];
    private DownloadStatisticsV1? _statistics;
    private string? _client;
    private string _here = Overview;

    public override async ValueTask Load(PageContext c)
    {
        _here = c.Here;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }

        _clients = [.. await readClients.ExecuteAsync<BaseDataList<DownloadClientV1>>(new ReadDownloadClientsParametersV1(), c.Ct)];
        var chosen = _clients.FirstOrDefault(client => string.Equals(ClientKey(client), c.Query("client"), StringComparison.OrdinalIgnoreCase));
        _client = chosen is null ? null : ClientKey(chosen);
        _open = await ReadAsync(readActivity, ActivityFilterType.All, chosen, null, "", null, 0, _ => Overview, c.Ct, CardRows, openPhase: 0);
        // the history also holds what is still being processed (it stands in the cards above), so more is read than is shown
        var history = await ReadAsync(readActivity, ActivityFilterType.History, null, null, "", null, 0, _ => Overview, c.Ct, PageSize);
        _recent = [.. history.Items.Where(x => x.OperationStatusTypeId is not (OperationStatusType.Queued or OperationStatusType.Running)).Take(RecentRows)];
        _statistics = await readStatistics.ExecuteAsync<DownloadStatisticsV1>(new ReadDownloadStatisticsParametersV1(), c.Ct);
    }

    // The "all" buttons post here (PRG back to the overview with the same filter).
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var action = form.Get("do");
        if (action is not ("queue_pause" or "queue_resume")) return PageResult.Fail(Error.Invalid("invalid", "Unknown action."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var client = form.Get("client");
        await PauseAllAsync(readClients, pauseQueue, client, action == "queue_pause", c.Ct);
        return PageResult.Redirect(Address(Overview, client.Length == 0 ? null : client), "downloads.hint.done");
    }

    public override void Define(PageBody page)
    {
        DownloadViews.Head(page, Overview);
        if (_clients.Count == 0) { page.Add(new EmptyState(Ic.Inbox, "downloads.no_clients", "downloads.no_clients_text")); return; }

        // pause all (or resume all when everything stands): the one main action, the other and the old page behind the "⋮" (UI-30)
        var allPaused = _clients.Sum(client => client.QueueCount) > 0 && _clients.Sum(client => client.PausedCount) == _clients.Sum(client => client.QueueCount);
        var pause = new Button("downloads.pause_all", allPaused ? ButtonKind.Quiet : ButtonKind.Primary) { FormId = "queue-pause", IconName = Ic.Pause };
        var resume = new Button("downloads.resume_all", allPaused ? ButtonKind.Primary : ButtonKind.Quiet) { FormId = "queue-resume", IconName = DownloadViews.PlayIcon };
        page.Add(new ActionBar(null, null, allPaused ? resume : pause, allPaused ? pause : resume, new LinkButton(OldPage, "downloads.old_page", ButtonKind.Quiet)));

        page.Add(new Compose((ref Html h) => Tiles(ref h)));
        var here = _here;
        var clients = _clients;
        page.Add(new El(Tag.Div, new BlockTitle(new T("downloads.now")), new MoreLink(Queue, "downloads.overview.all_queue")).Class("dl-head"));
        page.Add(_open.Items.Count == 0 ? new EmptyState(Ic.Inbox, "downloads.empty", "downloads.empty_text") : DownloadCards.List(_open.Items, clients, here));
        page.Add(new PanelRow((2, new Compose((ref Html h) => SpeedPanel(ref h))), (1, new Compose((ref Html h) => WeekPanel(ref h)))));

        var recent = new Card("downloads.recent", _recent.Count == 0
            ? new EmptyState(Ic.Inbox, "downloads.history_empty", "downloads.history_empty_text")
            : new RowList([.. _recent.Select(item => Recent(item, here))])) { Flush = true, Action = new MoreLink(History, "downloads.overview.all_history") };
        if (_statistics is { } stats && stats.Tunnels.Any()) page.Add(new PanelRow((1, recent), (1, new Compose((ref Html h) => TunnelPanel(ref h, stats)))));
        else page.Add(recent);
        if (_statistics is { } space && space.Storages.Any(s => s.TotalBytes is > 0)) page.Add(new Compose((ref Html h) => StoragePanel(ref h, space)));
        // the two forms of pause all and resume all stand last: empty forms in the page's stack would each add a gap under the tabs (the owner, 21 Dec)
        foreach (var form in PauseForms(Overview, _client)) page.Add(form);
    }

    /// <summary>A finished or failed download: cover, title, what it was and when, its state; a failed one can be tried again.</summary>
    private static ListRow Recent(ActivityItemV1 item, string here)
    {
        var line = new Compose((ref Html h) =>
        {
            var parts = new List<string>(3);
            var what = DownloadCards.What(ref h, item);
            if (what.Length > 0) parts.Add(what);
            if (item.QualityKey is { Length: > 0 } quality) parts.Add(quality);
            if (item.SizeBytes is { } size) parts.Add(Fmt.Bytes(ref h, size));
            h.Text(string.Join(" · ", parts));
            if (item.FinishedAt is { } at) { if (parts.Count > 0) h.Text(" · "); h.Ago(new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc))); }
        });
        var cover = new Avatar(TitleOf(item)) { Square = true, Image = item.PosterUrl is { } poster && poster.StartsWith("/api/v1/covers/", StringComparison.Ordinal) ? poster : null };
        return new ListRow(cover, new Text(TitleOf(item)), line, new Compose((ref Html h) => DownloadPhases.Badge(ref h, item)))
        {
            Extra = item.CanRetry || item.CanRetryImport
                ? [new PostButton(History + "?id=" + Number(item.Id), "downloads.retry") { IconName = Ic.Refresh, IconOnly = true, Kind = ButtonKind.Quiet, Fields = [("do", item.CanRetry ? "retry" : "retry_import"), ("next", here)] }]
                : null,
        };
    }

    // ---- the tiles: the whole, then one per client ----

    private static string Say(ref Html h, string key, params (string Name, string Value)[] values)
    {
        var text = h.Plain(key);
        foreach (var (name, value) in values) text = text.Replace("{" + name + "}", value, StringComparison.Ordinal);
        return text;
    }

    /// <summary>
    /// The tiles: the whole, then one per client (the owner, 21 Dec: "tempo big"). Base's number tiles with their opt-in options: the white raised tile (<see cref="NumberStrip.Raised"/>),
    /// the small icon at the left and the way as a tag with an icon at the right in the first row (<see cref="NumberBox.ShowIcon"/>), the speed as the big number, the client's name, one line
    /// with the counts and a small graph of its speed over the last day (<see cref="NumberBox.Spark"/>). A client's tile filters the tables below; the chosen one leads back to all.
    /// </summary>
    private void Tiles(ref Html h)
    {
        var speed = _clients.Sum(client => client.BytesPerSecond);
        var remaining = _clients.Sum(client => client.RemainingBytes);
        var eta = speed > 0 && remaining > 0 ? Fmt.Duration(ref h, TimeSpan.FromSeconds(remaining / speed)) : h.Plain("downloads.eta_none");
        var series = _statistics?.Speeds.ToDictionary(x => x.Key, x => x.BytesPerSecond, StringComparer.OrdinalIgnoreCase) ?? [];
        var all = series.Count == 0 ? Steps([]) : Steps(Enumerable.Range(0, series.Values.Max(v => v.Length)).Select(k => series.Values.Sum(v => k < v.Length ? v[k] : 0)).ToArray());
        var boxes = new List<NumberBox>
        {
            new(Ic.Download, Fmt.Rate(ref h, speed), "downloads.tile.total", _client is null ? null : Overview)
            {
                ShowIcon = true, Sub = Say(ref h, "downloads.tile.total_sub", ("remaining", Fmt.Bytes(ref h, remaining)), ("eta", eta)),
                Spark = all, SparkLabel = h.Plain("downloads.chart.speed"),
            },
        };
        foreach (var client in _clients)
        {
            var key = ClientKey(client);
            var selected = string.Equals(key, _client, StringComparison.OrdinalIgnoreCase);
            var name = ClientName(ref h, client);
            var mark = PathOf(ref h, client, brief: true);
            var waiting = Math.Max(0, client.QueueCount - client.ActiveCount - client.PausedCount);
            var tagIcon = TagIcon(client, mark.Kind);
            boxes.Add(new NumberBox(ClientIcon(client), Fmt.Rate(ref h, client.BytesPerSecond), "", Address(Overview, selected ? null : key))
            {
                ShowIcon = true,
                LabelText = name,
                Badge = new Compose((ref Html w) => Badge.Text(ref w, mark.Text, KindName(mark.Kind), tagIcon)),
                Sub = Say(ref h, "downloads.tile.counts", ("active", client.ActiveCount.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("waiting", waiting.ToString(System.Globalization.CultureInfo.InvariantCulture))),
                Spark = Steps(series.TryGetValue(key, out var own) ? own : []),
                SparkLabel = name,
                Selected = selected,
                Cat = ClientColour(client),
            });
        }
        new NumberStrip("downloads.tiles", [.. boxes]) { Many = true, Raised = true }.Write(ref h);
    }

    // a day of 5-minute speeds as half-hour steps for a tile's small graph; every tile has one (the owner, 22 Dec): a client without a byte that day gets the flat line at 0
    private static double[] Steps(long[] values)
    {
        if (values.Length == 0) return new double[48];
        var steps = new double[(values.Length + 5) / 6];
        for (var k = 0; k < values.Length; k++) steps[k / 6] += values[k] / 6.0;
        return steps;
    }

    private static int ClientColour(DownloadClientV1 client) => client.DownloadClientKindId switch
    {
        DownloadClientKind.Usenet => 0,
        DownloadClientKind.Torrent => 6,
        DownloadClientKind.Direct => 4,
        _ => 1,
    };

    private static string ClientIcon(DownloadClientV1 client) => client.DownloadClientKindId switch
    {
        DownloadClientKind.Usenet => "cloud",
        DownloadClientKind.Torrent => Ic.Share,
        DownloadClientKind.Direct => Ic.Globe,
        _ => Ic.Download,
    };

    // the tag's icon says the way without its colour (UI-08): a shield for the VPN, a warning without a tunnel, a globe for direct
    private static string TagIcon(DownloadClientV1 client, BadgeKind kind) => kind switch
    {
        BadgeKind.Gone or BadgeKind.Danger => Ic.Alert,
        _ when client.NetworkPath is NetworkPathType.Vpn or NetworkPathType.Mixed => Ic.Shield,
        _ => Ic.Globe,
    };

    // ---- the graphs ----

    private void SpeedPanel(ref Html h)
    {
        // a client that did not move a byte in the day would only draw a flat layer: it is left out
        var speeds = _statistics?.Speeds.Where(s => s.PeakBytesPerSecond > 0).ToArray() ?? [];
        if (speeds.Length == 0) { Empty(ref h, "downloads.chart.speed", "downloads.chart.speed_empty"); return; }
        var stats = _statistics!;
        var zone = h.Context.Zone;
        var spec = h.Texts.Format;
        // a point is half an hour (six buckets of the service, averaged): 48 places are all the eye needs and keep the page small; the peak is read from the buckets
        const int Merge = 6;
        var buckets = speeds[0].BytesPerSecond.Length;
        var points = new ChartPoint[buckets / Merge];
        var peak = 0.0;
        var peakAt = 0;
        for (var i = 0; i < buckets; i++)
        {
            var sum = 0L;
            foreach (var s in speeds) sum += s.BytesPerSecond[i];
            if (sum > peak) { peak = sum; peakAt = i; }
        }
        for (var p = 0; p < points.Length; p++)
        {
            var values = new double[speeds.Length];
            for (var s = 0; s < speeds.Length; s++) values[s] = speeds[s].BytesPerSecond.Skip(p * Merge).Take(Merge).Average();
            points[p] = new ChartPoint(Clock(stats.SpeedStart, p * Merge, stats.BucketMinutes, zone), values);
        }
        var series = new ChartSeries[speeds.Length];
        for (var i = 0; i < speeds.Length; i++)
            series[i] = new ChartSeries(_clients.FirstOrDefault(client => ClientKey(client) == speeds[i].Key) is { } named ? ClientName(ref h, named) : speeds[i].Name, i);
        // the caption stands in the chart's head, at the right of its title
        new Chart("downloads-speed", series, points) { TitleKey = "downloads.chart.speed", Height = 170, Format = v => RateText(v, spec),
            Actions = new Muted(new Say("downloads.chart.speed_peak", ("peak", RateText(peak, spec)), ("time", Clock(stats.SpeedStart, peakAt, stats.BucketMinutes, zone)))) }.Write(ref h);
    }

    private static string Clock(DateTime start, int index, int bucketMinutes, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(start, DateTimeKind.Utc).AddMinutes(index * bucketMinutes), zone).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    private static string RateText(double value, FormatSpec spec)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        return new string(b[..Format.Rate(b, value, spec)]);
    }

    private static string BytesText(double value, FormatSpec spec)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        return new string(b[..Format.Bytes(b, (long)value, spec)]);
    }

    private void WeekPanel(ref Html h)
    {
        var days = _statistics?.Days.ToArray() ?? [];
        if (days.All(d => d.CompletedCount + d.FailedCount == 0)) { Empty(ref h, "downloads.chart.week", "downloads.chart.week_empty"); return; }
        var spec = h.Texts.Format;
        var points = days.Select(d => new ChartPoint("", [d.CompletedBytes]) { Day = d.Day }).ToArray();
        var completed = days.Sum(d => d.CompletedCount);
        var failed = days.Sum(d => d.FailedCount);
        var rate = completed + failed == 0 ? 0 : 100.0 * completed / (completed + failed);
        new Chart("downloads-week", [ChartSeries.Keyed("downloads.chart.loaded", 0)], points) { TitleKey = "downloads.chart.week", Height = 170, Kind = ChartKind.Bars, Format = v => BytesText(v, spec),
            Actions = new Muted(new Say("downloads.chart.week_sum", ("bytes", BytesText(days.Sum(d => d.CompletedBytes), spec)), ("rate", Fmt.Percent(ref h, rate / 100.0)), ("failed", failed.ToString(System.Globalization.CultureInfo.InvariantCulture)))) }.Write(ref h);
    }

    /// <summary>No chart without data (UI-29): a short sentence in its place.</summary>
    private static void Empty(ref Html h, string titleKey, string textKey) => new Card(titleKey, new Muted(textKey)).Write(ref h);

    // ---- the storages and the tunnels (the owner's; left out when there are none) ----

    private static string AreaKey(DownloadStorageArea area) => "downloads.area." + area.ToString().ToLowerInvariant();

    private static void StoragePanel(ref Html h, DownloadStatisticsV1 stats)
    {
        var meters = new List<IComponent>();
        foreach (var s in stats.Storages)
        {
            if (s.TotalBytes is not > 0 || s.FreeBytes is not { } free) continue;
            var total = s.TotalBytes.Value;
            var name = h.Plain(AreaKey(s.DownloadStorageAreaId)) + " · " + h.Plain(s.IsComplete ? "downloads.storage.complete" : "downloads.storage.incomplete") + " · " + s.Name;
            var low = free < (s.ReserveBytes ?? 0) || free * 10 < total;
            meters.Add(new Meter((double)(total - free), total) { LabelText = name, Text = Say(ref h, "downloads.storage.free", ("free", Fmt.Bytes(ref h, free)), ("total", Fmt.Bytes(ref h, total))), Tone = low ? "warn" : "" });
        }
        new Card("downloads.storage.title", [.. meters]).Write(ref h);
    }

    /// <summary>
    /// The VPN tunnels (the owner, 21 Dec: "flag with a graph"): per tunnel its exit country as a flag at the left, the name, one line with the country, how long it runs and what it moved
    /// (received and sent), its state at the right, and under it a small graph of what it moved in the last 24 hours (received and sent together, half-hour steps).
    /// </summary>
    private static void TunnelPanel(ref Html h, DownloadStatisticsV1 stats)
    {
        var rows = new List<IComponent>();
        foreach (var t in stats.Tunnels)
        {
            var (key, tone) = t.Phase switch
            {
                VpnTunnelPhase.Connected => ("vpn.phase.connected", "ok"),
                VpnTunnelPhase.Connecting => ("vpn.phase.connecting", "wait"),
                VpnTunnelPhase.Failed => ("vpn.phase.failed", "fail"),
                _ => ("vpn.phase.stopped", "paused"),
            };
            var country = t.ExitCountryCode is { Length: 2 } code ? code : null;
            var line = Say(ref h, "downloads.tunnel.line", ("uptime", t.UptimeSeconds is { } up ? Fmt.Duration(ref h, TimeSpan.FromSeconds(up)) : "–"),
                ("received", Fmt.Bytes(ref h, t.ReceivedBytes)), ("sent", Fmt.Bytes(ref h, t.SentBytes)));
            if (country is not null) line = country + " · " + line;
            var moved = TrafficSteps(t.Traffic);
            IComponent? lead = country is not null ? new Flag(country) { Width = 28 } : new Lead(Ic.Shield, null);
            rows.Add(new ListRow(lead, new Text(t.Name), new Text(line), new StateChip(key, tone))
            {
                Extra = moved.Any(v => v > 0) ? [new Spark(moved) { Label = Say(ref h, "downloads.tunnel.spark", ("name", t.Name)) }] : null,
            });
        }
        new Card("downloads.tunnel.title", new RowList([.. rows])) { Flush = true }.Write(ref h);
    }

    // what a tunnel moved per half hour of the last day: the 5-minute buckets (received and sent) added up in steps of six
    internal static double[] TrafficSteps(DownloadTrafficV1? traffic)
    {
        if (traffic is null) return [];
        var n = Math.Min(traffic.ReceivedBytes.Length, traffic.SentBytes.Length);
        var steps = new double[(n + 5) / 6];
        for (var k = 0; k < n; k++) steps[k / 6] += traffic.ReceivedBytes[k] + traffic.SentBytes[k];
        return steps;
    }
}
