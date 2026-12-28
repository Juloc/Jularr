using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Frontend.Framework;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;

namespace Jularr.Frontend.Pages.Admin.MediaImport
{
    // A list of titles added at once: the file, what each entry is and would do, and what became of each.
    [RequestFormLimits(ValueCountLimit = 20_000, ValueLengthLimit = 4_194_304)]
    [SentByItself("Job")]
    public sealed class MediaImportModel(PreviewMediaImportV1 preview, RunMediaImportV1 run, QueueMediaImportJobV1 queueJob, ReadMediaImportJobV1 readJob, LatestMediaImportJobV1 latestJob, ReadMediaImportEditionsV1 editions, IAntiforgery antiforgery, UiText texts, FrontendAssets assets) : JularrPage
    {
        private const string Address = "/Admin/Import";
        private MediaImportDataV1? _input;
        private MediaImportPreviewV1? _preview;
        private MediaImportResultV1? _result;
        private Dictionary<int, MediaImportChoiceV1> _posted = [];
        private string[] _types = [];

        protected override void Define(Page page)
        {
            page.Title("admin.import.title");
            page.Navigation("nav.admin");
            page.Asset("Pages/Admin/MediaImport/MediaImport.entry.scss");
            page.Asset("Pages/Admin/MediaImport/MediaImport.entry.ts");
            page.Asset("Framework/Components/Truncated.entry.ts");
            var csrf = antiforgery.GetAndStoreTokens(HttpContext).RequestToken!;
            var content = new List<IUiComponent>();
            if (_result is { } result) Result(content, result, csrf);
            else if (_preview is { } listing) Preview(content, listing, csrf);
            else
            {
                page.Asset("Framework/Components/FileInput.entry.ts");
                page.Asset("Framework/Components/CodeSample.entry.ts");
                Upload(content, csrf);
            }

            // Persisted progress is visible after reopening the page, with or without
            // its original preview. The worker never depends on this component.
            content.Add(new Div(
                new H2(new Text("import.job.title")),
                new Strong(new Text("import.job.queued")).Attribute("data-import-job-state", "").Attribute("role", "status"),
                new Span(new ValueText("0 / 0")).Attribute("data-import-job-count", ""),
                new Progress().Attribute("data-import-job-progress", "").Attribute("max", "1").Attribute("value", "0"),
                new Ol().Attribute("data-import-job-rows", ""),
                new Button(new Text("import.downloadReport")).Attribute("type", "button")
                    .Attribute("data-import-job-report", "").Attribute("hidden", "hidden"))
                .Class("media-import__job-panel").Attribute("data-import-job-panel", "").Attribute("hidden", "hidden")
                .TextAttribute("data-job-queued", "import.job.queued")
                .TextAttribute("data-job-running", "import.job.running")
                .TextAttribute("data-job-completed", "import.job.completed")
                .TextAttribute("data-job-failed", "import.job.failed")
                .TextAttribute("data-job-disconnected", "import.job.disconnected")
                .TextAttribute("data-job-start-failed", "import.job.startFailed")
                .TextAttribute("data-job-filter-label", "import.job.filterLabel")
                .TextAttribute("data-job-filter-all", "import.job.filterAll")
                .TextAttribute("data-job-filter-queued", "import.job.filterQueued")
                .TextAttribute("data-job-filter-running", "import.job.filterRunning")
                .TextAttribute("data-job-filter-done", "import.job.filterDone")
                .TextAttribute("data-job-filter-review", "import.job.filterReview")
                .TextAttribute("data-job-filter-problem", "import.job.filterProblem")
                .TextAttribute("data-job-current", "import.job.current")
                .TextAttribute("data-job-source", "import.job.source")
                .TextAttribute("data-job-source-list", "admin.works.source.list")
                .TextAttribute("data-job-query", "import.job.query")
                .TextAttribute("data-job-candidates", "import.job.candidates")
                .TextAttribute("data-job-attempt", "import.job.attempt")
                .TextAttribute("data-job-history", "import.job.history")
                .TextAttribute("data-job-stage-resolving", "import.job.stage.Resolving")
                .TextAttribute("data-job-stage-candidates", "import.job.stage.Candidates")
                .TextAttribute("data-job-stage-review", "import.job.stage.Review")
                .TextAttribute("data-job-stage-no-match", "import.job.stage.NoMatch")
                .TextAttribute("data-job-stage-retrying", "import.job.stage.Retrying")
                .TextAttribute("data-job-stage-unavailable", "import.job.stage.Unavailable")
                .TextAttribute("data-job-reason-checking-library", "import.job.reason.checking_library")
                .TextAttribute("data-job-reason-isbn-lookup", "import.job.reason.isbn_lookup")
                .TextAttribute("data-job-reason-catalog-search", "import.job.reason.catalog_search")
                .TextAttribute("data-job-reason-no-match", "import.job.reason.no_match")
                .TextAttribute("data-job-reason-isbn-no-match", "import.job.reason.isbn_no_match")
                .TextAttribute("data-job-reason-match-found", "import.job.reason.match_found")
                .TextAttribute("data-job-reason-needs-review", "import.job.reason.needs_review")
                .TextAttribute("data-job-reason-unavailable", "import.job.reason.unavailable")
                .TextAttribute("data-job-reason-rate-limited", "import.job.reason.rate_limited")
                .TextAttribute("data-job-reason-provider-retry", "import.job.reason.provider_retry")
                .TextAttribute("data-job-reason-importing", "import.job.reason.importing"));
            page.Content.Add(new Div([.. content]).Class("media-import"));
        }

        // The list as a file or as text, and how titles are added.
        private void Upload(List<IUiComponent> content, string csrf)
        {
            // Script reads the list and says whether it can be read; without script nothing is claimed.
            var status = new Span(new Text("import.list.empty")).Class("media-import__status").Attribute("hidden", "hidden").Attribute("data-import-status", "").Attribute("data-state", "empty")
                .TextAttribute("data-empty", "import.list.empty").TextAttribute("data-valid", "import.list.valid").TextAttribute("data-invalid", "import.list.invalid")
                .TextAttribute("data-phase-matching", "import.phase.matching").TextAttribute("data-phase-isbn", "import.phase.isbn")
                .TextAttribute("data-phase-searching", "import.phase.searching").TextAttribute("data-phase-candidates", "import.phase.candidates")
                .TextAttribute("data-phase-no-match", "import.phase.no_match").TextAttribute("data-phase-waiting", "import.phase.waiting")
                .TextAttribute("data-phase-complete", "import.phase.complete")
                .TextAttribute("data-phase-reason-rate-limited", "import.job.reason.rate_limited")
                .TextAttribute("data-phase-reason-unavailable", "import.job.reason.unavailable")
                .TextAttribute("data-phase-reason-search-budget", "import.phase.waiting")
                .TextAttribute("data-stage-new", "import.status.New").TextAttribute("data-stage-in-library", "import.status.InLibrary")
                .TextAttribute("data-stage-duplicate", "import.status.Duplicate").TextAttribute("data-stage-open", "import.status.Open")
                .TextAttribute("data-stage-invalid", "import.status.Invalid");
            var sample = new Div(new CodeSample("import.sample", MediaImportExample.Json, assets),
                new A(new Icon("download", assets, 14), new Text("import.example")).Class("button").Attribute("href", Address + "?handler=Example").Attribute("download", MediaImportExample.FileName))
                .Class("media-import__sample ui-field--wide");
            content.Add(new Div(new Form<MediaImportDataV1>(form =>
            {
                form.Section("import.source", source =>
                {
                    source.File(item => item.File, "import.file", assets);
                    source.Content(new Div(new Span(new Text("import.or"))).Class("media-import__divider ui-field--wide"));
                    source.Multiline(item => item.Json, "import.json");
                    source.Note(status);
                    source.Submit(new Button(new Text("import.preview")).Primary());
                });
                form.Section("import.behavior", behavior =>
                {
                    behavior.Select(item => item.Action, "import.action", ActionOptions());
                    behavior.Content(sample);
                });
            }, Address + "?handler=Preview", csrf, _input ?? new MediaImportDataV1(null, null, MediaImportActionType.AddOnly), FormError)).Class("media-import__upload"));
        }

        private void Preview(List<IUiComponent> content, MediaImportPreviewV1 listing, string csrf)
        {
            var rows = listing.Rows;
            var summary = Enum.GetValues<MediaImportStatusType>().Select(status => (Status: status, Count: rows.Count(row => row.StatusTypeId == status))).Where(item => item.Count > 0)
                .Select(item => (IUiComponent)new Tag(new Strong(new ValueText(item.Count.ToString(CultureInfo.CurrentCulture))), new Text("import.status." + item.Status))).ToList();
            if (listing.Unsearched > 0) summary.Add(new Tag(new Strong(new ValueText(listing.Unsearched.ToString(CultureInfo.CurrentCulture))), new Text("import.unsearched")));
            // Unsearched due to provider failure is not the same as a planned next search batch.
            if (listing.ProviderFailure is { } failure) summary.Add(new Span(new Icon("info", assets, 14),
                new Text("import.providerFailure." + failure)).Class("media-import__provider-warning").Attribute("role", "alert"));
            summary.Add(new A(new Text("import.restart")).Class("button button--compact").Attribute("href", Address));
            content.Add(new Div(new H2(new Text("import.previewTitle")), new Div([.. summary]).Class("media-import__summary")).Class("media-import__head"));

            // The refresh/search-more form uses the same per-work live labels as the first preview.
            content.Add(new Span(new Text("import.phase.matching")).Class("media-import__status")
                .Attribute("hidden", "hidden").Attribute("data-import-status", "")
                .TextAttribute("data-phase-matching", "import.phase.matching")
                .TextAttribute("data-phase-isbn", "import.phase.isbn")
                .TextAttribute("data-phase-searching", "import.phase.searching")
                .TextAttribute("data-phase-candidates", "import.phase.candidates")
                .TextAttribute("data-phase-no-match", "import.phase.no_match")
                .TextAttribute("data-phase-waiting", "import.phase.waiting")
                .TextAttribute("data-phase-complete", "import.phase.complete")
                .TextAttribute("data-phase-reason-rate-limited", "import.job.reason.rate_limited")
                .TextAttribute("data-phase-reason-unavailable", "import.job.reason.unavailable")
                .TextAttribute("data-phase-reason-search-budget", "import.phase.waiting")
                .TextAttribute("data-stage-new", "import.status.New")
                .TextAttribute("data-stage-in-library", "import.status.InLibrary")
                .TextAttribute("data-stage-duplicate", "import.status.Duplicate")
                .TextAttribute("data-stage-open", "import.status.Open")
                .TextAttribute("data-stage-invalid", "import.status.Invalid"));

            // The defaults of each kind of title the list holds.
            var action = _input?.Action ?? MediaImportActionType.AddOnly;
            var kinds = rows.Where(row => row.MediaTypeId is not null).GroupBy(row => row.TypeKey, StringComparer.Ordinal).Select(group => group.First()).ToDictionary(row => row.TypeKey, StringComparer.Ordinal);
            var defaults = new BaseDataList<MediaImportDefaultV1>(kinds.Keys.Select(key => _input?.Defaults.FirstOrDefault(item => item.Key == key) ?? new MediaImportDefaultV1(key, null, null)));
            var selectable = rows.Where(CanInclude).ToArray();
            var anyProfile = rows.Any(row => CanChoose(row) && Fitting(listing.Profiles, row).Count() > 1);
            var anyLibrary = rows.Any(row => CanChoose(row) && Fitting(listing.Libraries, row).Count() > 1);
            content.Add(new Div(new Form<MediaImportDataV1>(form =>
            {
                form.Hidden(item => item.Json);
                if (TypeScopes(rows) is { Count: > 1 } scopes)
                {
                    var types = new ScopeSelection(_types, scopes);
                    form.Content(new Div(TypeBar(types), Hidden("type", types.Parameter(types.ChosenSlugs) ?? "")).Class("media-import__types ui-field--wide")
                        .Attribute("data-import-types", "").Attribute("data-listed", string.Join(',', types.ListedSlugs)));
                }

                form.Section("import.behavior", behavior =>
                {
                    behavior.Select(item => item.Action, "import.action", ActionOptions());
                    if (kinds.Keys.Any(key => HasChoice(listing, kinds[key])))
                    {
                        behavior.Rows(item => item.Defaults, (row, item) =>
                        {
                            var kind = kinds[item.Key];
                            row.Hidden(value => value.Key);
                            row.Content(new Strong(new Text(MediaTypeLabel.Key(kind.MediaTypeId!.Value, kind.MediaSubtypeId))));
                            if (Fitting(listing.Profiles, kind).Count() > 1) row.Select(value => value.AcquisitionProfileId, "import.profile", Options(Fitting(listing.Profiles, kind), "import.defaultProfile"));
                            if (Fitting(listing.Libraries, kind).Count() > 1) row.Select(value => value.LibraryRootId, "import.library", Options(Fitting(listing.Libraries, kind), "import.defaultLibrary"));
                        }, item => kinds.TryGetValue(item.Key, out var kind) && HasChoice(listing, kind));
                    }
                });

                // Selection and side effects are visible before any row is committed.
                var intended = rows.Where(row => row.IsIncluded).ToArray();
                var monitorCount = intended.Count(row => row.CanMonitor && row.Action != MediaImportActionType.AddOnly);
                var searchCount = intended.Count(row => row.CanMonitor && row.Action == MediaImportActionType.MonitorAndSearch);
                var intent = new Div(
                    new Strong(new ValueText(string.Format(CultureInfo.CurrentCulture, texts["import.intent.summary"], intended.Length, monitorCount, searchCount))).Attribute("data-import-summary", ""),
                    new Span(new Text("import.intent.searchWarning")).Class("media-import__intent-warning").Attribute("data-import-search-warning", searchCount == 0 ? "hidden" : "visible"))
                    .Class("media-import__intent").Attribute("data-import-intent", "").TextAttribute("data-template", "import.intent.summary");
                form.Note(intent);

                // One row per title; a column of its own for a profile or library only where some title has the choice.
                var table = new Table<MediaImportRowV1>(rows)
                    .Content("import.col.include", IncludeCell)
                    .Content("media.title", TitleCell)
                    .Content("table.status", StatusCell)
                    .Content("import.col.match", MatchCell)
                    .Content("import.col.options", row => ActionCell(row, action));
                if (anyProfile) table = table.Content("import.profile", row => Picker(row, "AcquisitionProfileId", "import.profile", "import.defaultProfile", listing.Profiles, _posted.GetValueOrDefault(row.Index)?.AcquisitionProfileId));
                if (anyLibrary) table = table.Content("import.library", row => Picker(row, "LibraryRootId", "import.library", "import.defaultLibrary", listing.Libraries, _posted.GetValueOrDefault(row.Index)?.LibraryRootId));
                form.Content(new Div(table).Class("ui-field--wide media-import__rows"));

                // The dock: what is chosen, and the two things to do with it.
                if (selectable.Length > 0)
                {
                    var all = new Toggle("import.selectAll", selectable.All(row => row.IsIncluded));
                    all.Control.Attribute("data-import-all", "");
                    form.Note(new Div(all, new Span(new ValueText("")).Class("media-import__count").Attribute("data-import-count", "").Attribute("hidden", "hidden").TextAttribute("data-template", "import.selected")));
                }

                var refresh = new Button(new Text(listing.Unsearched > 0 ? "import.searchMore" : "import.refresh"));
                refresh.Attribute("data-import-refresh", "");
                form.Submit(refresh);
                var apply = new Button(new Text("import.apply")).Primary();
                apply.Attribute("formaction", Address + "?handler=Apply");
                apply.Attribute("data-import-apply", "");
                apply.TextAttribute("data-import-complete", "import.resultTitle");
                apply.TextAttribute("data-import-partial", "import.phase.partial");
                apply.TextAttribute("data-import-retry-failed", "import.retryFailed");
                apply.TextAttribute("data-import-download-report", "import.downloadReport");
                apply.TextAttribute("data-import-continue", "import.continue");
                apply.TextAttribute("data-import-failed", "import.interrupted");
                form.Submit(apply);
            }, Address + "?handler=Preview", csrf, new MediaImportDataV1(null, listing.Json, action, defaults), FormError)).Class("media-import__preview"));
        }

        // The media types the list holds, in the order of the bar.
        private static List<LibraryScope> TypeScopes(IEnumerable<MediaImportRowV1> rows)
        {
            var present = rows.Select(RowType).Where(slug => slug is not null).ToHashSet();
            return [.. LibraryScopes.All.Where(scope => present.Contains(scope.Slug))];
        }

        // A row of its own type, also a duplicate or an entry that could not be read; a type the bar does not know has no capsule.
        private static string? RowType(MediaImportRowV1 row) => MediaAreas.Keys.FirstOrDefault(key => string.Equals(key.Value, row.TypeKey, StringComparison.OrdinalIgnoreCase)).Key;

        // The links hold the selection after the click; the script keeps the rows and the bar in step, so the list is not read again.
        private IUiComponent TypeBar(ScopeSelection types) =>
            new MediaTypeBar(assets, types.ListedSlugs, types.ChosenSlugs, "library.scope.", chosen => "#type=" + string.Join(',', chosen));

        private void Result(List<IUiComponent> content, MediaImportResultV1 result, string csrf)
        {
            var rows = result.Rows;
            var summary = Enum.GetValues<MediaImportOutcomeType>().Select(outcome => (Outcome: outcome, Count: rows.Count(row => row.OutcomeTypeId == outcome))).Where(item => item.Count > 0)
                .Select(item => (IUiComponent)new Tag(new Strong(new ValueText(item.Count.ToString(CultureInfo.CurrentCulture))), new Text("import.outcome." + item.Outcome))).ToList();
            if (result.RemainingJson is { } remaining)
            {
                summary.Add(new PostForm(Address + "?handler=Preview", csrf, Continuation(result, remaining), new Button(new Text("import.continue")).Primary().Submit()));
            }

            summary.Add(new A(new Text("import.again")).Class("button button--compact").Attribute("href", Address));
            content.Add(new Div(new H2(new Text("import.resultTitle")), new Div([.. summary]).Class("media-import__summary")).Class("media-import__head"));
            var shown = rows.Where(row => row.OutcomeTypeId != MediaImportOutcomeType.Skipped).ToArray();
            content.Add(new Div(new Table<MediaImportResultRowV1>(shown)
                .Content("media.title", row => new Div(new Truncated(row.Title ?? "—")).Class("media-import__title"))
                .Content("table.status", row => row.Searches
                    ? new Div(Chip(OutcomeChip(row.OutcomeTypeId), "import.outcome." + row.OutcomeTypeId), Chip(("info", "search"), "import.searches")).Class("media-import__chips")
                    : Chip(OutcomeChip(row.OutcomeTypeId), "import.outcome." + row.OutcomeTypeId))
                .Content("common.actions", row => row.WorkId is { } id
                    ? new A(new Text("common.open")).Class("button button--compact").Attribute("href", "/Admin/Works/" + id.ToString(CultureInfo.InvariantCulture))
                    : new Nothing())).Class("media-import__rows"));
        }

        // The rest of the list goes on with what the person chose: the defaults and each waiting row's own action, profile and library, now at their new places.
        private IEnumerable<(string Name, string Value)> Continuation(MediaImportResultV1 result, string remaining)
        {
            yield return ("json", remaining);
            yield return ("action", ((byte)(_input?.Action ?? MediaImportActionType.AddOnly)).ToString(CultureInfo.InvariantCulture));
            var position = 0;
            foreach (var item in (IEnumerable<MediaImportDefaultV1>?)_input?.Defaults ?? [])
            {
                var name = "Defaults[" + position++.ToString(CultureInfo.InvariantCulture) + "].";
                yield return (name + "Key", item.Key);
                if (item.AcquisitionProfileId is { } profile) yield return (name + "AcquisitionProfileId", profile.ToString(CultureInfo.InvariantCulture));
                if (item.LibraryRootId is { } library) yield return (name + "LibraryRootId", library.ToString(CultureInfo.InvariantCulture));
            }

            // The rows a run leaves waiting come back in the order of their list, as the first rows of the next one.
            position = 0;
            foreach (var row in result.Rows.Where(row => row.OutcomeTypeId is MediaImportOutcomeType.Deferred or MediaImportOutcomeType.Unavailable))
            {
                var name = "Choices[" + position.ToString(CultureInfo.InvariantCulture) + "].";
                yield return (name + "Index", position.ToString(CultureInfo.InvariantCulture));
                position++;
                if (!_posted.TryGetValue(row.Index, out var posted)) continue;
                if (posted.Action is { } action) yield return (name + "Action", ((byte)action).ToString(CultureInfo.InvariantCulture));
                if (posted.AcquisitionProfileId is { } profile) yield return (name + "AcquisitionProfileId", profile.ToString(CultureInfo.InvariantCulture));
                if (posted.LibraryRootId is { } library) yield return (name + "LibraryRootId", library.ToString(CultureInfo.InvariantCulture));
            }
        }

        // The status as a pill with its icon: green for what works, lavender for what is there, amber for what needs a look, red for what cannot be used.
        private IUiComponent Chip((string Tone, string Icon) look, string key) =>
            new Span(new Icon(look.Icon, assets, 12), new Span(new Text(key))).Class("state-chip state-chip--icon" + (look.Tone.Length > 0 ? " state-chip--" + look.Tone : ""));

        private static (string Tone, string Icon) StatusChip(MediaImportStatusType status) => status switch
        {
            MediaImportStatusType.New => ("available", "plus"),
            MediaImportStatusType.InLibrary => ("", "check"),
            MediaImportStatusType.Duplicate => ("warning", "copy"),
            MediaImportStatusType.Open => ("warning", "search"),
            _ => ("danger", "close")
        };

        private static (string Tone, string Icon) OutcomeChip(MediaImportOutcomeType outcome) => outcome switch
        {
            MediaImportOutcomeType.Added or MediaImportOutcomeType.AddedAndMonitored or MediaImportOutcomeType.Monitored => ("available", "check"),
            MediaImportOutcomeType.Unchanged or MediaImportOutcomeType.Skipped => ("", "check"),
            MediaImportOutcomeType.Unavailable or MediaImportOutcomeType.Deferred or MediaImportOutcomeType.NeedsReview => ("warning", "info"),
            _ => ("danger", "close")
        };

        private static string TypeIcon(string typeKey) => typeKey switch
        {
            "movie" or "series" or "anime" => "play",
            "book" or "manga" or "lightnovel" => "books",
            "music" => "headphones",
            "game" => "gamepad",
            _ => "document"
        };

        // The switch that includes the row; a row with nothing to do has none.
        private IUiComponent IncludeCell(MediaImportRowV1 row)
        {
            var name = "Choices[" + row.Index.ToString(CultureInfo.InvariantCulture) + "].";
            var index = Hidden(name + "Index", row.Index.ToString(CultureInfo.InvariantCulture));
            if (RowType(row) is { } type) index.Attribute("data-import-type", type);
            var parts = new List<IUiComponent> { index };
            if (CanInclude(row))
            {
                var include = new Toggle("import.row.include", row.IsIncluded);
                include.Control.Attribute("name", name + "Include").Attribute("data-import-row", "").Attribute("data-can-monitor", row.CanMonitor ? "true" : "false");

                // The first value wins when the switch is on.
                parts.Add(new Div(include).Class("media-import__include"));
                parts.Add(Hidden(name + "Include", "false"));
            }

            return new Div([.. parts]);
        }

        // Something may be done with the row: a new title, a title to monitor, an open one that has a candidate.
        private static bool CanInclude(MediaImportRowV1 row) => row.StatusTypeId switch
        {
            MediaImportStatusType.New => true,
            MediaImportStatusType.InLibrary => !row.HasTarget && row.CanMonitor && row.Action != MediaImportActionType.AddOnly,
            // For books without a provider ID, an explicit checkbox requests safe
            // title+author matching by the durable server job. Ambiguous rows remain for review.
            MediaImportStatusType.Open => row.Candidates.Count > 0 ||
                row.TypeKey == "book" && (row.Problem == "no_match" ||
                    row.Problem is null && !string.IsNullOrWhiteSpace(row.Title) && !string.IsNullOrWhiteSpace(row.Creator)),
            _ => false
        };

        // The row may differ from the list in how it is added.
        private static bool CanChoose(MediaImportRowV1 row) => !(row.StatusTypeId == MediaImportStatusType.InLibrary && row.HasTarget) && row.CanMonitor && CanInclude(row) && row.MediaTypeId is not null;

        private IUiComponent TitleCell(MediaImportRowV1 row)
        {
            var kind = row.MediaTypeId is { } type ? texts[MediaTypeLabel.Key(type, row.MediaSubtypeId)] : row.TypeKey;
            var meta = string.Join(" · ", new[] { kind, row.ReleaseYear?.ToString(CultureInfo.CurrentCulture), row.Creator }.Where(text => !string.IsNullOrEmpty(text)));
            return new Div(new Span(new Icon(TypeIcon(row.TypeKey), assets, 18)).Class("media-import__tile"),
                new Div(new Strong(new Truncated(row.Title ?? row.MatchTitle ?? Identity(row.Choice) ?? "—")), new Span(new Truncated(meta))).Class("media-import__titles")).Class("media-import__title");
        }

        private IUiComponent StatusCell(MediaImportRowV1 row)
        {
            var chip = Chip(StatusChip(row.StatusTypeId), "import.status." + row.StatusTypeId);
            var detail = row.StatusTypeId switch
            {
                MediaImportStatusType.Duplicate => string.Format(CultureInfo.CurrentCulture, texts["import.duplicateOf"], (row.DuplicateOf ?? 0) + 1),
                _ when row.Problem is { } problem => texts["import.problem." + problem] + (row.ProblemDetail is { } value ? ": " + value : ""),
                _ => null
            };
            return detail is null ? chip : new Div(chip, new Span(new Truncated(detail)).Class("media-import__detail")).Class("media-import__status-cell");
        }

        // The title in the library, the provider entry it would come from, or the candidates to choose from.
        private IUiComponent MatchCell(MediaImportRowV1 row)
        {
            var name = "Choices[" + row.Index.ToString(CultureInfo.InvariantCulture) + "].";
            if (row.StatusTypeId == MediaImportStatusType.InLibrary)
            {
                return new Div(new A(new ValueText(WithYear(row.MatchTitle, row.MatchYear))).Attribute("href", "/Admin/Works/" + row.WorkId!.Value.ToString(CultureInfo.InvariantCulture)),
                    new Span(new Text("admin.works.source." + row.MatchSource)).Class("media-import__detail")).Class("media-import__status-cell");
            }

            if (row.Candidates.Count == 0 && row.StatusTypeId != MediaImportStatusType.Open && row.Choice != "list:book")
            {
                return row.StatusTypeId == MediaImportStatusType.New
                    ? new Div(new Span(new Truncated(WithYear(row.MatchTitle, row.MatchYear))), new Span(new Truncated(Identity(row.Choice) ?? "")).Class("media-import__detail")).Class("media-import__status-cell")
                    : new Nothing();
            }

            // A candidate is only proposed; the person's own choice is the one that counts.
            var posted = _posted.GetValueOrDefault(row.Index)?.Choice;
            var selected = posted ?? row.Choice ?? row.Candidates.FirstOrDefault(candidate => candidate.IsSuggested)?.Choice ?? "";
            var options = new List<IUiComponent> { Item("", texts["import.choose"], selected == "") };
            options.AddRange(row.Candidates.Select(candidate => Item(candidate.Choice, string.Join(" · ", new[] { candidate.IsSuggested ? texts["import.match.suggested"] : texts["import.match.review"], WithYear(candidate.Title, candidate.ReleaseYear), candidate.Creator, texts["admin.works.source." + candidate.Source] }
                .Where(text => !string.IsNullOrEmpty(text))), candidate.Choice == selected)));
            if (row.CanUseListData) options.Add(Item("list:book", texts["import.match.list"], selected == "list:book"));
            var parts = new List<IUiComponent> { Field(new Select([.. options]).Attribute("name", name + "Choice").TextAttribute("aria-label", "import.choose")) };
            if (row.CanUseListData) parts.Add(new Span(new Text("import.match.list.detail")).Class("media-import__detail"));
            if (row.StatusTypeId == MediaImportStatusType.Open)
            {
                parts.Add(new Div(Field(new Input().Attribute("type", "text").Attribute("name", name + "Query").Attribute("maxlength", "200").Attribute("autocomplete", "off")
                        .Attribute("value", row.Query ?? "").TextAttribute("aria-label", "import.search").TextAttribute("placeholder", "import.search")),
                    new Button(new Text("import.search.go")).Compact().Submit()).Class("media-import__search"));
            }

            if (row.TypeKey == "book" && row.Candidates.Any(candidate => candidate.Source == "openlibrary"))
            {
                var compare = new Button(new Text("import.editions")).Compact().Attribute("type", "button").Attribute("data-import-editions", "").Attribute("hidden", "hidden");
                compare.TextAttribute("data-import-edition-loading", "import.edition.loading");
                compare.TextAttribute("data-import-edition-choose", "import.edition.choose");
                compare.TextAttribute("data-import-edition-empty", "import.edition.empty");
                compare.TextAttribute("data-import-edition-error", "import.edition.error");
                compare.TextAttribute("data-import-edition-title", "import.edition.title");
                compare.TextAttribute("data-import-edition-language", "import.edition.language");
                compare.TextAttribute("data-import-edition-year", "import.edition.year");
                compare.TextAttribute("data-import-edition-format", "import.edition.format");
                compare.TextAttribute("data-import-edition-publisher", "import.edition.publisher");
                parts.Add(compare);
            }

            return new Div([.. parts]).Class("media-import__stack");
        }

        // How a title is added: the list's way unless the row says another.
        private IUiComponent ActionCell(MediaImportRowV1 row, MediaImportActionType action)
        {
            if (row.StatusTypeId == MediaImportStatusType.InLibrary && row.HasTarget) return new Text("import.intent.Tracked");
            if (!CanChoose(row)) return new Nothing();
            var posted = _posted.GetValueOrDefault(row.Index);
            var actions = new List<IUiComponent> { Item("", string.Format(CultureInfo.CurrentCulture, texts["import.defaultAction"], texts["import.action." + action]), posted?.Action is null) };
            actions.AddRange(Enum.GetValues<MediaImportActionType>().Select(value => Item(((byte)value).ToString(CultureInfo.InvariantCulture), texts["import.action." + value], posted?.Action == value)));
            return Field(new Select([.. actions]).Attribute("name", "Choices[" + row.Index.ToString(CultureInfo.InvariantCulture) + "].Action").TextAttribute("aria-label", "import.action"));
        }

        // A row's own quality profile or library; only a kind of title that has several to choose from offers them.
        private IUiComponent Picker(MediaImportRowV1 row, string field, string labelKey, string emptyKey, IEnumerable<MediaImportOptionV1> choices, long? selected)
        {
            var options = Fitting(choices, row).ToArray();
            if (!CanChoose(row) || options.Length < 2) return new Nothing();
            var items = new List<IUiComponent> { Item("", texts[emptyKey], selected is null) };
            items.AddRange(options.Select(option => Item(option.Id.ToString(CultureInfo.InvariantCulture), option.Name, option.Id == selected)));
            return Field(new Select([.. items]).Attribute("name", "Choices[" + row.Index.ToString(CultureInfo.InvariantCulture) + "]." + field).TextAttribute("aria-label", labelKey));
        }

        // A field in the one look of the forms.
        private static IUiComponent Field(HtmlElement control) => new Div(control).Class("ui-field__control media-import__field");

        // A kind of title has something to choose when it has more than one quality profile or library.
        private static bool HasChoice(MediaImportPreviewV1 listing, MediaImportRowV1 kind) => Fitting(listing.Profiles, kind).Count() > 1 || Fitting(listing.Libraries, kind).Count() > 1;

        private static IEnumerable<MediaImportOptionV1> Fitting(IEnumerable<MediaImportOptionV1> options, MediaImportRowV1 row) =>
            options.Where(option => option.MediaTypeId == row.MediaTypeId && (option.MediaSubtypeId is null || option.MediaSubtypeId == row.MediaSubtypeId));

        private SelectOption[] Options(IEnumerable<MediaImportOptionV1> options, string emptyKey) =>
            [new SelectOption("", texts[emptyKey]), .. options.Select(option => new SelectOption(option.Id.ToString(CultureInfo.InvariantCulture), option.Name))];

        private SelectOption[] ActionOptions() =>
            [.. Enum.GetValues<MediaImportActionType>().Select(value => new SelectOption(((byte)value).ToString(CultureInfo.InvariantCulture), texts["import.action." + value]))];

        // A provider entry as its source and id, such as "TMDB 603".
        private string? Identity(string? choice) =>
            choice?.IndexOf(':') is > 0 and var colon ? texts["admin.works.source." + choice[..colon]] + " " + choice[(colon + 1)..] : null;

        private static string WithYear(string? title, int? year) => (title ?? "") + (year is { } value ? " (" + value.ToString(CultureInfo.CurrentCulture) + ")" : "");

        private static Input Hidden(string name, string value) => (Input)new Input().Attribute("type", "hidden").Attribute("name", name).Attribute("value", value);

        private static HtmlElement Item(string value, string label, bool selected)
        {
            var option = new OptionElement(new ValueText(label));
            option.Attribute("value", value);
            if (selected) option.Attribute("selected", "selected");
            return option;
        }

        public IActionResult OnGet()
        {
            if (!texts.CanImportMedia()) return Forbid();
            PreparePage();
            return Page();
        }

        public async Task<IActionResult> OnGetBookEditionsAsync(string? workId)
        {
            if (!texts.CanImportMedia()) return Forbid();
            if (workId is null || !global::System.Text.RegularExpressions.Regex.IsMatch(workId, @"\AOL[0-9]{1,12}W\z"))
                return BadRequest();

            var result = await editions.ExecuteAsync<MediaImportEditionsV1>(new MediaImportEditionParametersV1(workId), HttpContext.RequestAborted);
            IUiComponent content = result.Editions.Count == 0
                ? new P(new Text("import.edition.empty"))
                : new Table<MediaImportEditionV1>(result.Editions).Compact()
                    .Text(item => item.Title, "import.edition.title")
                    .Text(item => item.Language, "import.edition.language")
                    .Text(item => item.Year, "import.edition.year")
                    .Text(item => item.Format, "import.edition.format")
                    .Text(item => item.Publisher, "import.edition.publisher")
                    .Content("import.edition.isbn", item => new ValueText(item.Isbn ?? "—"));
            using var writer = new StringWriter(CultureInfo.CurrentCulture);
            content.WriteTo(writer, HtmlEncoder.Default, texts);
            return Content(writer.ToString(), "text/html; charset=utf-8");
        }

        // The bar as it stands for a selection, for the script to swap in after a click.
        public IActionResult OnGetTypeBar(string? listed, string? type)
        {
            if (!texts.CanImportMedia()) return Forbid();
            var scopes = new ScopeSelection(listed?.Split(',') ?? [], (IReadOnlyList<LibraryScope>?)null);
            var types = new ScopeSelection(type?.Split(',') ?? [], [.. LibraryScopes.All.Where(scope => scopes.Picked.Contains(scope.Slug))]);
            using var writer = new StringWriter(CultureInfo.CurrentCulture);
            TypeBar(types).WriteTo(writer, HtmlEncoder.Default, texts);
            return Content(writer.ToString(), "text/html; charset=utf-8");
        }

        public IActionResult OnGetExample()
        {
            if (!texts.CanImportMedia()) return Forbid();
            return File(Encoding.UTF8.GetBytes(MediaImportExample.Json), "application/json; charset=utf-8", MediaImportExample.FileName);
        }

        public async Task<IActionResult> OnPostPreviewAsync(IFormFile? file, string? json, MediaImportActionType? action, List<DefaultRow>? defaults, List<ChoiceRow>? choices, string? type = null)
        {
            Read(file, json, action, defaults, choices);
            _types = type?.Split(',') ?? [];
            _preview = await preview.ExecuteAsync<MediaImportPreviewV1>(_input!, HttpContext.RequestAborted);
            PreparePage();
            return Page();
        }

        // Stream provider/identity search stages as the preview is prepared. The final HTML form stays unchanged.
        public async Task<IActionResult> OnPostPreviewStreamAsync(IFormFile? file, string? json, MediaImportActionType? action, List<DefaultRow>? defaults, List<ChoiceRow>? choices, string? type = null)
        {
            if (!texts.CanImportMedia()) return Forbid();
            Read(file, json, action, defaults, choices);
            BeginProgressStream();
            await WriteProgressAsync(new { kind = "started" });
            preview.OnItemProgressAsync = (index, stage, count, source, query, reason) =>
                WriteProgressAsync(new { kind = "row", index, stage, count, source, query, reason });

            try
            {
                var result = await preview.ExecuteAsync<MediaImportPreviewV1>(_input!, HttpContext.RequestAborted);
                await WriteProgressAsync(new { kind = "done", total = result.Rows.Count, unsearched = result.Unsearched, providerFailure = result.ProviderFailure });
            }
            catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                await WriteProgressAsync(new { kind = "error" });
            }

            return new EmptyResult();
        }

        // Queueing only persists an immutable snapshot; actual mutations are
        // performed by OperationWorker, independently of this HTTP request.
        public async Task<IActionResult> OnPostStartJobAsync(IFormFile? file, string? json, MediaImportActionType? action, List<DefaultRow>? defaults, List<ChoiceRow>? choices)
        {
            if (!texts.CanImportMedia()) return Forbid();
            Read(file, json, action, defaults, choices, apply: true);
            var result = await queueJob.ExecuteAsync<MediaImportJobCreatedV1>(_input!, HttpContext.RequestAborted);
            return new JsonResult(new { jobId = result.JobId });
        }

        public async Task<IActionResult> OnGetJobAsync(Guid? jobId)
        {
            if (!texts.CanImportMedia()) return Forbid();
            if (jobId is not { } id || id == Guid.Empty) return BadRequest();
            var status = await readJob.ExecuteAsync<MediaImportJobStatusV1>(new MediaImportJobParametersV1(id), HttpContext.RequestAborted);
            return new JsonResult(new
            {
                jobId = status.JobId,
                state = status.StatusTypeId.ToString(),
                total = status.TotalCount,
                processed = status.ProcessedCount,
                sequence = status.Sequence,
                error = status.ErrorKey,
                rows = status.Rows.Select(row => new
                {
                    index = row.Index,
                    title = row.Title,
                    outcome = row.OutcomeTypeId is { } outcome ? texts["import.outcome." + outcome] : null,
                    stage = texts["import.job.stage." + row.Stage],
                    stageKey = row.Stage,
                    outcomeKey = row.OutcomeTypeId?.ToString(),
                    source = row.Source,
                    query = row.Query,
                    detail = row.Detail,
                    candidateCount = row.CandidateCount,
                    attempt = row.Attempt,
                    history = JsonSerializer.Deserialize<JsonElement>(row.HistoryJson),
                    workId = row.WorkId
                })
            });
        }

        public async Task<IActionResult> OnGetLatestJobAsync()
        {
            if (!texts.CanImportMedia()) return Forbid();
            var latest = await latestJob.ExecuteAsync<MediaImportLatestJobV1>(cancellationToken: HttpContext.RequestAborted);
            return new JsonResult(new { jobId = latest.JobId });
        }

        public async Task<IActionResult> OnPostApplyAsync(IFormFile? file, string? json, MediaImportActionType? action, List<DefaultRow>? defaults, List<ChoiceRow>? choices)
        {
            Read(file, json, action, defaults, choices, apply: true);
            _result = await run.ExecuteAsync<MediaImportResultV1>(_input!, HttpContext.RequestAborted);
            PreparePage();
            return Page();
        }

        // The interactive page streams actual outcomes after each processed title; ordinary HTML posting stays supported.
        public async Task<IActionResult> OnPostApplyStreamAsync(IFormFile? file, string? json, MediaImportActionType? action, List<DefaultRow>? defaults, List<ChoiceRow>? choices)
        {
            if (!texts.CanImportMedia()) return Forbid();
            Read(file, json, action, defaults, choices, apply: true);
            BeginProgressStream();

            await WriteProgressAsync(new { kind = "started" });
            run.OnRowProcessedAsync = row => WriteProgressAsync(new
            {
                kind = "row",
                index = row.Index,
                title = row.Title,
                outcome = texts["import.outcome." + row.OutcomeTypeId],
                status = row.OutcomeTypeId.ToString(),
                workId = row.WorkId
            });

            try
            {
                var result = await run.ExecuteAsync<MediaImportResultV1>(_input!, HttpContext.RequestAborted);
                await WriteProgressAsync(new { kind = "done", remaining = result.RemainingJson });
            }
            catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // A streaming response has already started, so return a generic error event instead of HTML.
                await WriteProgressAsync(new { kind = "error" });
            }

            return new EmptyResult();
        }

        private void BeginProgressStream()
        {
            Response.ContentType = "application/x-ndjson; charset=utf-8";
            Response.Headers.CacheControl = "no-store";
            Response.Headers["X-Accel-Buffering"] = "no";
        }

        private async Task WriteProgressAsync(object update)
        {
            await Response.WriteAsync(JsonSerializer.Serialize(update) + "\n", HttpContext.RequestAborted);
            await Response.Body.FlushAsync(HttpContext.RequestAborted);
        }

        private void Read(IFormFile? file, string? json, MediaImportActionType? action, List<DefaultRow>? defaults, List<ChoiceRow>? choices, bool apply = false)
        {
            _input = new MediaImportDataV1(file is { Length: > 0 } ? new UploadedFile(file.FileName, file.Length, file.OpenReadStream) : null, json, action ?? MediaImportActionType.AddOnly,
                new((defaults ?? []).Where(row => row.Key is not null).Select(row => new MediaImportDefaultV1(row.Key!, row.AcquisitionProfileId, row.LibraryRootId))),
                new((choices ?? []).Where(row => row.Index is not null).Select(row => new MediaImportChoiceV1(row.Index!.Value, apply ? row.Include ?? false : row.Include, row.Choice, row.Query, row.Action, row.AcquisitionProfileId, row.LibraryRootId))));
            _posted = _input.Choices.ToDictionary(choice => choice.Index);
        }

        public sealed record DefaultRow(string? Key, long? AcquisitionProfileId, long? LibraryRootId);
        public sealed record ChoiceRow(int? Index, bool? Include, string? Choice, string? Query, MediaImportActionType? Action, long? AcquisitionProfileId, long? LibraryRootId);

        // An empty cell: on a phone it leaves out its label too.
        private sealed class Nothing : IUiComponent
        {
            public void WriteTo(TextWriter writer, HtmlEncoder encoder, UiText texts)
            {
            }
        }

        private sealed class Select(params IUiComponent[] children) : HtmlElement("select", children);
        private sealed class OptionElement(params IUiComponent[] children) : HtmlElement("option", children);
    }
}
