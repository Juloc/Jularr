using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Admin.Backup.V1;
using Jularr.Backend.Data.Admin.Instance.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Service.Admin.Backup.V1;
using Jularr.Backend.Service.Admin.Instance.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// Backup (the chief's choice of 2026-12-20 in docs/plans/admin-pages.md): "Create backup" as the page action, the list of backups (date, size, kind) with Restore and Delete as links to their own question pages (a backup that cannot be restored says why and has
/// no Restore link), and ONE card for what belongs to backups: the interval, how many to keep and the folder, with one save. The interval and the count lived on the Instance page; saving here changes those two and the folder in one update, against the version the form was shown with; every other setting is left as it is.
/// The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
// three trips: the mapped account, the backups, the instance settings
[Page(Path, DownloadsPage.Permission, MaxBody = 4096), Budget(Trips = 3)]
public sealed class BackupPage(BaseSessionBridge bridge, ReadBackupsV1 read, SaveBackupFolderV1 saveFolder, ReadInstanceSettingsV1 readSettings, UpdateInstanceSettingsV1 updateSettings) : Page
{
    public const string Path = SystemViews.Backup;
    internal const int MaxInterval = 720, MaxKeep = 365, MaxFolder = 500;

    private BackupsV1? _backups;
    private InstanceSettingsDetailsV1? _settings;

    internal static string Restore(string name) => Path + "/" + name + "/restore";
    internal static string Delete(string name) => Path + "/" + name + "/delete";

    // the names the backup library makes: jularr-yyyyMMdd-HHmmss with an optional tail of seven digits; nothing else is a backup, so no path part gets through
    internal static bool IsName([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? name) => name is { Length: 22 or 29 } && name.StartsWith("jularr-", StringComparison.Ordinal) && name[15] == '-'
        && name[7..15].All(char.IsAsciiDigit) && name[16..].All(char.IsAsciiDigit);

    // the backend's times are UTC
    internal static DateTimeOffset Stamp(DateTime at) => new(DateTime.SpecifyKind(at, DateTimeKind.Utc));

    /// <summary>Why a backup cannot be restored now, as the key of its text; null when it can be.</summary>
    internal static string? WhyNot(BackupV1 item, bool canRestore) => !item.IsCompatible ? "backup.why.version" : !canRestore ? "backup.why.closed" : null;

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _backups = await read.ExecuteAsync<BackupsV1>(new BackupsParametersV1(), c.Ct);
        _settings = await readSettings.ExecuteAsync<InstanceSettingsDetailsV1>(new ReadInstanceSettingsParametersV1(), c.Ct);
    }

    // The one save of the settings card: interval, count and folder in one update of the instance settings, against the version the form was shown with.
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var wrong = new Dictionary<string, string>();
        var interval = Number(form.Get("interval"), 0, MaxInterval, "interval", wrong);
        var keep = Number(form.Get("keep"), 1, MaxKeep, "keep", wrong);
        var folder = form.Get("folder").Trim();
        if (folder.Length > MaxFolder) wrong["folder"] = "too_long";
        else if (folder.Length > 0 && !folder.StartsWith('/')) wrong["folder"] = "backup_folder_path";
        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));

        // the version the form was shown with: another admin's save in between refuses this one instead of being overwritten
        if (!long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            // ONE update: interval, count and a new folder together, checked against the version; every other setting is sent as null and so kept
            var current = await read.ExecuteAsync<BackupsV1>(new BackupsParametersV1(), c.Ct);
            var s = await readSettings.ExecuteAsync<InstanceSettingsDetailsV1>(new ReadInstanceSettingsParametersV1(), c.Ct);
            var data = new UpdateInstanceSettingsDataV1(s.Name, s.UiLocaleId, version, publicUrl: s.PublicUrl, backupIntervalHours: interval, backupKeep: keep,
                backupFolder: folder.Length > 0 && folder != (current.ChosenFolder ?? "") ? folder : null);
            await updateSettings.ExecuteAsync<UpdateResult>(new UpdateInstanceSettingsParametersV1(), data, c.Ct);
            // going back to the default folder cannot be refused, so it follows the checked save
            if (folder.Length == 0 && current.ChosenFolder is not null) await saveFolder.ExecuteAsync<UpdateResult>(new BackupsParametersV1(), new SaveBackupFolderDataV1(null), c.Ct);
        }
        catch (DataValidationException exception) when (exception.Code == "backup_folder_unusable")
        {
            return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The folder could not be saved.", new Dictionary<string, string> { ["folder"] = exception.Code }));
        }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The settings could not be saved.", TextKey: "backup.err.settings"));
        }

        return PageResult.Redirect(Path, "backup.hint.saved");
    }

    private static int Number(string text, int min, int max, string field, Dictionary<string, string> wrong)
    {
        text = text.Trim();
        if (text.Length == 0) wrong[field] = "required";
        else if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) wrong[field] = "invalid";
        else if (n < min || n > max) wrong[field] = "out_of_range";
        else return n;
        return 0;
    }

    public override void Define(PageBody page)
    {
        page.Title("backup.title");
        page.Add(SystemViews.MaintenanceTabs(Path));
        if (_backups is not { } backups || _settings is not { } settings) return;

        if (!backups.IsConfigured) page.Add(Notice.Warn("backup.not_configured"));
        else if (backups.IsRunning) page.Add(Notice.Info("backup.running"));
        else
        {
            if (backups.ErrorKey is not null) page.Add(Notice.Danger("backup.failed"));
            page.Action(new PostButton(BackupCreatePage.Path, "backup.create") { IconName = Ic.Plus, Kind = ButtonKind.Primary, Mini = false });
        }

        if (backups.Items.Count == 0) page.Add(new Card("backup.list", new Muted("backup.empty")));
        else page.Add(new Card("backup.list", new RowList([.. backups.Items.Select(item => (IComponent)Row(item, backups.CanRestore))])) { Flush = true });

        page.Add(new Card("backup.settings", new Form(Path,
            new HiddenField("version", settings.Version.ToString(CultureInfo.InvariantCulture)),
            new FormControl("interval", "backup.f.interval", Form, ControlKind.Number, 0, settings.BackupIntervalHours.ToString(CultureInfo.InvariantCulture)).Required().Range("0", "720").Hint("backup.f.interval_hint"),
            new FormControl("keep", "backup.f.keep", Form, ControlKind.Number, 0, settings.BackupKeep.ToString(CultureInfo.InvariantCulture)).Required().Range("1", "365").Hint("backup.f.keep_hint"),
            new FormControl("folder", "backup.f.folder", Form, ControlKind.Text, MaxFolder, backups.ChosenFolder ?? "").Raw().PlaceholderValue(backups.Folder).Hint("backup.f.folder_hint"),
            new ActionBar(null, null, new Button("common.save", ButtonKind.Primary)))));
    }

    private static ListRow Row(BackupV1 item, bool canRestore)
    {
        var why = WhyNot(item, canRestore);
        var line = new Compose((ref Html h) =>
        {
            h.Bytes(item.SizeBytes);
            h.Text(" · ");
            h.T("backup.kind." + item.Kind.ToString().ToLowerInvariant());
            if (why is not null) { h.Text(" · "); h.T(why); }
        });
        var end = new List<IComponent>();
        if (why is null) end.Add(new LinkButton(Restore(item.Name), "backup.restore", ButtonKind.Quiet) { IconName = Ic.Refresh, Mini = true });
        end.Add(new LinkButton(Delete(item.Name), "backup.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash, Mini = true });
        return new ListRow(new Lead(Ic.Shield, item.Kind == BackupKindType.Manual ? "accent" : null), new Compose((ref Html h) => h.Text(h.StampText(Stamp(item.CreatedAt)))), line, [.. end]);
    }
}

/// <summary>The post door of "Create backup": a backup is queued (the backup worker makes it; it shows in the list when done), then back to <see cref="BackupPage"/> with a short hint.</summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class BackupCreatePage(BaseSessionBridge bridge, QueueBackupV1 queue) : Page
{
    public const string Path = BackupPage.Path + "/create";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await queue.ExecuteAsync<UpdateResult>(new BackupsParametersV1(), default(NoData), c.Ct); }
        catch (ServiceUnavailableException) { return PageResult.Redirect(BackupPage.Path, "backup.hint.unavailable"); }
        return PageResult.Redirect(BackupPage.Path, "backup.hint.created");
    }

    public override void Define(PageBody page) { }
}

/// <summary>
/// The question before a restore (DIALOG-01): the database is replaced by the backup and everyone is signed out, the person asking too. Only the confirming post acts. A backup that cannot be restored (made by another version, or setup is already finished) has no question:
/// the page says why. A backup whose key ring is sealed also asks for its passphrase. The name is checked here (<see cref="BackupPage.IsName"/>) before the service sees it.
/// </summary>
[Page(BackupPage.Path + "/{name}/restore", DownloadsPage.Permission, MaxBody = 4096), Budget(Trips = 2)]
public sealed class BackupRestorePage(BaseSessionBridge bridge, ReadBackupsV1 read, RestoreBackupV1 restore) : Page
{
    private BackupV1? _backup;
    private bool _canRestore;

    public override async ValueTask Load(PageContext c)
    {
        var name = c.Route("name");
        if (!BackupPage.IsName(name)) { c.Fail(Error.NotFound("backup_not_found", "No such backup.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        var backups = await read.ExecuteAsync<BackupsV1>(new BackupsParametersV1(), c.Ct);
        _canRestore = backups.CanRestore;
        _backup = backups.Items.FirstOrDefault(x => x.Name == name);
        if (_backup is null) c.Fail(Error.NotFound("backup_not_found", "No such backup."));
    }

    // Everyone is signed out afterwards (the restored database has its own sessions), so the way on is the front door.
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var name = c.Route("name");
        if (!BackupPage.IsName(name)) return PageResult.Fail(Error.NotFound("backup_not_found", "No such backup."));
        var passphrase = form.Get("passphrase");
        if (passphrase.Length > 200) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await restore.ExecuteAsync<UpdateResult>(new BackupParametersV1(name), new RestoreBackupDataV1(passphrase.Length == 0 ? null : passphrase), c.Ct); }
        catch (DataValidationException exception) { return PageResult.Again(Problem(exception.Code)); }
        catch (ServiceUnavailableException exception) { return PageResult.Again(Problem(exception.Code)); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("backup_not_found", "No such backup.")); }
        return PageResult.Redirect("/", "backup.hint.restored");
    }

    // a code with a text of its own, else the general one
    private static Error Problem(string code) => new(ErrorKind.Invalid, code, "The backup could not be restored.", TextKey: code is "backup_passphrase" or "setup_completed" or "backup_incompatible" or "backup_running" ? "backup.err." + code : "backup.err.restore_failed");

    public override void Define(PageBody page)
    {
        var item = _backup!;
        var name = item.Name;
        var date = new Compose((ref Html h) => h.T("backup.restore_text", ("date", h.StampText(BackupPage.Stamp(item.CreatedAt)))));
        if (BackupPage.WhyNot(item, _canRestore) is { } why)
        {
            page.Title("backup.restore").Back(BackupPage.Path);
            page.Add(new Notice(NoticeKind.Warn, new T(why)));
            return;
        }

        IComponent[] fields = item.IsSealed ? [new FormControl("passphrase", "backup.passphrase", Form, ControlKind.Password).Hints("current-password").Hint("backup.passphrase_hint")] : [];
        page.Title("backup.restore").AddDialog(new ConfirmDialog("backup.restore_title", [new Muted(date), new Muted("backup.restore_signout")], "backup.restore", BackupPage.Restore(name), BackupPage.Path, icon: Ic.Refresh, problem: Form.Problem)
        {
            Fields = fields,
        });
    }
}

/// <summary>The question before a backup is deleted (DIALOG-01): it cannot be brought back. Only the confirming post acts. The name is checked here before the service sees it.</summary>
[Page(BackupPage.Path + "/{name}/delete", DownloadsPage.Permission, MaxBody = 1024), Budget(Trips = 2)]
public sealed class BackupDeletePage(BaseSessionBridge bridge, ReadBackupsV1 read, DeleteBackupV1 delete) : Page
{
    private BackupV1? _backup;

    public override async ValueTask Load(PageContext c)
    {
        var name = c.Route("name");
        if (!BackupPage.IsName(name)) { c.Fail(Error.NotFound("backup_not_found", "No such backup.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _backup = (await read.ExecuteAsync<BackupsV1>(new BackupsParametersV1(), c.Ct)).Items.FirstOrDefault(x => x.Name == name);
        if (_backup is null) c.Fail(Error.NotFound("backup_not_found", "No such backup."));
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var name = c.Route("name");
        if (!BackupPage.IsName(name)) return PageResult.Fail(Error.NotFound("backup_not_found", "No such backup."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await delete.ExecuteAsync<UpdateResult>(new BackupParametersV1(name), default(NoData), c.Ct); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("backup_not_found", "No such backup.")); }
        return PageResult.Redirect(BackupPage.Path, "backup.hint.deleted");
    }

    public override void Define(PageBody page)
    {
        var item = _backup!;
        var text = new Compose((ref Html h) => h.T("backup.delete_text", ("date", h.StampText(BackupPage.Stamp(item.CreatedAt)))));
        page.Title("backup.delete").AddDialog(new ConfirmDialog("backup.delete_title", [new Muted(text)], "backup.delete", BackupPage.Delete(item.Name), BackupPage.Path, icon: Ic.Trash, problem: Form.Problem));
    }
}
