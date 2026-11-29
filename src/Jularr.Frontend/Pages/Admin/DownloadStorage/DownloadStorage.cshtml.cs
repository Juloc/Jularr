using System.Globalization;
using System.Text.Encodings.Web;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Storage.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Storage;
using Jularr.Backend.Service.Admin.Storage.V1;
using Jularr.Frontend.Framework;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.WebUtilities;

namespace Jularr.Frontend.Pages.Admin.DownloadStorage
{
    public sealed class DownloadStorageModel(ReadDownloadStorageSettingsV1 read, SaveDownloadStorageSettingsV1 save, ReadStorageMountsV1 mounts,
        ReadStorageMountV1 mount, ReadStorageDirectoriesV1 directories, ReadStorageLocalPathsV1 localPaths, ReadDirectCleanupStatsV1 cleanup,
        FrontendAssets assets, IAntiforgery antiforgery, UiText texts) : JularrPage
    {
        private readonly Dictionary<DownloadStorageArea, DownloadStorageSettingsV1> _settings = [];
        private readonly Dictionary<long, StorageMountDetailsV1> _mounts = [];
        private SaveDownloadStorageDataV1? _input;
        private DirectCleanupStatsV1? _cleanupStats;
        private DownloadStorageArea? _failedArea;
        private bool IsSetup => SetupWizard.IsActive(Request);

        protected override void Define(Page page)
        {
            page.Title("downloadStorage.title");
            page.Navigation("nav.admin");
            page.Asset("Framework/Components/FolderPicker.entry.ts");
            var csrf = antiforgery.GetAndStoreTokens(HttpContext).RequestToken;
            if (!IsSetup)
            {
                page.Content.Add(new P(new Text("downloadStorage.purpose")));
                if (_cleanupStats is { } stats)
                {
                    page.Content.Add(new UiSection("downloadStorage.cleanup.title",
                    [
                        new P(new Text("downloadStorage.cleanup.scanned"), new ValueText(": " + stats.Scanned.ToString(CultureInfo.CurrentCulture))),
                        new P(new Text("downloadStorage.cleanup.deleted"), new ValueText(": " + stats.Deleted.ToString(CultureInfo.CurrentCulture))),
                        new P(new Text("downloadStorage.cleanup.bytes"), new ValueText(": " + ByteSize.Format(stats.ReclaimedBytes))),
                        new P(new Text("downloadStorage.cleanup.skipped"), new ValueText(": " + stats.Skipped.ToString(CultureInfo.CurrentCulture))),
                        new P(new Text("downloadStorage.cleanup.errors"), new ValueText(": " + stats.Errors.ToString(CultureInfo.CurrentCulture)))
                    ]));
                }
            }
            foreach (var area in Enum.GetValues<DownloadStorageArea>())
            {
                if (!_settings.TryGetValue(area, out var settings)) continue;
                var input = _failedArea == area && _input is not null ? _input : new SaveDownloadStorageDataV1(settings.IncompleteStorageMountId, settings.IncompletePath ?? "",
                    settings.CompleteStorageMountId, settings.CompletePath ?? "", settings.FreeSpaceReserveBytes, settings.MaxJobBytes, settings.MaxWorkspaceBytes,
                    settings.MaxParallelJobs, settings.Version, true);
                page.Content.Add(new UiSection("downloadStorage.area." + area,
                [
                    ReserveWarning(settings),
                    new Form<SaveDownloadStorageDataV1>(form =>
                    {
                        form.Hidden(item => item.IncompleteStorageMountId);
                        form.Hidden(item => item.IncompletePath);
                        form.Content(new Div(new Span(new Text("downloadStorage.incomplete")).Class("ui-field__top"),
                            Picker(input.IncompleteStorageMountId, input.IncompletePath ?? "", nameof(input.IncompletePath), nameof(input.IncompleteStorageMountId))).Class("ui-field"));
                        form.Hidden(item => item.CompleteStorageMountId);
                        form.Hidden(item => item.CompletePath);
                        form.Content(new Div(new Span(new Text("downloadStorage.complete")).Class("ui-field__top"),
                            Picker(input.CompleteStorageMountId, input.CompletePath ?? "", nameof(input.CompletePath), nameof(input.CompleteStorageMountId))).Class("ui-field"));
                        form.ByteSize(item => item.FreeSpaceReserveBytes, "downloadStorage.reserve", new FieldHelp(Info: "downloadStorage.reserveHint"));
                        form.Number(item => item.MaxParallelJobs, "downloadStorage.parallel");
                        form.ByteSize(item => item.MaxJobBytes, "downloadStorage.jobLimit", new FieldHelp(Info: "downloadStorage.limitHint"));
                        form.ByteSize(item => item.MaxWorkspaceBytes, "downloadStorage.workspaceLimit", new FieldHelp(Info: "downloadStorage.limitHint"));
                        form.Hidden(item => item.Version);
                        form.Hidden(item => item.Confirmed);
                        form.Content(new P(new Text("downloadStorage.confirmHint")));
                        form.Submit("downloadStorage.confirm");
                    }, Address("Save", area), csrf, input, _failedArea == area ? FormError : null)
                ]));
            }

            if (FormError is not null && _failedArea is null) page.Content.Add(new P(ErrorText.Of(FormError)).Attribute("role", "alert"));
        }

        // A reserve above what is free on the download volume holds every download back.
        private IUiComponent ReserveWarning(DownloadStorageSettingsV1 settings)
        {
            var free = new[] { settings.IncompleteStorageMountId, settings.CompleteStorageMountId }
                .Select(id => id is { } mountId && _mounts.TryGetValue(mountId, out var connection) && connection is { StorageHealthTypeId: StorageHealthType.Online, FreeBytes: { } bytes } ? bytes : (long?)null)
                .Min();
            return settings.FreeSpaceReserveBytes is { } reserve && free is { } least && reserve > least
                ? new P(new ValueText(string.Format(CultureInfo.CurrentCulture, texts["downloadStorage.reserveAboveFree"], ByteSize.Format(reserve), ByteSize.Format(least))))
                    .Attribute("role", "status")
                : new Span();
        }

        // What Jularr last measured on the connection's volume; an unreachable one shows nothing.
        private string Free(StorageMountDetailsV1 connection) => connection is { StorageHealthTypeId: StorageHealthType.Online, FreeBytes: { } free }
            ? " · " + string.Format(CultureInfo.CurrentCulture, texts["downloadStorage.free"], ByteSize.Format(free)) : "";

        private FolderPicker Picker(long? storageMountId, string path, string field, string mountField)
        {
            var browse = QueryHelpers.AddQueryString(Address("Folders"), new Dictionary<string, string?>
            {
                ["storageMountId"] = storageMountId?.ToString(CultureInfo.InvariantCulture)
            });
            var label = storageMountId is { } id && _mounts.TryGetValue(id, out var connection) ? connection.Name + " /" + path + Free(connection) : texts["downloadStorage.unset"];
            return new FolderPicker(assets, browse, path, field, browse, storageMountFieldName: mountField, choosesStorage: true, selectedLabel: label);
        }

        public async Task<IActionResult> OnGetAsync()
        {
            if (!texts.Can("acquisition.manage", "Acquisition")) return LocalRedirect(IsSetup ? "/Setup/Progress" : "/Settings");
            await LoadDataAsync();
            PreparePage();
            return Page();
        }

        public async Task<IActionResult> OnPostSaveAsync([BindRequired] DownloadStorageArea downloadStorageAreaId, long? incompleteStorageMountId, string? incompletePath,
            long? completeStorageMountId, string? completePath, long? freeSpaceReserveBytes, long? maxJobBytes, long? maxWorkspaceBytes, [BindRequired] int maxParallelJobs,
            [BindRequired] long version, [BindRequired] bool confirmed)
        {
            _failedArea = downloadStorageAreaId;
            _input = new SaveDownloadStorageDataV1(incompleteStorageMountId, incompletePath ?? "", completeStorageMountId, completePath ?? "", freeSpaceReserveBytes,
                maxJobBytes, maxWorkspaceBytes, maxParallelJobs, version, confirmed);
            await save.ExecuteAsync<UpdateResult>(new DownloadStorageParametersV1(downloadStorageAreaId), _input, HttpContext.RequestAborted);
            return LocalRedirect(Address());
        }

        public async Task<IActionResult> OnGetFoldersAsync(long? storageMountId, string? path, string? afterName, int mountPage = 1)
        {
            var content = await StorageBrowser.FragmentAsync(Address("Folders"), storageMountId, path, afterName, mountPage, true, mounts, mount, directories, localPaths, texts, HttpContext.RequestAborted);
            using var writer = new StringWriter(CultureInfo.InvariantCulture);
            content.WriteTo(writer, HtmlEncoder.Default, texts);
            Response.Headers.CacheControl = "no-store";
            return Content(writer.ToString(), "text/html");
        }

        protected override async Task LoadDataAsync()
        {
            if (!IsSetup) _cleanupStats = await cleanup.ExecuteAsync<DirectCleanupStatsV1>(new DownloadStorageParametersV1(DownloadStorageArea.Direct), HttpContext.RequestAborted);
            // The torrent engine's workspace exists only while its module is on.
            foreach (var area in Enum.GetValues<DownloadStorageArea>().Where(area => area != DownloadStorageArea.Torrent || texts.Can(null, "Torrent")))
            {
                var settings = await read.ExecuteAsync<DownloadStorageSettingsV1>(new DownloadStorageParametersV1(area), HttpContext.RequestAborted);
                _settings[area] = settings;
                foreach (var id in new[] { settings.IncompleteStorageMountId, settings.CompleteStorageMountId }.OfType<long>().Distinct())
                {
                    if (_mounts.ContainsKey(id)) continue;
                    _mounts[id] = await mount.ExecuteAsync<StorageMountDetailsV1>(new StorageMountParametersV1(id), HttpContext.RequestAborted);
                }
            }
        }

        private string Address(string? handler = null, DownloadStorageArea? area = null) => QueryHelpers.AddQueryString(IsSetup ? "/Setup/DownloadStorage" : "/Admin/DownloadStorage",
            new Dictionary<string, string?> { ["handler"] = handler, ["downloadStorageAreaId"] = area is { } value ? ((int)value).ToString(CultureInfo.InvariantCulture) : null });
    }
}
