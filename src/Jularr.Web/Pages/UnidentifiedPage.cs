using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Service.Admin.Library.V1;
using Jularr.Backend.Service.Core;
using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>
/// Unidentified (de "Nicht erkannt"): the library files that belong to no work, a slim list under Works, 25 per page. Per row the file name with its folder, the library, the size, present or missing, the suggested work (a link to its page when the service
/// knows one, else the suggested title as text), present or missing as a chip under the name, and Assign as a link button on the row. The data is <see cref="ReadLibraryFilesV1"/> (only unmatched files), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>). Assign links to the old host's assign for that file
/// until the shared title search exists (the next step); nothing is changed here.
/// </summary>
// four trips: the mapped account, the module check and the page of files (as measured)
[Page(Path, WorkPage.Permission), Budget(Trips = 4)]
public sealed class UnidentifiedPage(BaseSessionBridge bridge, ReadLibraryFilesV1 readFiles) : Page
{
    public const string Path = "/works/unidentified";

    /// <summary>The old host's assign for one file (its inline form and the title search).</summary>
    public const string OldAssign = "/Admin/Library/Unmatched?find=";

    private const int PageSize = 25;

    private IReadOnlyList<LibraryFileDetailsV1> _items = [];
    private int _number = 1;
    private bool _off;

    /// <summary>The address of a page: page 1 is the bare address.</summary>
    public static string Address(int page) => page > 1 ? Path + "?page=" + page : Path;

    public override async ValueTask Load(PageContext c)
    {
        _number = Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _items = (await readFiles.ExecuteAsync<PageResult<LibraryFileDetailsV1>>(new ReadLibraryFilesParametersV1(null, true, _number, PageSize), c.Ct)).Items; }
        catch (System.Security.SecurityException) { _off = true; /* the Library module is off */ }
    }

    public override void Define(PageBody page)
    {
        page.Title("unidentified.title");
        if (_off) { page.Add(new EmptyState(Ic.Inbox, "unidentified.off", "unidentified.off_text")); return; }
        if (_items.Count == 0) { page.Add(new EmptyState(Ic.Check, "unidentified.empty", "unidentified.empty_text")); return; }
        var rows = _items.Select(item => (IComponent)new Compose((ref Html h) => Row(ref h, item))).ToArray();
        page.Add(new Card(null, new RowList(rows)) { Flush = true });
        page.Add(new Pager(_items.Count == PageSize ? Address(_number + 1) : null));
    }

    private static void Row(ref Html h, LibraryFileDetailsV1 item)
    {
        var path = item.RelativePath;
        var cut = path.LastIndexOf('/');
        var name = cut < 0 ? path : path[(cut + 1)..];
        var title = new Compose((ref Html w) => w.Text(name));
        var line = new Compose((ref Html w) =>
        {
            if (cut > 0) { w.Text(path[..cut]); w.Text(" · "); }
            w.Text(item.LibraryRootName); w.Text(" · "); w.Text(Fmt.Bytes(ref w, item.SizeBytes));
            if (item.SuggestedTitle.Length == 0 && item.SuggestedWorkId is null) return;
            w.Text(" · "); w.T("unidentified.suggested"); w.Text(" ");
            if (item.SuggestedWorkId is { } id) { w.Open(Tag.A); w.Set(Attr.Href, "/works/" + Number(id)); w.Text(item.SuggestedTitle); w.Close(Tag.A); }
            else w.Text(item.SuggestedTitle);
        });
        var state = item.MissingSince is null ? new StateChip("unidentified.present", "ok") : new StateChip("unidentified.missing", "fail");
        var assign = new LinkButton(OldAssign + Number(item.Id), "unidentified.assign", ButtonKind.Quiet) { Mini = true };
        new ListRow(null, title, line, assign) { Extra = [state] }.Write(ref h);
    }
}
