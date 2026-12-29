using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Admin.Wanted.V1;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Admin.Wanted.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>The addresses and the small rules the work page and its post doors share. Unit 0 in an address is the title itself.</summary>
internal static class WorkActions
{
    public static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
    public static string MonitorStart(long work) => "/works/" + Id(work) + "/monitor/";
    public static string SearchStart(long work) => "/works/" + Id(work) + "/search/";
    public static string DeleteStart(long work) => "/works/" + Id(work) + "/delete/";

    public static string FindStart(long work) => "/works/" + Id(work) + "/find/";

    /// <summary>The work page with the fold of one season open (0: the page as it comes).</summary>
    public static string Back(long work, long open) => WorkPage.Path + Id(work) + (open > 0 ? "?open=" + Id(open) : "");

    /// <summary>The manual search of a wanted title (<see cref="ManualSearchPage"/>), for the whole title, a season or an episode.</summary>
    public static string OldSearch(long wantedItem, int? season = null, int? episode = null) => ManualSearchPage.AddressOf(wantedItem)
        + (season is null && episode is null ? "" : "?" + string.Join('&', new[] { season is { } s ? "parentUnitNumber=" + s.ToString(CultureInfo.InvariantCulture) : null, episode is { } e ? "unitNumber=" + e.ToString(CultureInfo.InvariantCulture) : null }.OfType<string>()));

    public static int? Whole(decimal number) => number == decimal.Truncate(number) && number is >= 0 and <= int.MaxValue ? (int)number : null;

    /// <summary>The season whose fold holds a unit: the season itself, or the parent of an episode (0: none).</summary>
    public static long OpenOf(WorkManagementV1 work, long unitId) =>
        work.Units.FirstOrDefault(unit => unit.Id == unitId) is { } found ? found.WorkUnitTypeId == WorkUnitType.Season ? found.Id : found.ParentWorkUnitId ?? 0 : 0;

    public static bool TryIds(PageContext c, out long work, out long unit)
    {
        unit = 0;
        return long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out work) && work > 0
            && long.TryParse(c.Route("unit"), NumberStyles.None, CultureInfo.InvariantCulture, out unit);
    }

    /// <summary>The files a unit holds, for the question before they go: a unit's own, or for a season those of its episodes.</summary>
    public static WorkManagementFileV1[] FilesOf(WorkManagementV1 work, WorkManagementUnitV1 unit)
    {
        var ids = unit.WorkUnitTypeId == WorkUnitType.Season ? work.Units.Where(u => u.ParentWorkUnitId == unit.Id).Select(u => u.Id).ToHashSet() : [unit.Id];
        return [.. work.Files.Where(file => !file.IsMissing && file.WorkUnitIds.Any(ids.Contains))];
    }
}

/// <summary>The way from a unit (0: the title) to its manual search (<see cref="ManualSearchPage"/>), which is asked by the numbers of the season and the episode.</summary>
[Budget(Calls = 2, Trips = 8)]
[Page("/works/{id}/find/{unit}", WorkPage.Permission)]
public sealed class WorkFindPage(BaseSessionBridge bridge, ReadWorkManagementV1 read) : Page
{
    public override async ValueTask Load(PageContext c)
    {
        if (!WorkActions.TryIds(c, out var id, out var unit)) { c.Fail(Error.NotFound("work_not_found", "No such title.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        WorkManagementV1 work;
        try { work = await read.ExecuteAsync<WorkManagementV1>(new WorkParametersV1(id), c.Ct); }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("work_not_found", "No such title.")); return; }
        if (work.WantedItemId is not { } wanted) { c.Fail(Error.NotFound("wanted_not_found", "The title is not wanted.")); return; }
        var found = work.Units.FirstOrDefault(x => x.Id == unit);
        if (unit != 0 && found is null) { c.Fail(Error.NotFound("work_not_found", "No such part.")); return; }
        var parent = work.Units.FirstOrDefault(x => x.Id == found?.ParentWorkUnitId);
        var (season, episode) = found is null ? (null, null) : found.WorkUnitTypeId == WorkUnitType.Season ? (WorkActions.Whole(found.Number), (int?)null) : (parent is null ? null : WorkActions.Whole(parent.Number), WorkActions.Whole(found.Number));
        c.Redirect(WorkActions.OldSearch(wanted, season, episode));
    }

    public override void Define(PageBody page) => page.Title("manual.title");
}

/// <summary>The monitored switch of the work page: the title (unit 0) or one unit (an episode, a season, a volume), then back to the page with the same fold open. Posts <c>active</c> = 1 or 0.</summary>
[Budget(Calls = 4, Trips = 12)]
[Page("/works/{id}/monitor/{unit}", WorkPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class WorkMonitorPage(BaseSessionBridge bridge, ReadWorkManagementV1 read, ReadWantedItemV1 readWanted, UpdateWantedV1 updateWanted, StartWorkMonitoringV1 start, UpdateWantedUnitV1 updateUnit) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!WorkActions.TryIds(c, out var id, out var unit) || id <= 0) return PageResult.Fail(Error.NotFound("work_not_found", "No such title."));
        var on = form.Get("active") == "1";
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        WorkManagementV1 work;
        try { work = await read.ExecuteAsync<WorkManagementV1>(new WorkParametersV1(id), c.Ct); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("work_not_found", "No such title.")); }
        if (unit == 0)
        {
            if (work.WantedItemId is not { } wanted)
            {
                if (!on || work.MediaTypeId == MediaType.Game) return PageResult.Fail(Error.Invalid("invalid", "The title is not wanted."));
                await start.ExecuteAsync<UpdateResult>(new WorkParametersV1(id), default, c.Ct);
            }
            else
            {
                var current = await readWanted.ExecuteAsync<WantedDetailsV1>(new WantedItemParametersV1(wanted), c.Ct);
                await updateWanted.ExecuteAsync<UpdateResult>(new UpdateWantedParametersV1(current.Id), new UpdateWantedDataV1(!on, current.Version, current.AcquisitionProfileId, current.LibraryRootId), c.Ct);
            }
        }
        else
        {
            if (work.WantedItemId is not { } wanted || work.Units.All(u => u.Id != unit)) return PageResult.Fail(Error.NotFound("unit_not_found", "No such unit."));
            await updateUnit.ExecuteAsync<UpdateResult>(new WantedUnitParametersV1(wanted, unit), new UpdateWantedUnitDataV1(on), c.Ct);
        }

        return PageResult.Redirect(WorkActions.Back(id, WorkActions.OpenOf(work, unit)), on ? "work.hint.monitor_on" : "work.hint.monitor_off");
    }

    public override void Define(PageBody page) { }
}

/// <summary>The automatic search of the work page: the title (unit 0, queued as a search run like the old page), a season or an episode (searched at once). Back to the page with the same fold open.</summary>
[Budget(Calls = 4, Trips = 12)]
[Page("/works/{id}/search/{unit}", WorkPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class WorkSearchPage(BaseSessionBridge bridge, ReadWorkManagementV1 read, SearchWantedAutomaticallyV1 automatic, QueueWorksSearchV1 queue) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!WorkActions.TryIds(c, out var id, out var unit) || id <= 0) return PageResult.Fail(Error.NotFound("work_not_found", "No such title."));
        // the title's own page asks for the search too and gets the person back
        var back = RequestChecks.LocalOrNull(form.Get("back"));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        WorkManagementV1 work;
        try { work = await read.ExecuteAsync<WorkManagementV1>(new WorkParametersV1(id), c.Ct); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("work_not_found", "No such title.")); }
        if (work.WantedItemId is not { } wanted) return PageResult.Fail(Error.Invalid("invalid", "The title is not wanted."));
        if (unit == 0)
        {
            // a title with nothing left to search (nothing monitored, nothing missing) is not an error
            try { await queue.ExecuteAsync<SearchRunQueuedV1>(new WorksBulkParametersV1(), new QueueWorksSearchDataV1([id]), c.Ct); }
            catch (DataValidationException) { return PageResult.Redirect(back ?? WorkActions.Back(id, 0), "work.hint.nothing"); }
        }
        else
        {
            var target = work.Units.FirstOrDefault(u => u.Id == unit);
            var parent = target?.ParentWorkUnitId is { } parentId ? work.Units.FirstOrDefault(u => u.Id == parentId) : null;
            var data = target switch
            {
                { WorkUnitTypeId: WorkUnitType.Season } when WorkActions.Whole(target.Number) is { } season => new SearchWantedDataV1(season),
                { WorkUnitTypeId: WorkUnitType.Episode } when parent is not null && WorkActions.Whole(parent.Number) is { } season && WorkActions.Whole(target.Number) is { } episode => new SearchWantedDataV1(season, episode),
                _ => null,
            };
            if (data is null) return PageResult.Fail(Error.NotFound("unit_not_found", "No such unit."));
            await automatic.ExecuteAsync<AutomaticSearchResultV1>(new WantedItemParametersV1(wanted), data, c.Ct);
        }

        return PageResult.Redirect(back ?? WorkActions.Back(id, WorkActions.OpenOf(work, unit)), "work.hint.search");
    }

    public override void Define(PageBody page) { }
}

/// <summary>The question before the files of an episode or a season are deleted (DIALOG-01): what goes (name, file count, size). The post deletes them, then back to the work page.</summary>
[Budget(Calls = 2, Trips = 10)]
[Page("/works/{id}/delete/{unit}", WorkPage.Permission, MaxBody = 1024)]
public sealed class WorkDeleteFilesPage(BaseSessionBridge bridge, ReadWorkManagementV1 read, DeleteWorkUnitFilesV1 delete) : Page
{
    private long _id, _unit, _open;
    private WorkManagementUnitV1? _target;
    private int _count;
    private long _bytes;

    public override async ValueTask Load(PageContext c)
    {
        if (c.Request.Method == "POST") return;
        if (!WorkActions.TryIds(c, out _id, out _unit) || _id <= 0 || _unit <= 0) { c.Fail(Error.NotFound("work_not_found", "No such title.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            var work = await read.ExecuteAsync<WorkManagementV1>(new WorkParametersV1(_id), c.Ct);
            _target = work.Units.FirstOrDefault(u => u.Id == _unit && u.WorkUnitTypeId is WorkUnitType.Season or WorkUnitType.Episode or WorkUnitType.Volume);
            if (_target is null) { c.Fail(Error.NotFound("unit_not_found", "No such unit.")); return; }
            var files = WorkActions.FilesOf(work, _target);
            _count = files.Length;
            _bytes = files.Sum(file => file.SizeBytes);
            _open = WorkActions.OpenOf(work, _unit);
        }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("work_not_found", "No such title.")); }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!WorkActions.TryIds(c, out var id, out var unit) || id <= 0 || unit <= 0) return PageResult.Fail(Error.NotFound("work_not_found", "No such title."));
        var open = long.TryParse(form.Get("open"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var result = await delete.ExecuteAsync<DeleteLibraryFilesResultV1>(new WorkUnitParametersV1(id, unit), default, c.Ct);
        return PageResult.Redirect(WorkActions.Back(id, open), result.KeptCount > 0 ? "work.hint.kept" : "work.hint.deleted");
    }

    public override void Define(PageBody page)
    {
        if (_target is not { } target) { page.Title("work.delete"); return; }
        var name = target.WorkUnitTypeId == WorkUnitType.Season ? (target.Number == 0 ? "S0" : "S" + target.Number.ToString("0.###", CultureInfo.InvariantCulture)) : target.Number.ToString("0.###", CultureInfo.InvariantCulture) + (target.Title is { Length: > 0 } t ? " · " + t : "");
        var question = new Compose((ref Html h) => h.T("work.delete.text", ("name", name), ("count", _count.ToString(CultureInfo.InvariantCulture)), ("size", Fmt.Bytes(ref h, _bytes))));
        page.Title("work.delete").AddDialog(new ConfirmDialog("work.delete", [new Muted(question)], "work.delete",
            WorkActions.DeleteStart(_id) + WorkActions.Id(_unit), WorkActions.Back(_id, _open), icon: Ic.Trash) { Fields = [new HiddenField("open", WorkActions.Id(_open))] });
    }
}

/// <summary>Reads the metadata of the title again from its providers, then back to the work page.</summary>
[Budget(Calls = 4, Trips = 40)]
[Page("/works/{id}/refresh", WorkPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class WorkRefreshPage(BaseSessionBridge bridge, RefreshWorkMetadataV1 refresh) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!WorkRemovePage.TryId(c, out var id)) return PageResult.Fail(Error.NotFound("work_not_found", "No such title."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await refresh.ExecuteAsync<WorkDetailsV1>(new WorkParametersV1(id), default, c.Ct); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("work_not_found", "No such title.")); }
        return PageResult.Redirect(WorkActions.Back(id, 0), "work.hint.refreshed");
    }

    public override void Define(PageBody page) { }
}

/// <summary>The question before a title leaves the library: what it holds, whether its files go too and whether it is remembered so that a request does not bring it back. Then the list of the titles.</summary>
[Budget(Calls = 2, Trips = 30)]
[Page("/works/{id}/remove", WorkPage.Permission, MaxBody = 1024)]
public sealed class WorkRemovePage(BaseSessionBridge bridge, ReadWorkManagementV1 read, DeleteWorkV1 delete) : Page
{
    private const string Files = "files", Exclude = "exclude";
    private WorkManagementV1? _work;

    public static string AddressOf(long work) => WorkPage.Path + WorkActions.Id(work) + "/remove";

    internal static bool TryId(PageContext c, out long id) => long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;

    public override async ValueTask Load(PageContext c)
    {
        if (c.Request.Method == "POST") return;
        if (!TryId(c, out var id)) { c.Fail(Error.NotFound("work_not_found", "No such title.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _work = await read.ExecuteAsync<WorkManagementV1>(new WorkParametersV1(id), c.Ct); }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("work_not_found", "No such title.")); }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!TryId(c, out var id)) return PageResult.Fail(Error.NotFound("work_not_found", "No such title."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await delete.ExecuteAsync<UpdateResult>(new WorkParametersV1(id), new DeleteWorkDataV1(form.Get(Files) == "1", form.Get(Exclude) == "1"), c.Ct); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("work_not_found", "No such title.")); }
        catch (DataValidationException problem) when (problem.Code == "download_active") { return PageResult.Redirect(WorkActions.Back(id, 0), "work.hint.remove_busy"); }
        catch (DataValidationException) { return PageResult.Redirect(WorkActions.Back(id, 0), "work.hint.remove_stays"); }
        return PageResult.Redirect("/works", "work.hint.removed");
    }

    public override void Define(PageBody page)
    {
        page.Title("work.remove.title");
        if (_work is not { } work) return;
        var question = new Compose((ref Html h) => h.T("work.remove.text", ("name", work.CanonicalTitle), ("count", work.Files.Count(file => !file.IsMissing).ToString(CultureInfo.InvariantCulture)), ("size", Fmt.Bytes(ref h, work.OnDiskBytes))));
        page.AddDialog(new ConfirmDialog("work.remove.title", [new Muted(question)], "work.remove", AddressOf(work.Id), WorkActions.Back(work.Id, 0))
        {
            Fields = [new FormSwitch(Files, "work.remove.files", FormState.Empty), new FormSwitch(Exclude, "work.remove.exclude", FormState.Empty)],
        });
    }
}
