using System.Globalization;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.Browser.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Service.Admin.Activity.V1;
using Jularr.Frontend.Framework;
using Jularr.Frontend.Modules.Live;
using Jularr.Backend.Service.Admin.Storage.V1;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Jularr.Frontend.Pages.Admin.Queue
{
    // The queue as Sonarr's: the media-type bar on top, the entry's views (Queue, History, Blocked), then one table of the open downloads, each row with its state, title,
    // episode, quality, language, protocol, time left and progress, what a person can do with it and a drawer of details. A failed download is not in it: it is blocked when the
    // release was at fault, its target searched again and the failure kept in the History. An import that waits for a person stays with an orange warning and its reason,
    // a grab its indexer limited waits until the pause ends. Scans, imports and background jobs are the Maintenance entry's Tasks.
    public sealed partial class QueueModel(ReadActivityV1 read, RetryActivityV1 retry, DismissActivityV1 dismiss, SaveActivitySourceLinkV1 sourceLink,
        PauseActivityDownloadV1 pause, RetryActivityImportV1 retryImport, RemoveActivityDownloadsV1 removeMany, ApplyActivityDownloadsV1 apply, PrioritizeActivityDownloadsV1 prioritize, PauseActivityQueueV1 pauseQueue, ReadTorrentFilesV1 torrentFiles, FindManualImportWorksV1 find, ReadManualImportWorkV1 readWork,
        ReadManualImportFilesV1 readFiles, PreviewManualImportV1 preview, RunManualImportV1 run, ReadManualImportDownloadV1 readDownload, RunManualImportDownloadV1 runDownload, ReadStorageMountsV1 mounts,
        ReadStorageMountV1 mount, ReadStorageDirectoriesV1 directories, ReadStorageLocalPathsV1 localPaths, IAntiforgery antiforgery, UiText texts, FrontendAssets assets, ILogger<QueueModel> logger) : JularrPage
    {
        private PageResult<ActivityItemV1>? _items;
        private BaseDataList<TorrentFileV1>? _openedTorrentFiles;
        private const string BulkForm = "queue-bulk";
        private const string BulkRemoveDialog = "queue-remove-selected";
        private const string PriorityDialog = "queue-priority";
        private bool _torrentFileLookupFailed;

        [BindProperty(SupportsGet = true)]
        public int PageNumber { get; set; } = 1;

        // Addresses of the former filters (a notice's `?Filter=Waiting`) still lead here; only the history moved to its own page.
        [BindProperty(SupportsGet = true)]
        public ActivityFilterType Filter { get; set; } = ActivityFilterType.All;

        // Media types as slugs of the type bar, repeated or separated by commas; none shows all of them.
        [BindProperty(SupportsGet = true, Name = "type")]
        public string[] Types { get; set; } = [];

        // The entry whose drawer is open: its address works without script, with script the drawer opens in place.
        [BindProperty(SupportsGet = true, Name = "operation")]
        public long? OpenOperationId { get; set; }

        // The entry whose remove dialog is open (the row's bin); with script it opens over the queue in place.
        [BindProperty(SupportsGet = true, Name = "remove")]
        public long? RemoveId { get; set; }

        // The filter by why an entry stands there (Sonarr's queue filter); none shows every entry.
        [BindProperty(SupportsGet = true, Name = "reason")]
        public QueueReasonType? ReasonFilterId { get; set; }

        [BindProperty(SupportsGet = true, Name = "files")]
        public bool ShowFiles { get; set; }

        private QueueViews? _views;

        private QueueViews Views => _views ??= new QueueViews(Types, texts, Request);

        // The queue holds what is open, which is a few dozen entries: one read takes up to the most a read allows, what needs a person first.
        private const int QueueSize = PageRequest.MaximumPageSize;

        protected override void Define(Page page)
        {
            page.Title("admin.queue.title");
            page.Navigation("nav.admin");
            page.Asset("Pages/Admin/Queue/Queue.entry.scss");
            page.Asset("Framework/Components/LiveProgress.entry.ts");
            page.Asset("Framework/Components/Truncated.entry.ts");
            page.Asset("Framework/Components/Drawer.entry.ts");
            page.Asset("Framework/Components/ActionDock.entry.ts");
            page.Asset("Framework/Components/Modal.entry.ts");
            page.Asset("Pages/Admin/Queue/Queue.entry.ts");
            page.Asset("Framework/Components/ChoiceSelect.entry.ts");
            var csrf = antiforgery.GetAndStoreTokens(HttpContext).RequestToken;

            // The media-type bar, then the row of the entry's views with the files switch, then the one table (or, in the files view, the torrent downloads).
            page.NoPageRow();
            page.Content.Add(new MediaTypeBar(assets, Views.Scopes.ListedSlugs, Views.Scopes.ChosenSlugs, "library.scope.", types => Address(types: types)));
            page.Content.Add(ShowFiles ? new ListToolbar(Views.Tabs(), Modes()) : new ListToolbar(Views.Tabs(), ReasonFilter(), Modes()));

            if (_items is { } items)
            {
                var empty = new Div(new IconTile(Glyph("search", 22), UiTone.Neutral), new P(new Text(ShowFiles ? "activity.files.noJobs" : "activity.empty.Queue")));
                var list = new ListPanel("activity.list", Columns(), [.. items.Items.Select(item => QueueRow(item, csrf))], empty).Modifier("activity-list activity-queue");
                page.Content.Add(ShowFiles ? list.Paged() : list);
                if (!ShowFiles && items.Items.Count == QueueSize) page.Content.Add(new P(new Text("activity.limit")).Class("list-notice"));
                page.Content.AddRange(items.Items.Select(item => DrawerOf(item, csrf)));
            }

            if (FormError is not null && !IsImporting) page.Content.Add(new P(new Text(FormError.ResourceKey)).Attribute("role", "alert"));

            // The manual import is a dialog over the queue with its own dock; the queue's waits behind it.
            if (IsImporting && Manages) ImportDialog(page, csrf!);
            else
            {
                if (Selects)
                {
                    page.Content.Add(new PostForm(Address(handler: "Bulk"), csrf, []).Attribute("id", BulkForm));
                    page.Content.Add(BulkRemove());
                    if (HasPriorities) page.Content.Add(PriorityChoice());
                    page.Content.Add(RemoveDialog(RemoveId is { } removing ? _items?.Items.FirstOrDefault(item => item.Id == removing) : null, csrf));
                }

                page.Content.Add(Dock(csrf));
            }
        }

        private bool Manages => texts.Can("acquisition.manage", "Acquisition");

        // The queue's rows are chosen as Sonarr's: a box on each, all of them in the head, shift-click for a range; the files view has none.
        private bool Selects => Manages && !ShowFiles && _items is { Items.Count: > 0 };

        // A priority is for a client that has them (SABnzbd).
        private bool HasPriorities => _items?.Items.Any(item => item.DownloadClientKindId is { } kind && DownloadClientKinds.HasPriorities(kind)) == true;

        // Sonarr's columns: the state, the title, the episode and its title, quality, language, protocol, time left, progress and the actions; the narrower the list, the fewer.
        private ListColumn[] Columns() =>
        [
            new("table.status", ListRole.Status, Head: new Span(new Text("table.status")).Class("visually-hidden")),
            new("activity.item", ListRole.Main, Head: Selects ? ListIdentity.SelectAllHead(new Text("activity.item"), "queue.selectAll") : null), new("queue.episode", ListRole.Data, 2), new("queue.episodeTitle", ListRole.Data, 1),
            new("queue.quality", ListRole.Data, 2), new("queue.language", ListRole.Data, 1), new("queue.protocol", ListRole.Data, 1), new("queue.timeLeft"), new("queue.progress"),
            new("common.actions", ListRole.Actions)
        ];

        // Why the entries stand there: all, downloading, each kind of wait, the indexer's pause; the chosen media types stay.
        private IUiComponent ReasonFilter()
        {
            var keep = new Dictionary<string, string>();
            if (Views.Scopes.Parameter(Views.Scopes.Picked) is { } types) keep["type"] = types;
            return new ChoiceSelect("/Admin/Queue", "reason", "queue.reason",
                [new ChoiceOption("queue.reason.all", "", ReasonFilterId is null), .. Enum.GetValues<QueueReasonType>().Select(reason => new ChoiceOption("queue.reason." + reason, reason.ToString(), ReasonFilterId == reason))], keep);
        }

        // The queue's own switch: the queue or the torrent files of its downloads.
        private ViewSwitch Modes() => new("activity.views",
        [
            new ViewChoice("activity.view.queue", Address(), Glyph("download", 16), !ShowFiles),
            new ViewChoice("activity.files", Address(files: true), Glyph("folder", 16), ShowFiles)
        ]);

        // The whole queue's pause and resume float at the bottom with the paging, as on every admin list, and the manual import of any folder.
        private ActionDock Dock(string? csrf)
        {
            var actions = new List<IUiComponent>();
            if (!ShowFiles && _items is { Items.Count: > 0 })
            {
                actions.Add(QueueButton("PauseAll", "pause", "activity.pauseAll", csrf));
                actions.Add(QueueButton("ResumeAll", "play", "activity.resumeAll", csrf));
            }

            // As Sonarr's queue: any folder is imported by hand.
            if (Manages)
            {
                actions.Add(new A(Glyph("folder", 16), new Span(new Text("admin.manualImport.title")).Class("action-dock__text")).Class("button").Attribute("href", ImportAddress()));
            }

            return new ActionDock(assets, "activity.actions", actions, Selects ? Bulk() : null);
        }

        // The chosen rows, as Sonarr's bar: remove (Sonarr's dialog), read the waiting imports again, a priority where the client has them, and clear the choice.
        private List<IUiComponent> Bulk()
        {
            var bulk = new List<IUiComponent>
            {
                Modal.Opener(new Button(Glyph("trash", 16), new Span(new Text("queue.remove")).Class("action-dock__text")).Class("button button--danger"), BulkRemoveDialog),
                new Button(Glyph("sync", 16), new Span(new Text("activity.retryImport")).Class("action-dock__text")).Submit().Attribute("form", BulkForm).Attribute("name", "bulk").Attribute("value", "Retry")
            };
            if (HasPriorities) bulk.Add(Modal.Opener(new Button(Glyph("star", 16), new Span(new Text("queue.priority")).Class("action-dock__text")), PriorityDialog));
            bulk.Add(new Button(Glyph("close", 18)).IconOnly(texts["downloads.clearSelection"]).Attribute("title", texts["downloads.clearSelection"]).Attribute("data-dock-clear", ""));
            return bulk;
        }

        // Sonarr's remove dialog: how the entries leave (from the client, or only ignored when their import waits) and whether their releases are blocked, each choice with its line.
        // The row's bin opens it for its entry: with script at once (Queue.entry.ts puts the entry in), without it the bin's address opens it filled in.
        // The bar's opens it for the chosen ones, whose boxes belong to the bulk form.
        private IUiComponent RemoveDialog(ActivityItemV1? item, string? csrf) => new Modal(assets, "queue-remove", "queue.remove.one",
            [new P(new ValueText(item is null ? "" : string.Format(CultureInfo.CurrentCulture, texts["queue.remove.question"], item.WorkTitle ?? item.Title)))
                    .Class("queue-remove__intro").Attribute("data-queue-remove-question", texts["queue.remove.question"]),
                new PostForm(Address(handler: "Remove"), csrf, [("operationId", item?.Id.ToString(CultureInfo.InvariantCulture) ?? "")],
                    RemovalChoices(null, item?.CanRetryImport ?? true), RemoveActions(null))],
            open: item is not null, returnTo: item is null ? null : Address());

        private IUiComponent BulkRemove() => new Modal(assets, BulkRemoveDialog, "queue.remove.selected",
            [new P(new Text("queue.remove.selectedQuestion")).Class("queue-remove__intro"), RemovalChoices(BulkForm, true), RemoveActions(BulkForm)]);

        private IUiComponent RemovalChoices(string? form, bool canIgnore) => new Div(
            new Fieldset(new Legend(new Text("queue.remove.method")),
                Choice(form, "queueRemovalMethodTypeId", nameof(QueueRemovalMethodType.RemoveFromClient), "queue.remove.fromClient", "queue.remove.fromClientHint", true),
                Choice(form, "queueRemovalMethodTypeId", nameof(QueueRemovalMethodType.Ignore), "queue.remove.ignore", "queue.remove.ignoreHint", false, disabled: !canIgnore, ignore: true)).Class("queue-remove__group"),
            new Fieldset(new Legend(new Text("queue.remove.blocklist")), new P(new Text("queue.remove.blocklistHelp")).Class("queue-remove__help"),
                Choice(form, "queueBlocklistMethodTypeId", nameof(QueueBlocklistMethodType.DoNotBlocklist), "queue.remove.doNotBlock", "queue.remove.doNotBlockHint", true),
                Choice(form, "queueBlocklistMethodTypeId", nameof(QueueBlocklistMethodType.BlocklistAndSearch), "queue.remove.blockAndSearch", "queue.remove.blockAndSearchHint", false),
                Choice(form, "queueBlocklistMethodTypeId", nameof(QueueBlocklistMethodType.BlocklistOnly), "queue.remove.blockOnly", "queue.remove.blockOnlyHint", false)).Class("queue-remove__group")).Class("queue-remove");

        // One choice as a row: the round box, its name and under it what it does.
        private static IUiComponent Choice(string? form, string name, string value, string labelKey, string hintKey, bool chosen, bool disabled = false, bool ignore = false)
        {
            var input = new Input().Attribute("type", "radio").Attribute("name", name).Attribute("value", value);
            if (form is not null) input.Attribute("form", form);
            if (chosen) input.Attribute("checked", "checked");
            if (disabled) input.Attribute("disabled", "disabled");
            if (ignore) input.Attribute("data-queue-ignore", "");
            return new Label(input, new Span(new Strong(new Text(labelKey)), new Small(new Text(hintKey))).Class("queue-remove__text")).Class("queue-remove__choice");
        }

        private IUiComponent RemoveActions(string? form)
        {
            var remove = new Button(new Text("queue.remove")).Warn().Submit();
            if (form is not null) remove.Attribute("form", form).Attribute("name", "bulk").Attribute("value", "Remove");
            return new Div(new Button(new Text("common.cancel")).Attribute("data-dialog-close", "").Attribute("type", "button"), remove).Class("ui-form__actions");
        }

        // The chosen rows take one of the four priorities; a client without priorities leaves its rows as they are.
        private IUiComponent PriorityChoice() => new Modal(assets, PriorityDialog, "queue.priority",
            [new Div([new Button(new Text("common.cancel")).Attribute("data-dialog-close", "").Attribute("type", "button"), .. Enum.GetValues<DownloadPriorityType>().Reverse().Select(priority =>
                (IUiComponent)new Button(new Text("downloads.priority." + priority)).Submit().Attribute("form", BulkForm).Attribute("name", "priority").Attribute("value", priority.ToString()))]).Class("ui-form__actions")]);

        private sealed class Fieldset(params IUiComponent[] children) : HtmlElement("fieldset", children);

        private sealed class Legend(params IUiComponent[] children) : HtmlElement("legend", children);

        private IUiComponent QueueButton(string handler, string icon, string labelKey, string? csrf) =>
            new PostForm(Address(handler: handler), csrf, [], new Button(Glyph(icon, 16), new Span(new Text(labelKey)).Class("action-dock__text")).Submit());

        // A grab its indexer limited is no failure: it waits for the indexer's pause, and the stream knows nothing of it.
        private static bool Limited(ActivityItemV1 item) => item.WaitUntil is not null;

        // A download that waits for a person (an import in doubt, a check at the source, a storage to set up) wears the orange warning.
        private static bool Warns(ActivityItemV1 item) => item.IsWaiting;

        // The state as an icon in the phase's tone; its word stays for assistive technology and shows on the phone card. The stream keeps both current.
        private IUiComponent State(ActivityItemV1 item)
        {
            if (Limited(item))
            {
                return new Span(Glyph("clock", 16), new Span(new Text("queue.limited")).Class("queue-state__label"))
                    .Class("queue-state list-phase").Attribute("data-phase", "queued");
            }

            var says = OperationState.Says(item);
            var phase = OperationState.Phase(item);
            return new Span(Glyph(Warns(item) ? "alert" : OperationState.PhaseIcon(phase), 16),
                    OperationState.LivePart("status", LiveEntities.OperationStatus(texts, item.IsWaiting, item.OperationStatusTypeId, says ? null : item.DownloadStateTypeId), "queue-state__label"))
                .Class("queue-state list-phase").Attribute("data-live", LiveKeys.Operation(item.Id)).Attribute("data-phase", phase);
        }

        // The work first; under it why it waits (orange) or until when the indexer pauses, else the release.
        private IUiComponent Identity(ActivityItemV1 item)
        {
            IUiComponent title = item.WorkId is { } workId
                ? new A(new Truncated(item.WorkTitle ?? "")).Class("list-identity__title").Attribute("href", "/Admin/Works/" + workId.ToString(CultureInfo.InvariantCulture))
                : new Truncated(item.Title);
            IUiComponent line = Limited(item)
                ? new Span(new ValueText(texts["queue.limitedUntil"] + " "), new LocalTime(item.WaitUntil!.Value, "time")).Class("queue-reason")
                : Warns(item)
                    ? new Span(new ValueText(LiveEntities.Reason(texts, item.OperationTypeId, item.ReasonKey))).Class("queue-reason queue-reason--warning").Attribute("data-live", LiveKeys.Operation(item.Id)).Attribute("data-live-text", "reason")
                    : item.WorkId is null ? new Text("operation.type.Download") : new Truncated(item.Title);
            // The phone card has no progress column: the bar and the time left stand under the title there.
            IUiComponent? phone = Limited(item) || OperationState.Says(item) || item.ProgressPercent is null ? null
                : new Div(Progress(item), TimeLeft(item)).Class("queue-progress-phone");
            // The box marks an entry whose import waits: only those can be ignored instead of removed from the client.
            var select = Selects ? ListIdentity.Select("operationIds", item.Id.ToString(CultureInfo.InvariantCulture), BulkForm, "queue.select") : null;
            if (select is not null && item.CanRetryImport) select.Attribute("data-queue-ignorable", "");
            return new ListIdentity(new IconTile(Glyph("download"), UiTone.Info), title, line, phone, select);
        }

        // S01E05, S01E05–E07 or the season of a pack; a volume and its chapter for books; a film has none.
        private string Episode(ActivityItemV1 item)
        {
            static string Two(int number) => number.ToString("00", CultureInfo.InvariantCulture);
            if (item.MediaTypeId == MediaType.Series)
            {
                if (item.ParentUnitNumber is not { } season) return "";
                return item.UnitStart is { } first
                    ? "S" + Two(season) + "E" + Two(first) + (item.UnitEnd is { } last && last != first ? "–E" + Two(last) : "")
                    : "S" + Two(season);
            }

            var parts = new List<string>();
            if (item.ParentUnitNumber is { } volume) parts.Add(string.Format(CultureInfo.CurrentCulture, texts["queue.volume"], volume));
            if (item.UnitStart is { } start) parts.Add(string.Format(CultureInfo.CurrentCulture, texts["queue.chapter"], start + (item.UnitEnd is { } end && end != start ? "–" + end.ToString(CultureInfo.CurrentCulture) : "")));
            return string.Join(" · ", parts);
        }

        // Usenet, torrent or a direct source, by the client that fetches it.
        private static string? Protocol(ActivityItemV1 item) => item.DownloadClientKindId switch
        {
            DownloadClientKind.Usenet or DownloadClientKind.Sabnzbd => "Usenet",
            DownloadClientKind.Qbittorrent or DownloadClientKind.Torrent => "Torrent",
            DownloadClientKind.Direct => "Direct",
            _ => null
        };

        private static IUiComponent Value(string? text) => string.IsNullOrEmpty(text)
            ? new Span(new ValueText("–")).Class("list-value list-value--dim")
            : new Span(new Truncated(text)).Class("list-value list-value--fill");

        // How long it still takes; the stream keeps it current.
        private IUiComponent TimeLeft(ActivityItemV1 item)
        {
            var says = Limited(item) || OperationState.Says(item);
            var text = says ? "" : LiveFacts.Eta(item.EtaSeconds);
            var part = new Span(new ValueText(text.Length == 0 ? "–" : text)).Class("list-value queue-eta").Attribute("data-live-text", "eta");
            return Limited(item) ? part : new Span(part).Attribute("data-live", LiveKeys.Operation(item.Id));
        }

        // A bar of how far it is with its percent; one that says why it waits has none, as the stream sets it, so the row keeps its height.
        private IUiComponent Progress(ActivityItemV1 item)
        {
            var percent = Limited(item) || OperationState.Says(item) ? null : item.ProgressPercent;
            var cell = new Div(OperationState.LiveBar(percent), OperationState.LivePart("percent", LiveEntities.Percent(percent), "queue-progress__percent")).Class("queue-progress");
            return Limited(item) ? cell : cell.Attribute("data-live", LiveKeys.Operation(item.Id));
        }

        private ListRow QueueRow(ActivityItemV1 item, string? csrf)
        {
            var episode = Episode(item);
            var languages = string.Join(", ", item.Languages);
            var protocol = Protocol(item) is { } kind ? texts["wanted.search.protocol." + kind] : null;

            // The phone card: the state beside the title, the facts of the dropped columns in one line.
            var facts = new List<IUiComponent>();
            if (episode.Length > 0) facts.Add(ListPanel.Fact("queue.episode", new ValueText(episode + (item.UnitTitle is { } named ? " · " + named : ""))));
            if (item.QualityKey is { } quality) facts.Add(ListPanel.Fact("queue.quality", new ValueText(quality)));
            if (languages.Length > 0) facts.Add(ListPanel.Fact("queue.language", new ValueText(languages)));
            if (protocol is not null) facts.Add(ListPanel.Fact("queue.protocol", new ValueText(protocol)));

            var row = new ListRow([State(item), Identity(item), Value(episode), Value(item.UnitTitle), Value(item.QualityKey), Value(languages), Value(protocol), TimeLeft(item), Progress(item), RowActions(item, csrf)], facts);
            if (Warns(item)) row.Tinted(UiTone.Warning);
            return row;
        }

        // The usual one click: read again or go on; everything else is in the drawer.
        private IUiComponent RowActions(ActivityItemV1 item, string? csrf)
        {
            var actions = new List<IUiComponent>();
            if (!Limited(item))
            {
                if (item.CanRetryImport) actions.Add(IconAction(item, "RetryImport", "sync", "activity.retryImport", csrf));
                if (item.CanImportManually) actions.Add(IconLink("folder", "activity.importManually", ImportAddress(operationId: item.Id)));
                if (item.ManualUrl is not null) actions.Add(Drawer.Opener(new A(Glyph("link", 18)).Class("button button--icon").Attribute("href", Address(operation: item.Id)).TextAttribute("aria-label", "activity.source.check").TextAttribute("title", "activity.source.check"), DrawerId(item)));
                if (item.CanPause) actions.Add(item.DownloadStateTypeId == DownloadStateType.Paused ? IconAction(item, "Resume", "play", "activity.resume", csrf) : IconAction(item, "Pause", "pause", "activity.pause", csrf));
                if (item.CanBrowseFiles) actions.Add(IconLink("folder", "activity.files.view", Address(operation: item.Id) + "&files=true"));
            }

            if (Selects) actions.Add(RemoveLink(item, new A(Glyph("trash", 18)).Class("button button--icon button--danger").TextAttribute("aria-label", "queue.remove").TextAttribute("title", "queue.remove")));
            actions.Add(Drawer.Opener(new A(Glyph("dots", 18)).Class("button button--icon").Attribute("href", Address(operation: item.Id)).TextAttribute("aria-label", "activity.details").TextAttribute("title", "activity.details"), DrawerId(item)));
            return new Div([.. actions]).Class("list-actions");
        }

        private static string DrawerId(ActivityItemV1 item) => "activity-" + item.Id.ToString(CultureInfo.InvariantCulture);

        private IUiComponent IconLink(string icon, string labelKey, string href) =>
            new A(Glyph(icon, 18)).Class("button button--icon").Attribute("href", href).TextAttribute("aria-label", labelKey).TextAttribute("title", labelKey);

        private IUiComponent IconAction(ActivityItemV1 item, string handler, string icon, string labelKey, string? csrf) =>
            new PostForm(Address(handler: handler) + "&operationId=" + item.Id.ToString(CultureInfo.InvariantCulture), csrf, [], new Button(Glyph(icon, 18)).IconOnly(texts[labelKey]).Submit().Attribute("title", texts[labelKey]));

        private IUiComponent Glyph(string name, int size = 20) => new Icon(name, assets, size);

        private string FileReason(string? reason) => reason is not null && texts.Has("acquisition.file." + reason) ? texts["acquisition.file." + reason] : texts["acquisition.file.unknown"];

        // One entry from the right: how far it is, what it is, and everything a person can do with it; the drawer of the entry its address names stands open.
        private IUiComponent DrawerOf(ActivityItemV1 item, string? csrf)
        {
            var says = OperationState.Says(item);
            var phase = OperationState.Phase(item);
            var state = new Div(new StateChip(OperationState.LivePart("status", LiveEntities.OperationStatus(texts, item.IsWaiting, item.OperationStatusTypeId, says ? null : item.DownloadStateTypeId), "state-chip__live"), UiTone.Neutral, Glyph(OperationState.PhaseIcon(phase), 14)),
                OperationState.LiveBar(says ? null : item.ProgressPercent),
                OperationState.LivePart("speed", says ? "" : LiveEntities.OperationSpeed(texts, item.OperationStatusTypeId, item.DownloadStateTypeId, item.BytesPerSecond), "live-progress__facts"),
                OperationState.LivePart("detail", says ? "" : LiveEntities.OperationDetail(item.ProgressPercent, item.SizeBytes, item.RemainingBytes, item.EtaSeconds), "live-progress__facts"),
                OperationState.LivePart("reason", says ? LiveEntities.Reason(texts, item.OperationTypeId, item.ReasonKey) : "", "live-progress__facts"))
                .Class("live-progress list-phase activity-status activity-status--drawer").Attribute("data-live", LiveKeys.Operation(item.Id)).Attribute("data-phase", phase);

            var facts = new List<(string, IUiComponent)>();
            // The drawer has room: the release wraps whole instead of carrying its text twice for a tip.
            if (item.WorkId is not null) facts.Add(("activity.release", new ValueText(item.Title)));
            if (item.ConnectionName is { } client) facts.Add(("activity.client", new ValueText(client)));
            if (item.IndexerName is { } indexer) facts.Add(("activity.indexer", new ValueText(indexer)));
            if (item.SizeBytes is { } size) facts.Add(("activity.size", new ValueText(ByteSize.Format(size))));
            facts.Add(("operation.created", new LocalTime(item.CreatedAt)));

            var body = new List<IUiComponent> { Drawer.State("table.status", state), Drawer.Facts([.. facts]) };
            if (item.UnmatchedFiles is { Length: > 0 } unmatched)
            {
                // Each file with why it was not placed.
                body.Add(Drawer.Block("activity.unmatched", new Div([.. unmatched.Select((path, index) => new Div(new Truncated(path[(path.LastIndexOf('/') + 1)..]),
                    new Span(new ValueText(FileReason(item.UnmatchedFileReasons?.ElementAtOrDefault(index)))).Class("list-value list-value--dim")).Class("activity-file-row activity-file-row--reason"))])));
            }

            if (item.OperationStatusTypeId != OperationStatusType.Failed)
            {
                if (item.ManualUrl is { } manual) body.Add(Drawer.Block("activity.source.check", ManualLink(item, manual, csrf)));
            }

            if (item.CanBrowseFiles)
            {
                if (item.SabnzbdConnectionId is { } sabnzbdConnectionId)
                {
                    body.Add(Drawer.Block("activity.files",
                        new A(Glyph("folder", 16), new Text("console.files")).Class("button button--soft")
                            .Attribute("href", "/Admin/Downloads/Clients?PageNumber=1&AcquisitionConnectionId="
                                + sabnzbdConnectionId.ToString(CultureInfo.InvariantCulture) + "&Pane=files")));
                }
                else if (OpenOperationId == item.Id && ShowFiles)
                {
                    IUiComponent files = _torrentFileLookupFailed
                        ? new P(new Text("activity.files.unavailable"))
                        : _openedTorrentFiles is { Count: > 0 } available
                            ? new Div([.. available.Select(file =>
                                new Div(new Truncated(file.Name),
                                    new Span(new ValueText(ByteSize.Format(file.SizeBytes) + " · "
                                        + file.ProgressPercent.ToString(CultureInfo.InvariantCulture) + "%"))
                                        .Class("list-value")).Class("activity-file-row"))])
                            : new P(new Text("activity.files.empty"));
                    body.Add(Drawer.Block("activity.files", files));
                }
                else
                {
                    body.Add(new A(new Text("activity.files.view")).Class("button button--soft")
                        .Attribute("href", Address(operation: item.Id) + "&files=true"));
                }
            }

            return new Drawer(assets, DrawerId(item), [new DrawerPane("details", "activity.details", "activity.details", "info", body, [.. PanelActions(item, csrf)], null, item.WorkTitle ?? item.Title)],
                sheet: true, closeHref: Address(), open: OpenOperationId == item.Id);
        }

        // A failure is retried or put aside; a waiting download is read again, assigned by hand or taken out; a running one is told to wait or taken out.
        private IEnumerable<IUiComponent> PanelActions(ActivityItemV1 item, string? csrf)
        {
            if (item.OperationStatusTypeId == OperationStatusType.Failed)
            {
                yield return Action(item, "Retry", "activity.retry", csrf, primary: true);
                yield return Action(item, "Dismiss", "activity.dismiss", csrf);
                yield break;
            }

            if (item.CanImportManually) yield return new A(new Text("activity.importManually")).Class("button").Attribute("href", ImportAddress(operationId: item.Id));
            if (item.CanRetryImport) yield return Action(item, "RetryImport", "activity.retryImport", csrf);
            if (item.CanPause) yield return item.DownloadStateTypeId == DownloadStateType.Paused ? Action(item, "Resume", "activity.resume", csrf, primary: true) : Action(item, "Pause", "activity.pause", csrf, primary: true);
            if (Selects) yield return RemoveLink(item, new A(new Text("queue.remove")).Class("button button--danger"));
        }

        // The bin of an entry: its address opens the remove dialog without script; the data the script fills the dialog with.
        private HtmlElement RemoveLink(ActivityItemV1 item, HtmlElement link)
        {
            link.Attribute("href", Address(remove: item.Id)).Attribute("data-queue-remove", item.Id.ToString(CultureInfo.InvariantCulture)).Attribute("data-queue-title", item.WorkTitle ?? item.Title)
                .Attribute("aria-haspopup", "dialog").Attribute("aria-controls", "queue-remove");
            return item.CanRetryImport ? link.Attribute("data-queue-ignorable", "") : link;
        }

        private IUiComponent Action(ActivityItemV1 item, string handler, string labelKey, string? csrf, bool primary = false)
        {
            var button = new Button(new Text(labelKey)).Submit();
            return new PostForm(Address(handler: handler) + "&operationId=" + item.Id.ToString(CultureInfo.InvariantCulture), csrf, [], primary ? button.Primary() : button);
        }

        // The shared browser resumes automatic links; pasting a file URL remains an optional fallback.
        private IUiComponent ManualLink(ActivityItemV1 item, string manual, string? csrf) => new Div(
            new Form<BrowserParametersV1>(form => form.Submit("admin.browser.manualOpen"),
                "/Admin/Browser?handler=OpenDownloadView&operationId=" + item.Id.ToString(CultureInfo.InvariantCulture), csrf, new BrowserParametersV1()),
            new A(new Text("activity.openSource")).Class("button").Attribute("href", manual).Attribute("target", "_blank").Attribute("rel", "noopener noreferrer"),
            new Form<SaveActivitySourceLinkDataV1>(form =>
            {
                form.Text(data => data.SourceLinkUrl, "activity.fileLink");
                form.Submit("activity.continueDownload");
            }, Address(handler: "SourceLink") + "&operationId=" + item.Id.ToString(CultureInfo.InvariantCulture), csrf, new SaveActivitySourceLinkDataV1(""),
                FormError?.Field == nameof(SaveActivitySourceLinkDataV1.SourceLinkUrl) ? FormError : null)).Class("activity-source-check");

        public async Task<IActionResult> OnGetAsync()
        {
            // The finished downloads are the History view now.
            if (Filter == ActivityFilterType.History) return LocalRedirect(Views.Address("/Admin/Queue/History"));
            await LoadDataAsync();
            PreparePage();
            return Page();
        }

        public async Task<IActionResult> OnPostRetryAsync([BindRequired] long operationId)
        {
            await retry.ExecuteAsync<UpdateResult>(new ActivityOperationParametersV1(operationId), default, HttpContext.RequestAborted);
            return LocalRedirect(Address());
        }

        // The remove dialog of one entry; without a choice it is removed from the client and its release stays allowed, as Sonarr's defaults.
        public async Task<IActionResult> OnPostRemoveAsync([BindRequired] long operationId, QueueRemovalMethodType queueRemovalMethodTypeId = QueueRemovalMethodType.RemoveFromClient,
            QueueBlocklistMethodType queueBlocklistMethodTypeId = QueueBlocklistMethodType.DoNotBlocklist)
        {
            await RemoveManyAsync([operationId], queueRemovalMethodTypeId, queueBlocklistMethodTypeId);
            return LocalRedirect(Address());
        }

        // The chosen rows: removed with the dialog's choices, their imports read again, or a priority; none chosen does nothing.
        public async Task<IActionResult> OnPostBulkAsync(long[]? operationIds, string? bulk, DownloadPriorityType? priority,
            QueueRemovalMethodType queueRemovalMethodTypeId = QueueRemovalMethodType.RemoveFromClient, QueueBlocklistMethodType queueBlocklistMethodTypeId = QueueBlocklistMethodType.DoNotBlocklist)
        {
            if (operationIds is { Length: > 0 } ids)
            {
                if (priority is { } level && Enum.IsDefined(level))
                {
                    await prioritize.ExecuteAsync<UpdateResult>(new ApplyActivityDownloadsParametersV1(), new PrioritizeActivityDownloadsDataV1(ids, level), HttpContext.RequestAborted);
                }
                else if (bulk == "Remove")
                {
                    await RemoveManyAsync(ids, queueRemovalMethodTypeId, queueBlocklistMethodTypeId);
                }
                else if (bulk == "Retry")
                {
                    await apply.ExecuteAsync<UpdateResult>(new ApplyActivityDownloadsParametersV1(), new ApplyActivityDownloadsDataV1(ids, DownloadBulkActionType.Retry), HttpContext.RequestAborted);
                }
            }

            return LocalRedirect(Address());
        }

        private async Task RemoveManyAsync(long[] ids, QueueRemovalMethodType method, QueueBlocklistMethodType blocklist)
        {
            if (!Enum.IsDefined(method)) method = QueueRemovalMethodType.RemoveFromClient;
            if (!Enum.IsDefined(blocklist)) blocklist = QueueBlocklistMethodType.DoNotBlocklist;
            await removeMany.ExecuteAsync<UpdateResult>(new ApplyActivityDownloadsParametersV1(), new RemoveActivityDownloadsDataV1(ids, method, blocklist), HttpContext.RequestAborted);
        }

        public async Task<IActionResult> OnPostPauseAsync([BindRequired] long operationId) => await PauseAsync(operationId, true);

        public async Task<IActionResult> OnPostResumeAsync([BindRequired] long operationId) => await PauseAsync(operationId, false);

        private async Task<IActionResult> PauseAsync(long operationId, bool isPaused)
        {
            await pause.ExecuteAsync<UpdateResult>(new ActivityOperationParametersV1(operationId), new PauseActivityDownloadDataV1(isPaused), HttpContext.RequestAborted);
            return LocalRedirect(Address());
        }

        public async Task<IActionResult> OnPostPauseAllAsync() => await PauseQueueAsync(true);

        public async Task<IActionResult> OnPostResumeAllAsync() => await PauseQueueAsync(false);

        private async Task<IActionResult> PauseQueueAsync(bool isPaused)
        {
            await pauseQueue.ExecuteAsync<UpdateResult>(new PauseActivityQueueParametersV1(), new PauseActivityDownloadDataV1(isPaused), HttpContext.RequestAborted);
            return LocalRedirect(Address());
        }

        public async Task<IActionResult> OnPostRetryImportAsync([BindRequired] long operationId)
        {
            await retryImport.ExecuteAsync<UpdateResult>(new ActivityOperationParametersV1(operationId), default, HttpContext.RequestAborted);
            return LocalRedirect(Address());
        }

        public async Task<IActionResult> OnPostSourceLinkAsync([BindRequired] long operationId, string? sourceLinkUrl)
        {
            await sourceLink.ExecuteAsync<UpdateResult>(new ActivityOperationParametersV1(operationId), new SaveActivitySourceLinkDataV1(sourceLinkUrl ?? ""), HttpContext.RequestAborted);
            return LocalRedirect(Address());
        }

        public async Task<IActionResult> OnPostDismissAsync([BindRequired] long operationId)
        {
            await dismiss.ExecuteAsync<UpdateResult>(new ActivityOperationParametersV1(operationId), default, HttpContext.RequestAborted);
            return LocalRedirect(Address());
        }

        protected override async Task LoadDataAsync()
        {
            await LoadImportAsync();
            var (types, subtypes) = Views.Filter;
            _items = await read.ExecuteAsync<PageResult<ActivityItemV1>>(ShowFiles
                ? new ReadActivityParametersV1(page: Math.Max(1, PageNumber), torrentOnly: true, mediaTypeIds: types, mediaSubtypeIds: subtypes, queueOnly: true)
                : new ReadActivityParametersV1(pageSize: QueueSize, mediaTypeIds: types, mediaSubtypeIds: subtypes, queueOnly: true, queueReasonTypeId: ReasonFilterId is { } reason && Enum.IsDefined(reason) ? reason : null),
                    HttpContext.RequestAborted);
            if (ShowFiles && OpenOperationId is { } id
                && _items.Items.Any(item => item.Id == id && item.CanBrowseFiles && item.SabnzbdConnectionId is null))
            {
                try
                {
                    _openedTorrentFiles = await torrentFiles.ExecuteAsync<BaseDataList<TorrentFileV1>>(
                        new ActivityOperationParametersV1(id), HttpContext.RequestAborted);
                }
                catch (ServiceUnavailableException)
                {
                    _torrentFileLookupFailed = true;
                }
            }
        }

        // The page's own address with what was chosen (the media types, the paging and view of the files); defaults stay out of it.
        private string Address(int? pageNumber = null, IReadOnlyList<string>? types = null, string? handler = null, long? operation = null, bool? files = null, long? remove = null)
        {
            var more = new List<string>();
            var number = pageNumber ?? (types is null && files is null ? Math.Max(1, PageNumber) : 1);
            if (number > 1) more.Add("PageNumber=" + number.ToString(CultureInfo.InvariantCulture));
            if (files ?? (types is null && ShowFiles)) more.Add("files=true");
            else if (files is null && ReasonFilterId is { } reason && Enum.IsDefined(reason)) more.Add("reason=" + reason);
            if (handler is not null) more.Add("handler=" + handler);
            if (operation is { } open) more.Add("operation=" + open.ToString(CultureInfo.InvariantCulture));
            if (remove is { } removing) more.Add("remove=" + removing.ToString(CultureInfo.InvariantCulture));
            return Views.Address("/Admin/Queue", types, [.. more]);
        }
    }
}
