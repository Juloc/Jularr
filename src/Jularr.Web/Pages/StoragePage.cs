using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Admin.Storage.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Storage;
using Jularr.Backend.Service.Admin.Library.V1;
using Jularr.Backend.Service.Admin.Storage.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>What lives on the storage connections, read from the services the backend already has (libraries, the download folders, the recycle bin). A part whose module is off or whose right is missing is left out (nothing is guessed).
/// Backups and the folders of a download connection are not named here: the backend does not offer them to read; deleting still refuses a connection they use.</summary>
internal sealed class StorageUses
{
    private IReadOnlyList<LibraryRootDetailsV1> _roots = [];
    private IReadOnlyList<DownloadStorageSettingsV1> _areas = [];
    private long? _recycle;

    public static async Task<StorageUses> LoadAsync(ReadLibraryRootsV1 readRoots, ReadDownloadStorageSettingsV1 readAreas, ReadReplacementSettingsV1 readRecycle, CancellationToken ct)
    {
        var uses = new StorageUses();
        try { uses._roots = (await readRoots.ExecuteAsync<PageResult<LibraryRootDetailsV1>>(new ReadLibraryRootsParametersV1(null, 1, 100), ct)).Items; }
        catch (System.Security.SecurityException) { }
        var areas = new List<DownloadStorageSettingsV1>();
        try
        {
            foreach (var area in Enum.GetValues<DownloadStorageArea>()) areas.Add(await readAreas.ExecuteAsync<DownloadStorageSettingsV1>(new DownloadStorageParametersV1(area), ct));
        }
        catch (System.Security.SecurityException) { areas.Clear(); }

        uses._areas = areas;
        try { uses._recycle = (await readRecycle.ExecuteAsync<ReplacementSettingsV1>(new ReplacementSettingsParametersV1(), ct)).RecycleStorageMountId; }
        catch (System.Security.SecurityException) { }
        return uses;
    }

    public IReadOnlyList<string> Libraries(long mountId) => [.. _roots.Where(root => root.StorageMountId == mountId).Select(root => root.Name)];

    public IReadOnlyList<DownloadStorageArea> DownloadAreas(long mountId) =>
        [.. _areas.Where(area => area.IncompleteStorageMountId == mountId || area.CompleteStorageMountId == mountId).Select(area => area.DownloadStorageAreaId)];

    public bool Recycle(long mountId) => _recycle == mountId;

    public bool Any(long mountId) => Libraries(mountId).Count > 0 || DownloadAreas(mountId).Count > 0 || Recycle(mountId);

    /// <summary>The lines "Libraries: ..." as links to where they are kept; written into a line of a card or a question.</summary>
    public void Write(ref Html h, long mountId, bool links)
    {
        var libraries = Libraries(mountId);
        var areas = DownloadAreas(mountId);
        var first = true;
        if (libraries.Count > 0) { Line(ref h, ref first, links ? LibraryPage.Path : null, h.Plain("storage.uses.libraries") + ": " + string.Join(", ", libraries)); }
        if (areas.Count > 0)
        {
            var names = new List<string>();
            foreach (var area in areas) names.Add(h.Plain("downloads.area." + area.ToString().ToLowerInvariant()));
            Line(ref h, ref first, links ? StoragePage.DownloadFolders : null, h.Plain("storage.uses.downloads") + ": " + string.Join(", ", names));
        }

        if (Recycle(mountId)) Line(ref h, ref first, links ? StoragePage.RecycleBin : null, h.Plain("storage.uses.recycle"));
    }

    private static void Line(ref Html h, ref bool first, string? href, string text)
    {
        if (!first) h.Text(" · ");
        first = false;
        if (href is null) { h.Text(text); return; }
        h.Open(Tag.A); h.Set(Attr.Href, href); h.Text(text); h.Close(Tag.A);
    }
}

/// <summary>
/// Storage: the storage connections as one card each (<c>/admin/storage</c>): the name and where it points, the state (reachable, asleep, unreachable) when Jularr last looked, the free space as a meter with figures, and what lives on it (libraries, download folders,
/// the recycle bin) with links there; "Check" looks at the connection now and "Wake" (where the connection has a device to wake) sends the wake packet, both as post doors. "Edit" and "Add connection" lead to <see cref="StorageEditPage"/>; "Remove" asks first
/// (<see cref="StorageDeletePage"/>). Libraries are still created under Library. The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
[Page(Path, DownloadsPage.Permission), Budget(Trips = 6)]
public sealed class StoragePage(BaseSessionBridge bridge, ReadStorageMountsV1 read, ReadLibraryRootsV1 readRoots, ReadDownloadStorageSettingsV1 readAreas, ReadReplacementSettingsV1 readRecycle) : Page
{
    public const string Path = "/admin/storage";
    internal const string OldPage = "/Admin/Storage";
    internal const string AddPage = StorageEditPage.New + "?protocol=smb";
    internal const string DownloadFolders = "/Admin/DownloadStorage";
    internal const string RecycleBin = "/Admin/Library/Versions";
    internal const int PageSize = 25;

    /// <summary>The old detail page: paths on the connection, the Docker volume lines and the NAS's own administration live there until they move.</summary>
    internal static string EditPage(long id) => OldPage + "?storageMountId=" + id.ToString(CultureInfo.InvariantCulture);

    private IReadOnlyList<StorageMountDetailsV1> _mounts = [];
    private StorageUses _uses = null!;
    private int _number = 1;

    public override async ValueTask Load(PageContext c)
    {
        _number = Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _mounts = (await read.ExecuteAsync<PageResult<StorageMountDetailsV1>>(new ReadStorageMountsParametersV1(_number, PageSize), c.Ct)).Items;
        _uses = await StorageUses.LoadAsync(readRoots, readAreas, readRecycle, c.Ct);
    }

    public override void Define(PageBody page)
    {
        page.Title("storage.title");
        page.Action(new LinkButton(AddPage, "storage.add", ButtonKind.Primary) { IconName = Ic.Plus });
        if (_mounts.Count == 0) { page.Add(new EmptyState(Ic.Disk, "storage.empty", "storage.empty_text")); return; }
        foreach (var mount in _mounts) page.Add(MountCard(mount));
        page.Add(new Pager(_mounts.Count == PageSize ? (Path + "?page=" + (_number + 1).ToString(CultureInfo.InvariantCulture)) : null));
    }

    private static (string Chip, string Key) StateOf(StorageMountDetailsV1 mount) => mount.StorageHealthTypeId switch
    {
        StorageHealthType.Online => ("ok", "storage.state.online"),
        StorageHealthType.Sleeping => ("paused", "storage.state.asleep"),
        StorageHealthType.Offline or StorageHealthType.Error => ("fail", "storage.state.unreachable"),
        _ => ("paused", "storage.state.unknown"),
    };

    internal static string Problem(string code) => code is "permission_denied" or "probe_timeout" or "storage_not_mounted" or "storage_mount_changed" ? code : "storage_unavailable";

    private IComponent MountCard(StorageMountDetailsV1 mount)
    {
        var (chip, stateKey) = StateOf(mount);
        var id = mount.Id.ToString(CultureInfo.InvariantCulture);
        var sub = new Compose((ref Html h) =>
        {
            h.T("storage.protocol." + mount.StorageProtocolTypeId.ToString().ToLowerInvariant());
            h.Text(" · " + (mount.Host is null ? mount.SharePath : mount.Host + mount.SharePath));
        });

        var extra = new List<IComponent>();
        if (mount.StorageHealthTypeId == StorageHealthType.Online && mount.TotalBytes is > 0 && mount.FreeBytes is { } free)
        {
            var total = mount.TotalBytes.Value;
            extra.Add(new Compose((ref Html h) => new Meter((double)(total - free), total)
            {
                LabelKey = "storage.space_label",
                Text = h.Plain("storage.free").Replace("{free}", Fmt.Bytes(ref h, free), StringComparison.Ordinal).Replace("{total}", Fmt.Bytes(ref h, total), StringComparison.Ordinal),
                Tone = free * 10 < total ? "warn" : "",
            }.Write(ref h)));
        }
        else
        {
            // not reachable: the reason instead of an old measurement
            extra.Add(new Muted(new Compose((ref Html h) =>
            {
                if (mount.StorageHealthTypeId is not null && mount.DiagnosticCode is { } code) h.T("storage.problem." + Problem(code)); else h.T("storage.no_space");
            })));
        }

        extra.Add(new Muted(new Compose((ref Html h) =>
        {
            if (_uses.Any(mount.Id)) { h.T("storage.uses"); h.Text(" "); _uses.Write(ref h, mount.Id, links: true); }
            else h.T("storage.uses_none");
            if (mount.CheckedAt is { } at) { h.Text(" · "); h.T("storage.checked"); h.Text(" "); h.Ago(new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc))); }
        })));

        extra.Add(new Compose((ref Html h) =>
        {
            PostButton.Write(ref h, Path + "/" + id + "/check", "storage.check", ButtonKind.Quiet, Ic.Refresh);
            if (mount.WakeMacAddress is not null) PostButton.Write(ref h, Path + "/" + id + "/wake", "storage.wake", ButtonKind.Quiet, Ic.Bolt);
            new LinkButton(StorageEditPage.Address(mount.Id), "common.edit", ButtonKind.Quiet) { IconName = Ic.Edit, Mini = true }.Write(ref h);
            new LinkButton(StorageDeletePage.Address(mount.Id), "storage.remove", ButtonKind.QuietDanger) { IconName = Ic.Trash, Mini = true }.Write(ref h);
        }));

        var row = new ListRow(new Lead(Ic.Disk, "accent"), new Text(mount.Name), sub, new StateChip(stateKey, chip)) { Extra = extra };
        return new Card(null, new RowList(row)) { Flush = true };
    }
}

/// <summary>The post door of "Check": Jularr looks at the connection now (the same check the background does), then back to <see cref="StoragePage"/>. An unreachable connection is a result, not an error: the card shows it.</summary>
[Page(StoragePage.Path + "/{id}/check", DownloadsPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class StorageCheckPage(BaseSessionBridge bridge, CheckStorageMountV1 check) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("storage_not_found", "No such connection."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await check.ExecuteAsync<StorageMountStatusV1>(new StorageMountParametersV1(id), default(NoData), c.Ct); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("storage_not_found", "No such connection.")); }
        return PageResult.Redirect(StoragePage.Path, "storage.hint.checked");
    }

    public override void Define(PageBody page) { }
}

/// <summary>The post door of "Wake": the wake packet goes to the device of the connection (the backend refuses a connection without one), then back to <see cref="StoragePage"/>.</summary>
[Page(StoragePage.Path + "/{id}/wake", DownloadsPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class StorageWakePage(BaseSessionBridge bridge, WakeStorageMountV1 wake) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("storage_not_found", "No such connection."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await wake.ExecuteAsync<UpdateResult>(new StorageMountParametersV1(id), default(NoData), c.Ct); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("storage_not_found", "No such connection.")); }
        catch (DataValidationException) { return PageResult.Fail(Error.Invalid("storage_no_wake", "This connection has no device to wake.")); }
        return PageResult.Redirect(StoragePage.Path, "storage.hint.woken");
    }

    public override void Define(PageBody page) { }
}

/// <summary>
/// The question before a connection is removed (<c>/admin/storage/{id}/delete</c>, DIALOG-01). While a library, a download folder or the recycle bin still uses it, the page names what and offers no button (the backend refuses a used connection too, and its answer is shown if
/// something it knows of is not named here); only an unused connection can be removed. Removing a connection never touches the files on it.
/// </summary>
[Page(StoragePage.Path + "/{id}/delete", DownloadsPage.Permission, MaxBody = 1024), Budget(Trips = 8)]
public sealed class StorageDeletePage(BaseSessionBridge bridge, ReadStorageMountV1 readMount, ReadLibraryRootsV1 readRoots, ReadDownloadStorageSettingsV1 readAreas, ReadReplacementSettingsV1 readRecycle, RemoveStorageMountV1 remove) : Page
{
    internal static string Address(long id) => StoragePage.Path + "/" + id.ToString(CultureInfo.InvariantCulture) + "/delete";

    private StorageMountDetailsV1? _mount;
    private StorageUses _uses = null!;

    public override async ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) { c.Fail(Error.NotFound("storage_not_found", "No such connection.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _mount = await readMount.ExecuteAsync<StorageMountDetailsV1>(new StorageMountParametersV1(id), c.Ct); }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("storage_not_found", "No such connection.")); return; }
        _uses = await StorageUses.LoadAsync(readRoots, readAreas, readRecycle, c.Ct);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("storage_not_found", "No such connection."));
        if (!long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await remove.ExecuteAsync<UpdateResult>(new StorageMountParametersV1(id), new RemoveStorageMountDataV1(version), c.Ct); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("storage_not_found", "No such connection.")); }
        catch (DataValidationException exception)
        {
            // in use (the backend knows more than the page does) or changed since the question was shown
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The connection could not be removed.", TextKey: "storage.err." + exception.Code));
        }

        return PageResult.Redirect(StoragePage.Path, "storage.hint.removed");
    }

    public override void Define(PageBody page)
    {
        var mount = _mount!;
        if (_uses.Any(mount.Id))
        {
            page.Title("storage.remove").Back(StoragePage.Path).Layout("narrow stack");
            page.Add(new Card(null, new Muted(new Say("storage.in_use", ("name", mount.Name))), new Muted(new Compose((ref Html h) => _uses.Write(ref h, mount.Id, links: true))), new Muted("storage.in_use_how")));
            return;
        }

        page.Title("storage.remove").AddDialog(new ConfirmDialog("storage.remove_title", [new Muted(new Say("storage.remove_text", ("name", mount.Name)))], "storage.remove", Address(mount.Id), StoragePage.Path, icon: Ic.Trash, problem: Form.Problem)
        {
            Fields = [new HiddenField("version", mount.Version.ToString(CultureInfo.InvariantCulture))],
            TitleValues = [("name", mount.Name)],
        });
    }
}
