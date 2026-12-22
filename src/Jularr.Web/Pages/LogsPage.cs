using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Instance.V1;
using Jularr.Backend.Data.Admin.System.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Instance;
using Jularr.Backend.Service.Admin.Instance.V1;
using Jularr.Backend.Service.Admin.System.V1;
using Jularr.Backend.Service.Core;
using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>
/// Logs, under Maintenance: Jularr's messages, newest first, from the backend's <see cref="ReadLogsV1"/> as the account the base admin maps to (<see cref="BaseSessionBridge"/>): what happened to the media (Media), background jobs that failed (Jobs)
/// and, only with the Diagnostics module, the application's own warnings and errors (Application). A search field, a chip row for the level (All, Errors, Warnings, Info) and one for the source; a row is a fold card (its head: the message, the source,
/// the level and the age) that opens to the full message with its kind and cause. 50 rows per page; the pager loads the next rows in place through <see cref="LogsMorePart"/> (the plain link of the next page works without script).
/// </summary>
// four trips: the base session's account lookup, the mapped account, the modules, the page of messages
[Page(Path, DownloadsPage.Permission), Budget(Trips = 4)]
public sealed class LogsPage(BaseSessionBridge bridge, ReadInstanceModulesV1 readModules, ReadLogsV1 readLogs) : Page
{
    public const string Path = "/maintenance/logs";
    internal const int PageSize = 50;
    private const string ListId = "logs-list";

    // the filters in their order: the key in the address and in the texts, and the value of the service (null is All)
    internal static readonly (string Key, LogLevelType? Level)[] Levels = [("all", null), ("error", LogLevelType.Error), ("warning", LogLevelType.Warning), ("info", LogLevelType.Info)];
    internal static readonly (string Key, LogSourceType? Source)[] Sources = [("all", null), ("media", LogSourceType.Activity), ("jobs", LogSourceType.Job), ("application", LogSourceType.Application)];

    private IReadOnlyList<LogEntryV1> _items = [];
    private string _level = "all", _source = "all", _search = "";
    private int _number = 1;
    private bool _diagnostics;

    /// <summary>The address of a filter and page; the plain view is the bare address. <paramref name="root"/> is the page's own or the part's.</summary>
    internal static string Address(string root, string level, string source, string search, int page)
    {
        var query = string.Join('&', new[]
        {
            level == "all" ? null : "level=" + level, source == "all" ? null : "source=" + source,
            search.Length == 0 ? null : "q=" + Uri.EscapeDataString(search), page > 1 ? "page=" + page : null,
        }.OfType<string>());
        return query.Length == 0 ? root : root + "?" + query;
    }

    /// <summary>The filters of the address, made sane: an unknown word is All, the search is cut at 100 characters.</summary>
    internal static (string Level, string Source, string Search, int Page) Read(PageContext c)
    {
        var search = (c.Query("q") ?? "").Trim();
        return (Levels.Any(x => x.Key == c.Query("level")) ? c.Query("level")! : "all", Sources.Any(x => x.Key == c.Query("source")) ? c.Query("source")! : "all",
            search.Length > 100 ? search[..100] : search, Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000));
    }

    internal static async Task<IReadOnlyList<LogEntryV1>> ReadAsync(ReadLogsV1 read, string level, string source, string search, int page, CancellationToken ct) =>
        (await read.ExecuteAsync<PageResult<LogEntryV1>>(new ReadLogsParametersV1(Levels.First(x => x.Key == level).Level, Sources.First(x => x.Key == source).Source, search.Length == 0 ? null : search, page, PageSize), ct)).Items;

    public override async ValueTask Load(PageContext c)
    {
        (_level, _source, _search, _number) = Read(c);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _diagnostics = (await readModules.ExecuteAsync<BaseDataList<InstanceModuleDetailsV1>>(new ReadInstanceModulesParametersV1(), c.Ct)).Any(m => m.Key == "Diagnostics" && m.IsEnabled);
        // Application messages are only read with the Diagnostics module, as on the old page
        if (_source == "application" && !_diagnostics) _source = "all";
        _items = await ReadAsync(readLogs, _level, _source, _search, _number, c.Ct);
    }

    public override void Define(PageBody page)
    {
        page.Title("logs.title");
        var keep = new List<(string, string)>();
        if (_level != "all") keep.Add(("level", _level));
        if (_source != "all") keep.Add(("source", _source));
        page.Add(new Toolbar("logs.search", Path) { SearchValue = _search, SearchPlaceholderKey = "logs.search", Keep = keep });
        page.Add(new Chips("logs.levels", [.. Levels.Select(x => new Chip(Address(Path, x.Key, _source, _search, 1), "logs.level." + x.Key, x.Key == _level))]));
        page.Add(new Chips("logs.sources", [.. Sources.Where(x => x.Key != "application" || _diagnostics).Select(x => new Chip(Address(Path, _level, x.Key, _search, 1), "logs.source." + x.Key, x.Key == _source))]));
        if (_items.Count == 0) { page.Add(new EmptyState(Ic.List, "logs.empty", "logs.empty_text")); return; }
        page.Add(new El(Tag.Div, _items.Select(Row).ToArray()).Class("stack").Set(Attr.Id, ListId));
        page.Add(Next(_items.Count, _level, _source, _search, _number));
    }

    /// <summary>The pager after a page: the plain link of the next page, and the part that loads it in place. Null when this page was the last.</summary>
    internal static Pager Next(int count, string level, string source, string search, int page) =>
        new(count == PageSize ? Address(Path, level, source, search, page + 1) : null) { Part = Address(LogsMorePart.Route, level, source, search, page + 1), Into = ListId };

    // ---- a row ----

    internal static IComponent Row(LogEntryV1 entry)
    {
        var source = Sources.First(x => x.Source == entry.Source).Key;
        var level = Levels.First(x => x.Level == entry.Level).Key;
        var at = new DateTimeOffset(DateTime.SpecifyKind(entry.At, DateTimeKind.Utc));
        var tone = entry.Level switch { LogLevelType.Error => "fail", LogLevelType.Warning => "wait", _ => "ok" };
        var head = new Compose((ref Html h) => { new StateChip("logs.level." + level, tone).Write(ref h); h.Text(" "); h.Ago(at); });
        return new Compose((ref Html h) =>
        {
            // a failed job's message is its error key and its origin the job key, a media event's origin is its kind: words for both
            string message = entry.Message, origin = entry.Origin ?? "";
            string? name = null, cause = null;
            var unknown = false;
            if (entry.Source == LogSourceType.Job)
            {
                var words = Words(ref h, "logs.error.", entry.Message);
                unknown = words is null;
                message = words ?? h.Plain("logs.error.unknown");
                name = Words(ref h, "activity.job.", origin);
                if (entry.Detail is { Length: > 0 } detail) cause = OneLine(Words(ref h, "logs.error.", detail) ?? detail);
            }
            else if (entry.Source == LogSourceType.Activity) name = Words(ref h, "logs.event.", origin);

            // the second line of the row: source, job name or event, cause; an application row keeps its source alone
            var second = string.Join(" · ", new[] { h.Plain("logs.source." + source), name, cause }.OfType<string>());
            var full = new Compose((ref Html f) =>
            {
                f.Open(Tag.P); f.Text(message); f.Close(Tag.P);
                // an error without words keeps the backend's key here, so it can still be looked up
                if (unknown) { f.Open(Tag.P); f.Class("muted"u8); f.Text(entry.Message); f.Close(Tag.P); }
                f.Open(Tag.P); f.Class("muted"u8); f.Text(name ?? origin); f.Close(Tag.P);
                if (entry.Detail is { Length: > 0 } whole) { f.Open(Tag.P); f.Class("muted"u8); f.Text(whole); f.Close(Tag.P); }
            });
            new FoldCard("", full) { TitleText = Short(message), SubText = second, Values = head }.Write(ref h);
        });
    }

    /// <summary>The text of a raw key (lower-case, underscores as dashes, after <paramref name="prefix"/>), or null when the host has none.</summary>
    private static string? Words(ref Html h, string prefix, string raw)
    {
        var key = prefix + raw.ToLowerInvariant().Replace('_', '-');
        return h.Texts.Has(key) ? h.Plain(key) : null;
    }

    private static string OneLine(string cause)
    {
        var line = cause.AsSpan().Trim();
        var end = line.IndexOfAny('\r', '\n');
        if (end >= 0) line = line[..end];
        return line.Length > 90 ? string.Concat(line[..90], "…") : line.ToString();
    }

    private static string Short(string message) => message.Length > 160 ? message[..160] + "…" : message;
}

/// <summary>The next rows of the log list for its pager: one div of fold cards and the next pager, for the same level, source and search (the part of <see cref="LogsPage"/>).</summary>
[Part(Route, DownloadsPage.Permission), Budget(Trips = 4)]
public sealed class LogsMorePart(BaseSessionBridge bridge, ReadLogsV1 readLogs) : Part
{
    public const string Route = "/maintenance/logs/more";

    private IReadOnlyList<LogEntryV1> _items = [];
    private string _level = "all", _source = "all", _search = "";
    private int _number = 2;

    public override async ValueTask Load(PageContext c)
    {
        (_level, _source, _search, _number) = LogsPage.Read(c);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _items = await LogsPage.ReadAsync(readLogs, _level, _source, _search, _number, c.Ct);
    }

    public override IComponent Define() => new El(Tag.Div, [.. _items.Select(LogsPage.Row), LogsPage.Next(_items.Count, _level, _source, _search, _number)]).Class("stack");
}
