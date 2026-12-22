using System.Security;
using Base.Core;
using Base.Ui;
using Jularr.Backend.Data.Admin.System.V1;
using Jularr.Backend.Service.Admin.System.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// Performance, read-only and in plain words (the chief's choice of 2026-12-20 in docs/plans/admin-pages.md): the processor and memory now (memory against the most the process may use), the last 24 hours of both as one chart, and the slowest pages ("slow pages", not budgets).
/// It needs the Diagnostics module: the backend refuses without it and the page then says the module is off and links to Features. The data comes from <see cref="ReadResourceSamplesV1"/> and <see cref="ReadServiceTimingsV1"/>,
/// called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
// two trips: the mapped account, the two reads (they only copy memory)
[Page(Path, DownloadsPage.Permission), Budget(Trips = 2)]
public sealed class PerformancePage(BaseSessionBridge bridge, ReadResourceSamplesV1 readResources, ReadServiceTimingsV1 readTimings) : Page
{
    public const string Path = SystemViews.Performance;

    // the table lists at most this many pages; one chart point stands for this many one-minute samples (24 hours become 48 points)
    internal const int MaxPages = 25, SamplesPerPoint = 30;

    private ResourceHistoryV1? _resources;
    private ServiceTimingsV1? _timings;
    private bool _off;

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            _resources = await readResources.ExecuteAsync<ResourceHistoryV1>(new ReadPerformanceParametersV1(), c.Ct);
            _timings = await readTimings.ExecuteAsync<ServiceTimingsV1>(new ReadPerformanceParametersV1(), c.Ct);
        }
        catch (SecurityException) { _off = true; /* the Diagnostics module is off */ }
    }

    public override void Define(PageBody page)
    {
        page.Title("performance.title");
        page.Add(SystemViews.MaintenanceTabs(Path));
        if (_off) { page.Add(new EmptyState(Ic.Activity, "performance.off", "performance.off_text", SystemViews.Features, "performance.off_action", Ic.Right)); return; }
        if (_resources is not { } resources || _timings is not { } timings) return;

        var latest = resources.Samples.Count > 0 ? resources.Samples[^1] : null;
        var allowed = resources.AvailableMemoryBytes;
        page.Add(new Card(null,
            new NumberTrio(
                new TrioItem(latest is null ? new Text("–") : new Compose((ref Html h) => { h.Num((double)latest.ProcessorPercent, 1); h.Text(" %"); }), new T("performance.processor")),
                new TrioItem(latest is null ? new Text("–") : new Compose((ref Html h) => h.Bytes(latest.MemoryBytes)), new T("performance.memory")),
                new TrioItem(new Compose((ref Html h) => h.Bytes(allowed)), new T("performance.allowed"))),
            latest is null ? new Muted("performance.no_samples") : new Meter((double)latest.MemoryBytes, allowed) { LabelKey = "performance.memory_share" }));

        page.Add(new Card(null, new Compose((ref Html h) => HistoryChart(ref h, resources))));

        page.Add(new Card("performance.slow", new Table<ServiceTimingV1>([.. timings.Pages.Take(MaxPages)], PageColumns, "performance.slow_empty") { LabelKey = "performance.slow" }) { Flush = true });
    }

    private static readonly Column<ServiceTimingV1>[] PageColumns =
    [
        new("performance.col.page", static (ref Html h, ServiceTimingV1 r) => PageName(ref h, r.Service)),
        new("performance.col.count", static (ref Html h, ServiceTimingV1 r) => h.Num(r.Count)) { End = true, Width = ColumnWidth.Narrow },
        new("performance.col.typical", static (ref Html h, ServiceTimingV1 r) => Millis(ref h, r.AverageMilliseconds)) { End = true, Width = ColumnWidth.Narrow },
        new("performance.col.slowest", static (ref Html h, ServiceTimingV1 r) => Millis(ref h, r.MaximumMilliseconds)) { End = true, Width = ColumnWidth.Narrow },
    ];

    private static void Millis(ref Html h, int ms) { h.Num(ms); h.Text(" ms"); }

    // plain words where a text exists ("performance.name." and the key in lower case with its signs as dots), else the key itself
    private static void PageName(ref Html h, string service)
    {
        var key = NameKey(service);
        if (h.Texts.Has(key)) h.T(key); else h.Text(service);
    }

    public static string NameKey(string service) =>
        "performance.name." + string.Join('.', new string([.. service.ToLowerInvariant().Select(ch => char.IsAsciiLetterOrDigit(ch) ? ch : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    // processor and memory (as a share of what is allowed) are both percent, so one chart holds the two lines; network traffic has no maximum, so its line is the share of the busiest minute of the 24 hours, named with that peak
    internal static void HistoryChart(ref Html h, ResourceHistoryV1 resources)
    {
        var samples = resources.Samples;
        var zone = h.Context.Zone;
        var allowed = Math.Max(1, resources.AvailableMemoryBytes);
        var peak = samples.Max(s => s.NetworkBytesPerSecond) ?? 0;
        var points = new List<ChartPoint>();
        for (var from = 0; from < samples.Count; from += SamplesPerPoint)
        {
            var group = samples.Skip(from).Take(SamplesPerPoint).ToArray();
            var at = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(group[0].At, DateTimeKind.Utc), zone).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            double[] values = [group.Average(s => (double)s.ProcessorPercent), Math.Min(100, group.Average(s => s.MemoryBytes) * 100.0 / allowed)];
            if (peak > 0) values = [.. values, group.Where(s => s.NetworkBytesPerSecond is not null).Select(s => s.NetworkBytesPerSecond!.Value * 100.0 / peak).DefaultIfEmpty(0).Average()];
            points.Add(new ChartPoint(at, values));
        }
        List<ChartSeries> series = [ChartSeries.Keyed("performance.processor", 0), ChartSeries.Keyed("performance.memory_share", 1)];
        if (peak > 0) series.Add(new ChartSeries(h.Plain("performance.network") + " · " + Fmt.Rate(ref h, peak), 2));
        new Chart("performance-history", series, points)
        {
            TitleKey = "performance.history", Kind = ChartKind.Lines, Format = v => v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " %",
            Empty = new Muted("performance.no_samples"),
        }.Write(ref h);
    }
}
