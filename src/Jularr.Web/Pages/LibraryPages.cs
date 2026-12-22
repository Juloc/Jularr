using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Library.V1;
using Jularr.Backend.Service.Core;
using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>
/// Libraries: the figures (libraries, files, unidentified, the last scan) and one row per library root (name, type, storage and folder, titles, files linking to <see cref="LibraryFilesPage"/> for that library, size, what needs attention, last scan)
/// with a Scan button in the row (<see cref="LibraryScanPage"/>); while a scan runs the row says so and has no button. A phone row shows the files, the size and what needs attention under the name. The scan also shows in Activity. Live progress and the result on the row are a later step. Adding a library stays on the old host (a link).
/// The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
// two trips: the mapped account, the overview
[Page(Path, DownloadsPage.Permission), Budget(Trips = 4)]
public sealed class LibraryPage(BaseSessionBridge bridge, ReadLibraryOverviewV1 readOverview) : Page
{
    public const string Path = "/admin/libraries";
    public const string AddPage = "/Admin/Library";

    private IReadOnlyList<LibraryOverviewV1> _roots = [];
    private string _here = Path;

    public override async ValueTask Load(PageContext c)
    {
        _here = c.Here;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _roots = [.. await readOverview.ExecuteAsync<BaseDataList<LibraryOverviewV1>>(new ReadLibraryOverviewParametersV1(), c.Ct)];
    }

    public override void Define(PageBody page)
    {
        page.Title("library.title");
        page.Action(new LinkButton(AddPage, "library.add", ButtonKind.Quiet) { IconName = Ic.Plus });
        page.Action(new LinkButton(RenamePage.Path, "rename.link", ButtonKind.Quiet) { IconName = Ic.Edit });
        if (_roots.Count == 0) { page.Add(new EmptyState(Ic.Folder, "library.empty", "library.empty_text")); return; }

        var last = _roots.Max(root => root.LastScanAt);
        page.Add(new NumberTrio(
            new TrioItem(new Text(Number(_roots.Count)), new T("library.figure.libraries")),
            new TrioItem(new Text(Number(_roots.Sum(root => root.FileCount))), new T("library.figure.files"), LibraryFilesPage.Path),
            new TrioItem(new Text(Number(_roots.Sum(root => root.UnmatchedCount))), new T("library.figure.unidentified")),
            new TrioItem(new Compose((ref Html h) => { if (last is { } at) h.Ago(At(at)); else h.T("library.never"); }), new T("library.figure.scan"))));

        var here = _here;
        Column<LibraryOverviewV1>[] columns =
        [
            new("library.col.name", static (ref Html h, LibraryOverviewV1 r) => h.Text(r.Name)),
            new("library.col.type", static (ref Html h, LibraryOverviewV1 r) => Kind(ref h, r.MediaTypeId)) { From = ColumnFrom.M, PhoneHide = true },
            new("library.col.place", static (ref Html h, LibraryOverviewV1 r) => h.Text(r.StorageMountName + " / " + r.RelativePath)) { From = ColumnFrom.L, PhoneHide = true },
            new("library.col.titles", static (ref Html h, LibraryOverviewV1 r) => h.Text(Number(r.WorkCount))) { From = ColumnFrom.M, PhoneHide = true },
            new("library.col.files", static (ref Html h, LibraryOverviewV1 r) => { h.Open(Tag.A); h.Set(Attr.Href, LibraryFilesPage.Address(r.Id, "all", "", 1)); h.Text(Number(r.FileCount)); h.Close(Tag.A); }),
            new("library.col.size", static (ref Html h, LibraryOverviewV1 r) => h.Text(Fmt.Bytes(ref h, r.TotalBytes))) { From = ColumnFrom.M },
            new("library.col.attention", static (ref Html h, LibraryOverviewV1 r) => Attention(ref h, r)) { From = ColumnFrom.L, OwnLine = true },
            new("library.col.scanned", static (ref Html h, LibraryOverviewV1 r) => { if (r.LastScanAt is { } at) h.Ago(At(at)); else h.T("library.never"); }) { From = ColumnFrom.L, PhoneHide = true },
            new("library.col.scan", static (ref Html h, LibraryOverviewV1 r) => { if (r.IsScanning) new StateChip("library.scanning").Write(ref h); }) { State = true },
        ];
        // Scan stands in the row (the main action); while a scan runs the chip says so and there is no button
        page.Add(new Table<LibraryOverviewV1>(_roots, columns, "library.empty")
        {
            Explorer = true, Key = "libraries",
            Actions = (ref Html h, LibraryOverviewV1 r) =>
            {
                if (r.IsScanning) RowAction.Gap(ref h);
                else RowAction.Post(ref h, LibraryScanPage.Start, Number(r.Id), "", "library.scan", Ic.Refresh, RowKind.Main, "do", "scan", here);
            },
        });
    }

    private static DateTimeOffset At(DateTime time) => new(DateTime.SpecifyKind(time, DateTimeKind.Utc));

    internal static void Kind(ref Html h, MediaType type)
    {
        var key = DownloadViews.CategoryKey(type);
        if (h.TryT(key)) return;
        h.Text(type.ToString());
    }

    private static void Attention(ref Html h, LibraryOverviewV1 r)
    {
        if (r.MissingCount == 0 && r.UnmatchedCount == 0) { h.T("library.fine"); return; }
        if (r.MissingCount > 0) h.T("library.attention.missing", "count", Number(r.MissingCount));
        if (r.MissingCount > 0 && r.UnmatchedCount > 0) h.Text(" · ");
        if (r.UnmatchedCount > 0) h.T("library.attention.unidentified", "count", Number(r.UnmatchedCount));
    }
}

/// <summary>The post door of Scan: the scan of one library is queued (it runs in the background and shows in Activity), back to <see cref="LibraryPage"/> with "Scan started".</summary>
[Page(Start + "{id}", DownloadsPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class LibraryScanPage(BaseSessionBridge bridge, QueueLibraryScanV1 queue) : Page
{
    public const string Start = "/admin/libraries/scan/";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("library_not_found", "No such library."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        await queue.ExecuteAsync<QueueLibraryScanResultV1>(new LibraryRootParametersV1(id), default, c.Ct);
        return PageResult.Redirect(Back(form.Get("next"), LibraryPage.Path), "library.hint.scan_started");
    }

    public override void Define(PageBody page) { }
}

/// <summary>
/// All files: every stored file, 50 per page, with a search (path and title) and two rows of chips: the library (All and one per library) and the state (all, present, missing, without a work). A row shows the path, the library, the size,
/// the state and the work (a link to <see cref="WorkPage"/>). The list pages with a link to the next 50 (an endless list is missing in base); a size filter is a later step.
/// </summary>
// three trips: the mapped account, the libraries for the chips, the page of files
[Page(Path, DownloadsPage.Permission), Budget(Trips = 3)]
public sealed class LibraryFilesPage(BaseSessionBridge bridge, ReadLibraryOverviewV1 readOverview, ReadLibraryFilesV1 readFiles) : Page
{
    public const string Path = "/admin/libraries/files";
    private const int PageSize = 50;

    // the states in their order: the key in the address and in the texts
    private static readonly string[] States = ["all", "present", "missing", "nowork"];

    private IReadOnlyList<LibraryOverviewV1> _roots = [];
    private IReadOnlyList<LibraryFileDetailsV1> _files = [];
    private long? _root;
    private string _state = "all", _q = "";
    private int _number = 1;

    /// <summary>The address of a filter, search and page; what is unset is left out.</summary>
    public static string Address(long? root, string state, string q, int page)
    {
        var query = string.Join('&', new[]
        {
            root is { } id ? "root=" + Number(id) : null, state != "all" ? "state=" + state : null,
            q.Length > 0 ? "q=" + Uri.EscapeDataString(q) : null, page > 1 ? "page=" + page : null,
        }.OfType<string>());
        return query.Length == 0 ? Path : Path + "?" + query;
    }

    public override async ValueTask Load(PageContext c)
    {
        _state = States.Contains(c.Query("state")) ? c.Query("state")! : "all";
        _q = (c.Query("q") ?? "").Trim();
        if (_q.Length > 100) _q = _q[..100];
        _number = Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000);
        _root = long.TryParse(c.Query("root"), NumberStyles.None, CultureInfo.InvariantCulture, out var root) && root > 0 ? root : null;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _roots = [.. await readOverview.ExecuteAsync<BaseDataList<LibraryOverviewV1>>(new ReadLibraryOverviewParametersV1(), c.Ct)];
        var parameters = new ReadLibraryFilesParametersV1(_root, _state == "nowork", _number, PageSize, _q.Length == 0 ? null : _q, _state switch { "present" => 1, "missing" => 2, _ => 0 });
        _files = (await readFiles.ExecuteAsync<PageResult<LibraryFileDetailsV1>>(parameters, c.Ct)).Items;
    }

    public override void Define(PageBody page)
    {
        page.Title("library.files.title");
        page.Back(LibraryPage.Path);
        var libraries = new List<Chip> { new(Address(null, _state, _q, 1), "library.files.all", _root is null) };
        libraries.AddRange(_roots.Select(root => new Chip(Address(root.Id, _state, _q, 1), null, _root == root.Id, root.Name)));
        var keep = new List<(string, string)>();
        if (_root is { } kept) keep.Add(("root", Number(kept)));
        if (_state != "all") keep.Add(("state", _state));
        page.Add(new Toolbar("library.files.bar", Path) { SearchPlaceholderKey = "library.files.search", SearchValue = _q, Keep = keep });
        page.Add(new Chips("library.files.library", [.. libraries]));
        page.Add(new Chips("library.files.state", [.. States.Select(state => new Chip(Address(_root, state, _q, 1), "library.files.state." + state, state == _state))]));

        Column<LibraryFileDetailsV1>[] columns =
        [
            new("library.col.path", static (ref Html h, LibraryFileDetailsV1 f) => h.Text(f.RelativePath)),
            new("library.col.library", static (ref Html h, LibraryFileDetailsV1 f) => h.Text(f.LibraryRootName)) { From = ColumnFrom.M },
            new("library.col.size", static (ref Html h, LibraryFileDetailsV1 f) => h.Text(Fmt.Bytes(ref h, f.SizeBytes))) { From = ColumnFrom.M },
            new("library.col.state", static (ref Html h, LibraryFileDetailsV1 f) =>
            {
                if (f.MissingSince is null) new StateChip("library.files.state.present", "ok").Write(ref h);
                else new StateChip("library.files.state.missing", "fail").Write(ref h);
            }) { State = true },
            new("library.col.work", static (ref Html h, LibraryFileDetailsV1 f) =>
            {
                if (f.WorkId is { } id) { h.Open(Tag.A); h.Set(Attr.Href, WorkPage.Path + Number(id)); h.Text(f.WorkTitle ?? ""); h.Close(Tag.A); }
                else h.T("library.files.nowork");
            }) { From = ColumnFrom.M },
        ];
        page.Add(new Table<LibraryFileDetailsV1>(_files, columns, "library.files.empty") { Explorer = true, Key = "library-files" });
        page.Add(new Pager(_files.Count == PageSize ? Address(_root, _state, _q, _number + 1) : null));
    }
}
