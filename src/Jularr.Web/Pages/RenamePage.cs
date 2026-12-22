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
/// (<see cref="RenamePlanPage"/>), "Naming rules" leads to the naming page of the old host. "Apply" in the dock leads to the question (<see cref="RenameApplyPage"/>). Every row has a tick (all on, as in <see cref="ImportListPage"/>); the dock's "Apply" sends the form of ticks to the question, which names how many files will move
/// and posts the UNTICKED ids to the service (small for a long plan), still guarded by the whole plan's fingerprint (it is refused when the plan changed since it was shown).
/// The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
// the mapped account, one page of the kept plan (four trips)
[Page(Path, DownloadsPage.Permission), Budget(Trips = 4)]
public sealed class RenamePage(BaseSessionBridge bridge, ReadLibraryRenamesV1 read) : Page
{
    public const string Path = "/admin/libraries/rename";
    public const string NamingPage = "/Admin/Instance/Naming";
    internal const int PageSize = 50;
    internal const string TickForm = "rename-ticks";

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
        page.Action(new PostButton(RenamePlanPage.Start, "rename.plan_again") { Kind = ButtonKind.Quiet, Mini = false, IconName = Ic.Refresh });
        var plan = _plan!;
        var built = plan.BuiltAt;
        page.Add(Notice.Info(new Compose((ref Html h) =>
        {
            if (built is { } at) { h.T("rename.built"); h.Text(" "); h.Ago(new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc))); }
            else h.T("rename.pending");
        })));
        if (plan.Items.Count == 0) { if (built is not null) page.Add(new EmptyState(Ic.Check, "rename.empty", "rename.empty_text")); return; }
        page.Add(new Notice(NoticeKind.Warn, new Say("rename.warn", ("count", Number(plan.Total)))));
        var more = plan.Items.Count == PageSize;
        // the ticks are one form: the dock's button sends it to the question (step "ask"), with every listed row's id and the ticked ones
        page.Add(new Form(RenameApplyPage.Start,
            new HiddenField("step", "ask"), new HiddenField("fingerprint", plan.Fingerprint), new HiddenField("count", Number(plan.Total)),
            new Card(null, new RowList(plan.Items.Select(Row)), new Pager(more ? RenameMorePart.Address(2, false) : null) { Part = more ? RenameMorePart.Address(2, true) : null }) { Flush = true }) { Id = TickForm });
        page.Add(new ActionBar(null, null, new Button("rename.apply", ButtonKind.Primary) { FormId = TickForm, IconName = Ic.Check }));
    }

    internal static IComponent Row(LibraryRenameV1 item) => new Compose((ref Html h) =>
    {
        // the name now with what goes marked, and under it the new name with what comes marked (base's InlineChange; owner: the changed part is highlighted)
        var id = Number(item.StoredFileId);
        var title = new Compose((ref Html t) =>
        {
            new HiddenField("all", id).Write(ref t);
            t.Open(Tag.Label); t.Class("check"u8);
            t.Open(Tag.Input); t.Set(Attr.Type, "checkbox"); t.Set(Attr.NameOf, "pick"); t.Set(Attr.Value, id); t.AttrT(Attr.AriaLabel, "rename.tick"); t.Flag(Attr.Checked);
            t.Open(Tag.Span); new InlineChange(item.RelativePath, item.TargetPath) { ShowOld = true }.Write(ref t); t.Close(Tag.Span);
            t.Close(Tag.Label);
        });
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

/// <summary>The question before the plan is applied (files move on the storage): a get shows it with the plan's fingerprint and size from the address, a post from the tick form (step "ask") shows the question for the ticked rows, a post of the question applies that plan without the unticked ids (the service refuses it when the plan changed since) and goes back to <see cref="RenamePage"/>.</summary>
[Page(Start, DownloadsPage.Permission, MaxBody = 262144)]
public sealed class RenameApplyPage(BaseSessionBridge bridge, ApplyLibraryRenamesV1 apply) : Page
{
    public const string Start = "/admin/libraries/rename/apply";

    internal static string Address(string fingerprint, long count) => Start + "?fingerprint=" + Uri.EscapeDataString(fingerprint) + "&count=" + Number(count);

    private string _fingerprint = "";
    private long _count;
    private string _skip = "";   // the unticked ids, comma separated

    // a fingerprint is a short hex text
    private static bool Valid(string? text) => text is { Length: > 0 and <= 64 } && text.All(char.IsAsciiHexDigit);

    public override ValueTask Load(PageContext c)
    {
        _fingerprint = c.Query("fingerprint") ?? "";
        _count = long.TryParse(c.Query("count"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;
        if (!Valid(_fingerprint)) c.Fail(Error.Invalid("invalid", "The address could not be read."));
        return ValueTask.CompletedTask;
    }

    private static long[] Ids(IEnumerable<string> texts) => [.. texts.SelectMany(t => t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .Select(t => long.TryParse(t, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 0).Where(n => n > 0).Distinct()];

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var fingerprint = form.Get("fingerprint");
        if (!Valid(fingerprint)) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        if (form.Get("step") == "ask")
        {
            // the tick form: what is listed but not ticked stays; the rows not yet scrolled in are on
            var ticked = Ids(form.GetAll("pick")).ToHashSet();
            var left = Ids(form.GetAll("all")).Where(id => !ticked.Contains(id)).ToArray();
            _fingerprint = fingerprint!;
            _skip = string.Join(',', left);
            _count = Math.Max(0, (long.TryParse(form.Get("count"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var total) ? total : 0) - left.Length);
            return PageResult.Render();
        }

        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        ApplyLibraryRenamesResultV1 result;
        try { result = await apply.ExecuteAsync<ApplyLibraryRenamesResultV1>(new LibraryRenamesParametersV1(), new ApplyLibraryRenamesDataV1(fingerprint!, null, Ids(form.GetAll("skip")) is { Length: > 0 } left ? left : null), c.Ct); }
        catch (DataValidationException) { return PageResult.Redirect(RenamePage.Path, "rename.hint.changed"); }
        return PageResult.Redirect(RenamePage.Path, "rename.hint.applied", [("renamed", result.RenamedCount), ("skipped", result.SkippedCount)]);
    }

    public override void Define(PageBody page) =>
        page.Title("rename.apply_title").AddDialog(new ConfirmDialog("rename.apply_title", [new Muted(new Say("rename.apply_text", ("count", Number(_count))))], "rename.apply_go", Start, RenamePage.Path, danger: false, icon: Ic.Check, problem: Form.Problem)
        {
            Fields = [new HiddenField("fingerprint", _fingerprint), new HiddenField("skip", _skip)]
        });
}
