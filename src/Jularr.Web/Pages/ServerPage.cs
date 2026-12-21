using System.Reflection;
using Base.Core;
using Base.Ui;
using Jularr.Backend.Data.Admin.System.V1;
using Jularr.Backend.Service.Admin.System.V1;
using Jularr.Backend.Service.Core;
using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>
/// Server: what the installation is, read-only (the chief's choice of 2026-12-20 in docs/plans/admin-pages.md): version, database size, queued and failed tasks, profiles, catalogue titles, storage offline and the last backup, each figure a link to
/// the page that acts on it; the tools Jularr runs, where a missing one says what to do; the library's size per media type. The Dashboard shows what happens now; this page shows what the installation is.
/// The data comes from <see cref="ReadSystemHealthV1"/> (stored state only, nothing is checked live), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
// two trips: the mapped account, the health
[Page(Path, DownloadsPage.Permission), Budget(Trips = 2)]
public sealed class ServerPage(BaseSessionBridge bridge, ReadSystemHealthV1 read) : Page
{
    public const string Path = SystemViews.Server;

    // the release's version (the image build sets it from the tag); a build outside a release reports 1.0.0
    private static readonly string Version = typeof(ServerPage).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "";

    private SystemHealthV1? _health;

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _health = await read.ExecuteAsync<SystemHealthV1>(new ReadSystemHealthParametersV1(), c.Ct);
    }

    public override void Define(PageBody page)
    {
        page.Title("server.title");
        page.Add(SystemViews.MaintenanceTabs(Path));
        if (_health is not { } health) return;
        page.Add(new Card(null, new Facts(
            ("server.version", new Text(Version)),
            ("server.database", new Compose((ref Html h) => h.Bytes(health.DatabaseBytes))),
            ("server.queued", Linked(ActivityPage.Path, (ref Html h) => h.Num(health.QueuedOperations))),
            ("server.failed", Linked(ActivityPage.Path, (ref Html h) => h.Num(health.FailedOperations))),
            ("server.profiles", Linked("/people", (ref Html h) => h.Num(health.Profiles))),
            ("server.catalog", Linked("/Admin/Catalog", (ref Html h) =>
            {
                if (health.CatalogCountedAt is { } at) { h.Num(health.CatalogWorks); h.Text(" · "); h.T("server.counted_at", ("date", h.StampText(Stamp(at)))); }
                else h.T("server.counting");
            })),
            ("server.storage_offline", Linked("/Admin/Storage", (ref Html h) => h.Num(health.StorageOffline))),
            ("server.last_backup", Linked(SystemViews.Backup, (ref Html h) =>
            {
                if (health.LastBackupAt is { } at) h.Text(h.StampText(Stamp(at))); else h.T("server.never");
            })))));

        var tools = health.Tools.Select(tool => (IComponent)new ListRow(new Lead(tool.IsAvailable ? Ic.Check : Ic.Alert, tool.IsAvailable ? "ok" : "warn"), new T("server.tool." + tool.Key.ToLowerInvariant()),
            tool.IsAvailable ? null : new T("server.tool_fix." + tool.Key.ToLowerInvariant()),
            new StateChip(tool.IsAvailable ? "server.tool_ready" : "server.tool_missing", tool.IsAvailable ? "ok" : "warn"))).ToArray();
        page.Add(new Card("server.tools", new RowList(tools)) { Flush = true });

        if (health.Library.Count == 0) { page.Add(new Card("server.library", new Muted("server.library_empty"))); return; }
        page.Add(new Card("server.library", new Table<MediaTypeCountV1>(health.Library, LibraryColumns, "server.library_empty") { LabelKey = "server.library" }) { Flush = true });
    }

    private static readonly Column<MediaTypeCountV1>[] LibraryColumns =
    [
        new("server.col.media", static (ref Html h, MediaTypeCountV1 r) => RequestRulesPage.MediaName(ref h, r.MediaTypeId.ToString())),
        new("server.col.titles", static (ref Html h, MediaTypeCountV1 r) => h.Num(r.Count)) { End = true, Width = ColumnWidth.Narrow },
        new("server.col.size", static (ref Html h, MediaTypeCountV1 r) => h.Bytes(r.Bytes)) { End = true, Width = ColumnWidth.Narrow },
    ];

    // the backend's times are UTC
    private static DateTimeOffset Stamp(DateTime at) => new(DateTime.SpecifyKind(at, DateTimeKind.Utc));

    private static Compose Linked(string href, WriteInto write) => new((ref Html h) =>
    {
        h.Open(Tag.A); h.Set(Attr.Href, href); write(ref h); h.Close(Tag.A);
    });
}
