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
/// Rename: the kept rename plan of all libraries as one list that scrolls on (<see cref="RenameMorePart"/>): per file its library, its path and the path it becomes. A note says when the plan read the files; "Plan again" builds it anew
/// (<see cref="RenamePlanPage"/>), "Naming rules" leads to the naming page of the old host. "Apply" in the dock leads to the question (<see cref="RenameApplyPage"/>). The backend applies only the whole plan (it is refused when it changed
/// since it was shown), so the rows have no tick and the changed part of a name is not marked (base has no marked text span): old and new path stand plainly.
/// The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
// the mapped account, one page of the kept plan (four trips)
[Page(Path, DownloadsPage.Permission), Budget(Trips = 4)]
public sealed class RenamePage(BaseSessionBridge bridge, ReadLibraryRenamesV1 read) : Page
{
    public const string Path = "/admin/libraries/rename";
    public const string NamingPage = "/Admin/Instance/Naming";
    internal const int PageSize = 50;

    private LibraryRenamePlanV1? _plan;

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _plan = await read.ExecuteAsync<LibraryRenamePlanV1>(new ReadLibraryRenamesParametersV1(1, PageSize), c.Ct);
    }

    public override void Define(PageBody page)
    {
        page.Title("rename.title");
        page.Back(LibraryPage.Path);
        page.Action(new LinkButton(NamingPage, "rename.rules", ButtonKind.Quiet) { IconName = Ic.Edit });
        var plan = _plan!;
        var built = plan.BuiltAt;
        page.Add(Notice.Info(new Compose((ref Html h) =>
        {
            if (built is { } at) { h.T("rename.built"); h.Text(" "); h.Ago(new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc))); }
            else h.T("rename.pending");
        })));
        page.Add(new PostButton(RenamePlanPage.Start, "rename.plan_again") { Kind = ButtonKind.Tonal, Mini = false, IconName = Ic.Refresh });
        if (plan.Items.Count == 0) { if (built is not null) page.Add(new EmptyState(Ic.Check, "rename.empty", "rename.empty_text")); return; }
        page.Add(new Notice(NoticeKind.Warn, new Say("rename.warn", ("count", Number(plan.Total)))));
        var more = plan.Items.Count == PageSize;
        page.Add(new Card(null, new RowList(plan.Items.Select(Row)), new Pager(more ? RenameMorePart.Address(2, false) : null) { Part = more ? RenameMorePart.Address(2, true) : null }) { Flush = true });
        page.Add(new ActionBar(null, null, new LinkButton(RenameApplyPage.Address(plan.Fingerprint, plan.Total), "rename.apply", ButtonKind.Primary) { IconName = Ic.Check }));
    }

    internal static IComponent Row(LibraryRenameV1 item) => new Compose((ref Html h) =>
    {
        // the name now with what goes marked, and under it the new name with what comes marked (base's InlineChange; owner: the changed part is highlighted)
        var title = new InlineChange(item.RelativePath, item.TargetPath) { ShowOld = true };
        var line = new Compose((ref Html w) => { w.T("rename.becomes", ("library", item.LibraryRootName)); w.Text(" "); new InlineChange(item.RelativePath, item.TargetPath).Write(ref w); });
        new ListRow(null, title, line).Write(ref h);
    });
}

/// <summary>The next files of the plan of <see cref="RenamePage"/>, as one list with the rows and the next pager.</summary>
[Part(Route, DownloadsPage.Permission), Budget(Trips = 4)]
public sealed class RenameMorePart(BaseSessionBridge bridge, ReadLibraryRenamesV1 read) : Part
{
    public const string Route = "/admin/libraries/rename-more";

    private LibraryRenamePlanV1? _plan;
    private int _number = 2;

    internal static string Address(int page, bool part) => (part ? Route : RenamePage.Path) + "?page=" + Number(page);

    public override async ValueTask Load(PageContext c)
    {
        _number = Math.Clamp(c.QueryInt("page") ?? 2, 2, 100000);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _plan = await read.ExecuteAsync<LibraryRenamePlanV1>(new ReadLibraryRenamesParametersV1(_number, RenamePage.PageSize), c.Ct);
    }

    public override IComponent Define()
    {
        var items = _plan!.Items;
        var more = items.Count == RenamePage.PageSize;
        return new RowList([.. items.Select(RenamePage.Row), new Pager(more ? Address(_number + 1, false) : null) { Part = more ? Address(_number + 1, true) : null }]);
    }
}

/// <summary>The post door of "Plan again": the plan of all libraries is built anew from the files as they are now, back to <see cref="RenamePage"/>.</summary>
[Page(Start, DownloadsPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class RenamePlanPage(BaseSessionBridge bridge, BuildLibraryRenamePlanV1 build) : Page
{
    public const string Start = "/admin/libraries/rename/plan";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var built = await build.ExecuteAsync<LibraryRenamePlanBuiltV1>(new LibraryRenamesParametersV1(), default, c.Ct);
        return PageResult.Redirect(RenamePage.Path, "rename.hint.planned", [("count", (int)built.Total)]);
    }

    public override void Define(PageBody page) { }
}

/// <summary>The question before the plan is applied (files move on the storage): a get shows it with the plan's fingerprint and size from the address, a post applies exactly that plan (the service refuses it when the plan changed since) and goes back to <see cref="RenamePage"/>.</summary>
[Page(Start, DownloadsPage.Permission, MaxBody = 4096)]
public sealed class RenameApplyPage(BaseSessionBridge bridge, ApplyLibraryRenamesV1 apply) : Page
{
    public const string Start = "/admin/libraries/rename/apply";

    internal static string Address(string fingerprint, long count) => Start + "?fingerprint=" + Uri.EscapeDataString(fingerprint) + "&count=" + Number(count);

    private string _fingerprint = "";
    private long _count;

    // a fingerprint is a short hex text
    private static bool Valid(string? text) => text is { Length: > 0 and <= 64 } && text.All(char.IsAsciiHexDigit);

    public override ValueTask Load(PageContext c)
    {
        _fingerprint = c.Query("fingerprint") ?? "";
        _count = long.TryParse(c.Query("count"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;
        if (!Valid(_fingerprint)) c.Fail(Error.Invalid("invalid", "The address could not be read."));
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var fingerprint = form.Get("fingerprint");
        if (!Valid(fingerprint)) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        ApplyLibraryRenamesResultV1 result;
        try { result = await apply.ExecuteAsync<ApplyLibraryRenamesResultV1>(new LibraryRenamesParametersV1(), new ApplyLibraryRenamesDataV1(fingerprint!), c.Ct); }
        catch (DataValidationException) { return PageResult.Redirect(RenamePage.Path, "rename.hint.changed"); }
        return PageResult.Redirect(RenamePage.Path, "rename.hint.applied", [("renamed", result.RenamedCount), ("skipped", result.SkippedCount)]);
    }

    public override void Define(PageBody page) =>
        page.Title("rename.apply_title").AddDialog(new ConfirmDialog("rename.apply_title", [new Muted(new Say("rename.apply_text", ("count", Number(_count))))], "rename.apply_go", Start, RenamePage.Path, danger: false, icon: Ic.Check, problem: Form.Problem)
        {
            Fields = [new HiddenField("fingerprint", _fingerprint)]
        });
}
