using System.Globalization;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Admin.Wanted.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Service.Admin.Activity.V1;
using Jularr.Backend.Service.Admin.Library.V1;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Admin.Wanted.V1;
using Jularr.Frontend.Framework;
using Jularr.Frontend.Pages.Admin.Wanted;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Jularr.Frontend.Pages.Admin.Work
{
    public enum WorkTab
    {
        Units = 1,
        History = 2,
        Metadata = 3,
        Files = 4
    }

    // One page per title: films and series are managed here, with their seasons, files, searches and history; other types still show their metadata.
    public sealed partial class WorkModel(ReadWorkV1 read, UpdateWorkV1 update, UpdateWorkFranchiseV1 updateFranchise, RefreshWorkMetadataV1 refresh, ReadWorkUnitGroupsV1 readGroups, CreateWorkUnitGroupV1 createGroup,
        DeleteWorkUnitGroupV1 deleteGroup, SearchMetadataV1 search, RematchWorkV1 rematch, ReadWorkManagementV1 readManagement, ReadWantedItemV1 readWanted, ReadWantedItemsV1 readTargets, UpdateWantedV1 updateWanted, ReadWantedLanguagesV1 readLanguages, SaveWantedLanguagesV1 saveLanguages, StartWorkMonitoringV1 startMonitoring, UpdateWantedUnitV1 updateUnit,
        SearchWantedAutomaticallyV1 automatic, QueueWorksSearchV1 queueSearch, ReadWantedReleasesV1 readReleases, MarkWantedReleaseV1 markRelease, ReadActivityEventsV1 readEvents, ReadAcquisitionProfilesV1 profiles, ReadWantedLibrariesV1 libraries,
        ReadAcquisitionTagsV1 tags, DeleteLibraryFilesV1 deleteFiles, DeleteWorkUnitFilesV1 deleteUnitFiles, DeleteDocumentTranslationV1 deleteTranslation, DeleteWorkV1 deleteWork, UpdateWorkEditionV1 updateEdition, UpdateLibraryFileFactsV1 updateFacts, ReadLibraryRenamesV1 readRenames, ApplyLibraryRenamesV1 applyRenames, FrontendAssets assets,
        IAntiforgery antiforgery, UiText texts) : JularrPage
    {
        private SearchMetadataDataV1? _matchQuery;
        private IReadOnlyList<MetadataSearchResultV1>? _matches;
        private WorkDetailsV1? _work;
        private UpdateWorkDataV1? _input;
        private UpdateWorkFranchiseDataV1? _franchiseInput;
        private IReadOnlyList<WorkUnitGroupV1>? _groups;
        private CreateWorkUnitGroupDataV1? _groupInput;
        private WorkManagementV1? _management;
        private WantedDetailsV1? _wanted;
        private WantedLanguagesV1? _languages;
        private SaveWantedLanguagesDataV1? _languagesInput;
        private PageResult<ActivityEventV1>? _events;
        private IReadOnlyList<WantedReleaseV1> _releases = [];
        private IReadOnlyList<AcquisitionProfileDetailsV1> _profiles = [];
        private IReadOnlyList<WantedLibraryV1> _libraries = [];
        private SelectOption[] _tagChoices = [];
        private string[] _autoTags = [];

        // The tags Jularr keeps itself on a title, beside the ones a person chooses: grey chips under their heading, nothing to change.
        internal static IUiComponent AutoTagChips(IEnumerable<string> labels) =>
            new Div(new P(new Text("arr.tags.auto")).Class("ui-field__label"), new Div([.. labels.Select(label => (IUiComponent)new Tag(new ValueText(label)))]).Class("auto-tags__chips"))
                .Class("ui-field ui-field--wide auto-tags");
        private UpdateWantedDataV1? _choice;
        private long? _choiceWantedId;
        private readonly Dictionary<long, WantedDetailsV1> _platformTargets = [];
        private LibraryRenamePlanV1? _renames;
        private DeleteWorkDataV1? _deleteInput;

        [BindProperty(SupportsGet = true)]
        public long Id { get; set; }

        [BindProperty(SupportsGet = true)]
        public WorkTab Tab { get; set; } = WorkTab.Units;

        [BindProperty(SupportsGet = true)]
        public int HistoryPage { get; set; } = 1;

        // Films and series have the management page; every other type keeps its metadata page until its own layout is built.
        private bool Managed => _work is { MediaTypeId: MediaType.Movie or MediaType.Series } or { MediaTypeId: MediaType.Book or MediaType.Music or MediaType.Game };

        // Searching needs Arr+; Requests alone stay manual.
        private bool CanAcquire => texts.CanAcquire();

        private string Home => "/Admin/Works/" + Id.ToString(CultureInfo.InvariantCulture);

        protected override void Define(Page page)
        {
            if (Managed && _management is { } management)
            {
                DefineManagement(page, management);
                return;
            }

            DefineMetadata(page, standalone: true);
        }

        // The address of a tab, or of a handler that returns to the metadata tab.
        private string Address(WorkTab tab = WorkTab.Units, string? handler = null, int? historyPage = null)
        {
            var values = new List<string>();
            if (tab != WorkTab.Units) values.Add("Tab=" + tab);
            if (handler is not null) values.Add("handler=" + handler);
            if (historyPage is > 1) values.Add("HistoryPage=" + historyPage.Value.ToString(CultureInfo.InvariantCulture));
            return Home + (values.Count == 0 ? "" : "?" + string.Join('&', values));
        }

        // Metadata forms post back to their own tab.
        private string MetadataAction(string? handler = null) => Managed ? Address(WorkTab.Metadata, handler) : handler is null ? Home : Home + "?handler=" + handler;

        public async Task<IActionResult> OnGetAsync()
        {
            await LoadDataAsync();
            PreparePage();
            return Page();
        }

        // Metadata

        public async Task<IActionResult> OnPostMatchSearchAsync([BindRequired] MediaType mediaTypeId, MediaSubtype? mediaSubtypeId, string? query)
        {
            _matchQuery = new SearchMetadataDataV1(mediaTypeId, query ?? "", null, mediaSubtypeId);
            await LoadDataAsync();
            _matches = await search.ExecuteAsync<BaseDataList<MetadataSearchResultV1>>(new SearchMetadataParametersV1(), _matchQuery, HttpContext.RequestAborted);
            if (_matches.Count == 0) Hint("discover.noResults");
            PreparePage();
            return Page();
        }

        public async Task<IActionResult> OnPostMatchAsync([BindRequired] string @namespace, [BindRequired] string externalId, [BindRequired] string title, int? releaseYear, [BindRequired] long version)
        {
            await rematch.ExecuteAsync<WorkDetailsV1>(new WorkParametersV1(Id), new RematchWorkDataV1(@namespace, externalId, title, releaseYear, version), HttpContext.RequestAborted);
            return LocalRedirect(MetadataAction());
        }

        public async Task<IActionResult> OnPostAsync(string? canonicalTitle, long version, int? releaseYear, MediaSubtype? mediaSubtypeId)
        {
            _input = new UpdateWorkDataV1(canonicalTitle ?? "", version, releaseYear, mediaSubtypeId);
            await update.ExecuteAsync<UpdateResult>(new WorkParametersV1(Id), _input, HttpContext.RequestAborted);
            return LocalRedirect(MetadataAction());
        }

        public async Task<IActionResult> OnPostFranchiseAsync(string? franchiseName, decimal? franchisePosition)
        {
            _franchiseInput = new UpdateWorkFranchiseDataV1(franchiseName, franchisePosition);
            await updateFranchise.ExecuteAsync<UpdateResult>(new WorkParametersV1(Id), _franchiseInput, HttpContext.RequestAborted);
            return LocalRedirect(MetadataAction());
        }

        public async Task<IActionResult> OnPostGroupAsync(string? name, decimal? firstParentNumber, [BindRequired] decimal firstNumber, decimal? lastParentNumber, [BindRequired] decimal lastNumber)
        {
            _groupInput = new CreateWorkUnitGroupDataV1(name ?? "", firstParentNumber, firstNumber, lastParentNumber, lastNumber);
            await createGroup.ExecuteAsync<CreateWorkUnitGroupResultV1>(new WorkParametersV1(Id), _groupInput, HttpContext.RequestAborted);
            return LocalRedirect(MetadataAction());
        }

        public async Task<IActionResult> OnPostDeleteGroupAsync([BindRequired] long workUnitGroupId)
        {
            await deleteGroup.ExecuteAsync<UpdateResult>(new WorkUnitGroupParametersV1(Id, workUnitGroupId), default, HttpContext.RequestAborted);
            return LocalRedirect(MetadataAction());
        }

        public async Task<IActionResult> OnPostRefreshAsync()
        {
            await refresh.ExecuteAsync<WorkDetailsV1>(new WorkParametersV1(Id), default, HttpContext.RequestAborted);
            Hint("work.hint.refreshed");
            return LocalRedirect(Address());
        }

        // Acquisition

        // The title is monitored while it is not paused.
        public async Task<IActionResult> OnPostMonitorAsync([BindRequired] bool isPaused, long? wantedItemId)
        {
            var current = await readWanted.ExecuteAsync<WantedDetailsV1>(new WantedItemParametersV1(await WantedItemIdAsync(wantedItemId)), HttpContext.RequestAborted);
            await updateWanted.ExecuteAsync<UpdateResult>(new UpdateWantedParametersV1(current.Id),
                new UpdateWantedDataV1(isPaused, current.Version, current.AcquisitionProfileId, current.LibraryRootId), HttpContext.RequestAborted);
            Hint(isPaused ? "work.hint.monitorOff" : "work.hint.monitorOn");
            return LocalRedirect(Address(Tab));
        }

        // A title nobody requested starts being monitored: it gets its target and the search takes it up.
        public async Task<IActionResult> OnPostStartMonitorAsync()
        {
            await startMonitoring.ExecuteAsync<UpdateResult>(new WorkParametersV1(Id), default, HttpContext.RequestAborted);
            Hint("work.hint.monitorOn");
            return LocalRedirect(Address(Tab));
        }

        public async Task<IActionResult> OnPostChoiceAsync([BindRequired] bool isPaused, [BindRequired] long version, long? acquisitionProfileId, long? libraryRootId, bool? monitorsNewUnits, long[]? tagIds, long? wantedItemId)
        {
            var targetId = await WantedItemIdAsync(wantedItemId);
            _choiceWantedId = targetId;
            _choice = new UpdateWantedDataV1(isPaused, version, acquisitionProfileId, libraryRootId, monitorsNewUnits, tagIds: tagIds ?? []);
            await updateWanted.ExecuteAsync<UpdateResult>(new UpdateWantedParametersV1(targetId), _choice, HttpContext.RequestAborted);
            return LocalRedirect(Address(Tab));
        }

        // The title's own languages: no first language gives the title back to its requests and the setting for monitored titles.
        public async Task<IActionResult> OnPostLanguagesAsync(string? firstLanguage, string? secondLanguage, bool usesOriginal)
        {
            _languagesInput = new SaveWantedLanguagesDataV1(string.IsNullOrWhiteSpace(firstLanguage) ? null : firstLanguage, string.IsNullOrWhiteSpace(secondLanguage) ? null : secondLanguage, usesOriginal);
            await saveLanguages.ExecuteAsync<UpdateResult>(new WantedItemParametersV1(await WantedItemIdAsync()), _languagesInput, HttpContext.RequestAborted);
            return LocalRedirect(Address(Tab));
        }

        public async Task<IActionResult> OnPostAutomaticAsync(int? parentUnitNumber, int? unitNumber, long? wantedItemId, string? language)
        {
            // Searching a whole title can take minutes (sources, browser): it runs as a search run with progress, like Search all, and the click returns at once.
            if (parentUnitNumber is null && unitNumber is null && wantedItemId is null && string.IsNullOrEmpty(language))
            {
                var queued = await queueSearch.ExecuteAsync<SearchRunQueuedV1>(new WorksBulkParametersV1(), new QueueWorksSearchDataV1([Id]), HttpContext.RequestAborted);
                return LocalRedirect("/Admin/Works?searchJob=" + queued.OperationId.ToString(CultureInfo.InvariantCulture));
            }

            var result = await automatic.ExecuteAsync<AutomaticSearchResultV1>(new WantedItemParametersV1(await WantedItemIdAsync(wantedItemId)), new SearchWantedDataV1(parentUnitNumber, unitNumber, language), HttpContext.RequestAborted);
            HintText(texts["acquisition.outcome." + result.OutcomeKey] + (result.Title is { } title ? ": " + title : ""));
            return LocalRedirect(Address(Tab));
        }

        public async Task<IActionResult> OnPostUnitAsync([BindRequired] long workUnitId, [BindRequired] bool isMonitored)
        {
            await updateUnit.ExecuteAsync<UpdateResult>(new WantedUnitParametersV1(await WantedItemIdAsync(), workUnitId), new UpdateWantedUnitDataV1(isMonitored), HttpContext.RequestAborted);
            Hint(isMonitored ? "work.hint.monitorOn" : "work.hint.monitorOff");
            return LocalRedirect(Address(Tab));
        }

        public async Task<IActionResult> OnPostMarkAsync([BindRequired] long acquisitionReleaseId, [BindRequired] AcquisitionReleaseStatusType acquisitionReleaseStatusTypeId)
        {
            await markRelease.ExecuteAsync<UpdateResult>(new WantedReleaseParametersV1(await WantedItemIdAsync(), acquisitionReleaseId), new MarkWantedReleaseDataV1(acquisitionReleaseStatusTypeId), HttpContext.RequestAborted);
            return LocalRedirect(Address(WorkTab.History));
        }

        // An edition of a book is wanted or not.
        public async Task<IActionResult> OnPostEditionMonitorAsync([BindRequired] long workEditionId, [BindRequired] bool isMonitored)
        {
            await updateEdition.ExecuteAsync<UpdateResult>(new WorkEditionParametersV1(Id, workEditionId), new UpdateWorkEditionDataV1(isMonitored), HttpContext.RequestAborted);
            Hint(isMonitored ? "work.hint.monitorOn" : "work.hint.monitorOff");
            return LocalRedirect(Address(Tab));
        }

        // The title leaves the library; the page it was on is gone, so the list follows.
        public async Task<IActionResult> OnPostDeleteTitleAsync(bool deletesFiles, bool addsExclusion)
        {
            _deleteInput = new DeleteWorkDataV1(deletesFiles, addsExclusion);
            await deleteWork.ExecuteAsync<UpdateResult>(new WorkParametersV1(Id), _deleteInput, HttpContext.RequestAborted);
            Hint("work.hint.titleDeleted");
            return LocalRedirect("/Admin/Works");
        }

        // Files

        public async Task<IActionResult> OnPostDeleteFilesAsync(long[]? storedFileIds)
        {
            if (storedFileIds is not { Length: > 0 })
            {
                Hint("work.hint.nothingChosen");
                return LocalRedirect(Address(Tab));
            }

            var result = await deleteFiles.ExecuteAsync<DeleteLibraryFilesResultV1>(new DeleteLibraryFilesParametersV1(), new DeleteLibraryFilesDataV1(storedFileIds), HttpContext.RequestAborted);
            HintText(string.Format(CultureInfo.CurrentCulture, texts["work.files.deleted"], result.DeletedCount) + Kept(result));
            return LocalRedirect(Address(Tab));
        }

        // All files of one unit or one season go after the dialog's question, and the unit stays in the Work but is not monitored any more.
        public async Task<IActionResult> OnPostDeleteUnitFilesAsync([BindRequired] long workUnitId)
        {
            var result = await deleteUnitFiles.ExecuteAsync<DeleteLibraryFilesResultV1>(new WorkUnitParametersV1(Id, workUnitId), default, HttpContext.RequestAborted);
            HintText(string.Format(CultureInfo.CurrentCulture, texts["work.files.deleted"], result.DeletedCount) + Kept(result)
                + (result.DeletedCount > 0 ? " · " + texts["work.files.unmonitored"] : ""));
            return LocalRedirect(Address(Tab));
        }

        // Files that stay say why, in plain words: the most frequent reason of the storage.
        private string Kept(DeleteLibraryFilesResultV1 result) => result.KeptCount == 0 ? "" : " · " + string.Format(CultureInfo.CurrentCulture, texts["work.files.kept"], result.KeptCount,
            texts[result.KeptReasonId switch
            {
                FileKeptReason.NoPermission => "work.files.kept.noPermission",
                FileKeptReason.Unreachable => "work.files.kept.unreachable",
                FileKeptReason.InUse => "work.files.kept.inUse",
                FileKeptReason.ReadOnly => "work.files.kept.readOnly",
                _ => "work.files.kept.other"
            }]);

        public async Task<IActionResult> OnPostEditFilesAsync(long[]? storedFileIds, string? qualityKey, string? audioLanguage)
        {
            // The audio tracks of one file may each get a language; a track left unchanged sends nothing.
            var tracks = Request.Form.Where(field => field.Key.StartsWith("trackLanguage-", StringComparison.Ordinal) && !string.IsNullOrEmpty(field.Value.ToString()))
                .Select(field => new { StreamIndex = int.Parse(field.Key["trackLanguage-".Length..], CultureInfo.InvariantCulture), Language = field.Value.ToString() }).ToArray();
            if (storedFileIds is not { Length: > 0 } || string.IsNullOrEmpty(qualityKey) && string.IsNullOrEmpty(audioLanguage) && tracks.Length == 0)
            {
                Hint("work.hint.nothingChosen");
                return LocalRedirect(Address(Tab));
            }

            var result = await updateFacts.ExecuteAsync<UpdateLibraryFileFactsResultV1>(new UpdateLibraryFileFactsParametersV1(),
                new UpdateLibraryFileFactsDataV1(storedFileIds, string.IsNullOrEmpty(qualityKey) ? null : qualityKey, string.IsNullOrEmpty(audioLanguage) ? null : audioLanguage,
                    tracks.Length == 0 ? null : global::System.Text.Json.JsonSerializer.Serialize(tracks)), HttpContext.RequestAborted);
            Hint("work.files.updated", result.UpdatedCount);
            return LocalRedirect(Address(Tab));
        }

        // One language of a book's server translation goes, every model's, once the dialog confirmed it; the file stays.
        public async Task<IActionResult> OnPostDeleteTranslationAsync([BindRequired] long documentId, [BindRequired] string language, bool confirmed)
        {
            await deleteTranslation.ExecuteAsync<UpdateResult>(new DeleteTranslationParametersV1(documentId, language), new DeleteTranslationDataV1(confirmed), HttpContext.RequestAborted);
            Hint("work.hint.translationDeleted");
            return LocalRedirect(Address(Tab));
        }

        // The files of the Files tab with the plan of their new names, for the tab's deferred part: the plan reads every file's name against the naming and takes seconds
        // on a long series, so the page answers first with a skeleton and this part follows. Only what the part shows is read.
        public async Task<IActionResult> OnGetManageFilesAsync()
        {
            if (!texts.CanManageMedia()) return NotFound();
            var ct = HttpContext.RequestAborted;
            var managementTask = readManagement.ExecuteAsync<WorkManagementV1>(new WorkParametersV1(Id), ct);
            var renamesTask = texts.CanManageStorage() ? readRenames.ExecuteAsync<LibraryRenamePlanV1>(new ReadLibraryRenamesParametersV1(1, 100, Id), ct) : Task.FromResult<LibraryRenamePlanV1?>(null)!;
            await Task.WhenAll(managementTask, renamesTask);
            _management = await managementTask;
            if (_management.MediaTypeId is not (MediaType.Series or MediaType.Music) && !(_management.MediaTypeId == MediaType.Book && _management.MediaSubtypeId is not null)) return NotFound();
            _renames = await renamesTask;
            using var writer = new StringWriter(CultureInfo.InvariantCulture);
            ManageFiles(_management, antiforgery.GetAndStoreTokens(HttpContext).RequestToken).WriteTo(writer, global::System.Text.Encodings.Web.HtmlEncoder.Default, texts);
            Response.Headers.CacheControl = "no-store";
            return Content(writer.ToString(), "text/html");
        }

        // The title's files move only for the plan that was shown.
        public async Task<IActionResult> OnPostRenameFilesAsync([BindRequired] string fingerprint)
        {
            var result = await applyRenames.ExecuteAsync<ApplyLibraryRenamesResultV1>(new LibraryRenamesParametersV1(), new ApplyLibraryRenamesDataV1(fingerprint, Id), HttpContext.RequestAborted);
            Hint("work.files.renamed", result.RenamedCount, result.SkippedCount);
            return LocalRedirect(Address(Tab));
        }

        // The title's target is found by the title, never taken from the request.
        // A game is wanted per platform: the target asked for must be one of the title's own.
        private async Task<long> WantedItemIdAsync(long? requested = null)
        {
            if (requested is { } target)
            {
                var page = await readManagement.ExecuteAsync<WorkManagementV1>(new WorkParametersV1(Id), HttpContext.RequestAborted);
                return page.Groups.Any(group => group.WantedItemId == target) ? target : throw new KeyNotFoundException("The target does not belong to the title.");
            }

            var work = await read.ExecuteAsync<WorkDetailsV1>(new WorkParametersV1(Id), HttpContext.RequestAborted);
            return work.WantedItemId ?? throw new KeyNotFoundException("The title is not wanted.");
        }

        // The reads run together in two rounds, the title with its management, then what they name: its targets in one read, the choices of the edit dialog and the
        // tab's lists. Chosen tags the first page of choices lacks come in one more read.
        protected override async Task LoadDataAsync()
        {
            var ct = HttpContext.RequestAborted;
            var workTask = read.ExecuteAsync<WorkDetailsV1>(new WorkParametersV1(Id), ct);
            var managementTask = readManagement.ExecuteAsync<WorkManagementV1>(new WorkParametersV1(Id), ct);
            await Task.WhenAll(workTask, managementTask);
            _work = await workTask;
            var grouped = texts.CanGroupUnits() && (!Managed || Tab == WorkTab.Metadata);
            if (!Managed)
            {
                if (grouped) _groups = await readGroups.ExecuteAsync<BaseDataList<WorkUnitGroupV1>>(new WorkParametersV1(Id), ct);
                return;
            }

            _management = await managementTask;
            var wantedItemId = texts.CanManageWanted() ? _management.WantedItemId : null;

            // A game is wanted per platform; each target has its own settings to edit.
            long[] platforms = _management.MediaTypeId == MediaType.Game && CanAcquire && texts.CanManageWanted()
                ? [.. _management.Groups.Where(group => group.WantedItemId is not null).Select(group => group.WantedItemId!.Value)]
                : [];
            long[] targetIds = [.. (wantedItemId is { } own ? platforms.Prepend(own) : platforms).Distinct()];
            var choices = wantedItemId is not null && CanAcquire;
            var targetsTask = ReadWhenAsync(targetIds.Length > 0, () => readTargets.ExecuteAsync<BaseDataList<WantedDetailsV1>>(new ReadWantedItemsParametersV1(targetIds), ct));
            var groupsTask = ReadWhenAsync(grouped, () => readGroups.ExecuteAsync<BaseDataList<WorkUnitGroupV1>>(new WorkParametersV1(Id), ct));
            var languagesTask = ReadWhenAsync(wantedItemId is not null && _work is { MediaTypeId: MediaType.Book, MediaSubtypeId: not MediaSubtype.Manga },
                () => readLanguages.ExecuteAsync<WantedLanguagesV1>(new WantedItemParametersV1(wantedItemId!.Value), ct));
            var releasesTask = ReadWhenAsync(wantedItemId is not null && Tab == WorkTab.History, () => readReleases.ExecuteAsync<BaseDataList<WantedReleaseV1>>(new WantedItemParametersV1(wantedItemId!.Value), ct));
            var profilesTask = ReadWhenAsync(choices, () => profiles.ExecuteAsync<BaseDataList<AcquisitionProfileDetailsV1>>(new ReadAcquisitionProfilesParametersV1(wantedItemId!.Value), ct));
            var librariesTask = ReadWhenAsync(choices, () => libraries.ExecuteAsync<BaseDataList<WantedLibraryV1>>(new WantedItemParametersV1(wantedItemId!.Value), ct));
            var tagsTask = ReadWhenAsync(choices, () => tags.ExecuteAsync<PageResult<AcquisitionTagDetailsV1>>(new ReadAcquisitionTagsParametersV1(1, automatic: false), ct));
            var eventsTask = ReadWhenAsync(Tab == WorkTab.History, () => readEvents.ExecuteAsync<PageResult<ActivityEventV1>>(new ReadActivityEventsParametersV1(Id, Math.Max(1, HistoryPage)), ct));
            await Task.WhenAll(targetsTask, groupsTask, languagesTask, releasesTask, profilesTask, librariesTask, tagsTask, eventsTask);

            var targets = (await targetsTask)?.ToDictionary(target => target.Id) ?? [];
            _wanted = wantedItemId is { } wanted ? targets.GetValueOrDefault(wanted) : null;
            foreach (var platform in platforms.Where(targets.ContainsKey)) _platformTargets[platform] = targets[platform];
            _groups = await groupsTask ?? _groups;
            _languages = await languagesTask;
            _releases = await releasesTask ?? _releases;
            _profiles = await profilesTask ?? _profiles;
            _libraries = await librariesTask ?? _libraries;
            _events = await eventsTask;
            if (await tagsTask is { } page && _wanted is { } target)
            {
                var listed = page.Items.ToList();
                long[] missing = [.. (_choice?.TagIds ?? target.TagIds).Where(id => !listed.Any(item => item.Id == id)).Distinct().Take(100)];
                if (missing.Length > 0)
                {
                    var found = (await tags.ExecuteAsync<PageResult<AcquisitionTagDetailsV1>>(new ReadAcquisitionTagsParametersV1(1, 100, missing), ct)).Items.ToDictionary(item => item.Id);
                    listed.AddRange(missing.Where(found.ContainsKey).Select(id => found[id]));
                }

                _tagChoices = listed.Where(item => item.AutoKey is null).Select(item => new SelectOption(item.Id.ToString(CultureInfo.InvariantCulture), item.Label)).ToArray();
                _autoTags = [.. listed.Where(item => item.AutoKey is not null).Select(item => Profiles.TagLabels.Label(item, texts))];
            }
        }

        private static async Task<TResult?> ReadWhenAsync<TResult>(bool shown, Func<Task<TResult>> read) where TResult : class => shown ? await read() : null;
    }
}
