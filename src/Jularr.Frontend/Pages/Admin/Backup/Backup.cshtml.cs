using System.Globalization;
using Jularr.Backend.Data.Admin.Backup.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Service.Admin.Backup.V1;
using Jularr.Frontend.Framework;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;

namespace Jularr.Frontend.Pages.Admin.Backup
{
    // Database backups of the instance; during setup a backup can replace the new instance.
    public sealed class BackupModel(ReadBackupsV1 read, QueueBackupV1 queue, DeleteBackupV1 delete, RestoreBackupV1 restore, SaveBackupFolderV1 saveFolder, IAntiforgery antiforgery) : JularrPage
    {
        private string? _failedRestore;
        private SaveBackupFolderDataV1? _folderInput;

        private BackupsV1? _backups;

        private string Home => SetupWizard.IsActive(Request) ? "/Setup/Backup" : "/Admin/Backup";

        protected override void Define(Page page)
        {
            page.Title("admin.backup.title");
            page.Navigation("nav.admin");
            page.Asset("Pages/Admin/Backup/Backup.entry.scss");
            var csrf = antiforgery.GetAndStoreTokens(HttpContext).RequestToken;
            if (FormError is not null && _failedRestore is null && _folderInput is null) page.Content.Add(new P(new Text(FormError.ResourceKey)).Attribute("role", "alert"));
            if (_backups is not { } backups) return;

            // State of the latest run.
            if (!backups.IsConfigured) page.Content.Add(new P(new Text("admin.backup.notConfigured")).Attribute("role", "status"));
            else if (backups.IsRunning) page.Content.Add(new P(new Text("admin.backup.running")).Attribute("role", "status"));
            else if (backups.ErrorKey is { } error) page.Content.Add(new P(new Text("admin.backup.failed"), new ValueText(" "), new Text("errors." + error)).Attribute("role", "alert"));
            if (backups.IsConfigured && !backups.IsRunning)
            {
                page.Content.Add(new Form<BackupsParametersV1>(form => form.Submit("admin.backup.create"), Home + "?handler=Create", csrf, new BackupsParametersV1()));
            }

            page.Content.Add(backups.Items.Count > 0
                ? new Table<BackupV1>(backups.Items)
                    .Content("admin.backup.createdAt", item => new Div(new LocalTime(item.CreatedAt),
                        new Tag(new Text("admin.backup.kind." + item.Kind)).Class(item.Kind == BackupKindType.Manual ? "tag tag--accent backup__kind" : "tag backup__kind")).Class("backup__made"))
                    .Content("table.size", item => new ValueText(ByteSize.Format(item.SizeBytes)))
                    .Content("admin.backup.compatible", item => new Text(item.IsCompatible ? "common.yes" : "admin.backup.otherVersion"))
                    .Content("common.actions", item => new Div([.. Actions(item, backups.CanRestore, csrf)]).Class("backup__actions"))
                : new P(new Text("admin.backup.empty")));

            // Where backups go: the Owner may name a folder outside the data volume.
            page.Content.Add(new Section(
                new H2(new Text("admin.backup.folder")),
                new P(new Text("admin.backup.folderNow"), new ValueText(" "), backups.ChosenFolder is null ? new Text("admin.backup.folderDefault") : new Strong(new ValueText(backups.Folder)),
                    new ValueText(".")),
                new Form<SaveBackupFolderDataV1>(form =>
                {
                    form.Text(data => data.Folder, "admin.backup.folder", "off");
                    form.Submit("common.save");
                }, Home + "?handler=Folder", csrf, _folderInput ?? new SaveBackupFolderDataV1(backups.ChosenFolder), _folderInput is not null ? FormError : null)).Class("ui-section"));
        }

        private IEnumerable<IUiComponent> Actions(BackupV1 item, bool canRestore, string? csrf)
        {
            if (canRestore && item.IsCompatible)
            {
                yield return new Form<RestoreBackupDataV1>(form =>
                {
                    if (item.IsSealed) form.Password(data => data.Passphrase, "admin.backup.passphrase", "current-password");
                    form.Submit("admin.backup.restore");
                }, Home + "?handler=Restore&name=" + item.Name, csrf, new RestoreBackupDataV1(null), _failedRestore == item.Name ? FormError : null);
            }

            yield return new Form<BackupParametersV1>(form => form.Submit("admin.backup.delete"), Home + "?handler=Delete&name=" + item.Name, csrf, new BackupParametersV1(item.Name));
        }

        public async Task<IActionResult> OnGetAsync()
        {
            await LoadDataAsync();
            PreparePage();
            return Page();
        }

        protected override async Task LoadDataAsync()
        {
            _backups = await read.ExecuteAsync<BackupsV1>(new BackupsParametersV1(), HttpContext.RequestAborted);
        }

        public async Task<IActionResult> OnPostCreateAsync()
        {
            await queue.ExecuteAsync<UpdateResult>(new BackupsParametersV1(), default, HttpContext.RequestAborted);
            return LocalRedirect(Home);
        }

        public async Task<IActionResult> OnPostFolderAsync(string? folder)
        {
            _folderInput = new SaveBackupFolderDataV1(folder);
            await saveFolder.ExecuteAsync<UpdateResult>(new BackupsParametersV1(), _folderInput, HttpContext.RequestAborted);
            return LocalRedirect(Home);
        }

        public async Task<IActionResult> OnPostDeleteAsync(string name)
        {
            await delete.ExecuteAsync<UpdateResult>(new BackupParametersV1(name), default, HttpContext.RequestAborted);
            return LocalRedirect(Home);
        }

        // The restored instance has its own accounts; signing in starts over.
        public async Task<IActionResult> OnPostRestoreAsync(string name, string? passphrase)
        {
            _failedRestore = name;
            await restore.ExecuteAsync<UpdateResult>(new BackupParametersV1(name), new RestoreBackupDataV1(passphrase), HttpContext.RequestAborted);
            TempData["BackupRestored"] = true;
            return LocalRedirect("/Account/Login");
        }
    }
}
