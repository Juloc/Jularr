using System.Globalization;
using System.Text;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Core;
using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>
/// Import list, slice 1 (the old Import page, renamed): many titles at once in three steps. 1: the list pasted or loaded from a file (JSON of the old page, or a plain text list with one title per line and an optional year, see
/// <see cref="ImportListText"/>), the kind of the titles of a text list and what to do with them (add only, monitor, monitor and search). 2: the preview, what each title matches in the library or at the providers, with a tick per row.
/// 3: the ticked rows queued as a job of the backend, with its progress and report (a plain status with a refresh link). The backend's services do the matching and the work, as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// The text may also be a CSV or the export of a known service (Trakt, Letterboxd, IMDb, MyAnimeList or AniList XML); the preview says which format was detected.
/// </summary>
// the mapped account, then a preview or a queue or a job read, and the latest job
[Page(Path, WorkPage.Permission, MaxBody = 4 * 1024 * 1024), Budget(Calls = 8, Trips = 8)]
public sealed class ImportListPage(BaseSessionBridge bridge, PreviewMediaImportV1 preview, QueueMediaImportJobV1 queue, ReadMediaImportJobV1 readJob, LatestMediaImportJobV1 latest) : Page
{
    public const string Path = "/works/import";
    private const int MaxChars = 1_000_000;

    private string _text = "", _kind = "movie", _action = "1";
    private MediaImportPreviewV1? _preview;
    private MediaImportJobStatusV1? _job;
    private Guid? _latest;
    private bool _off;
    private bool _none;
    private string _format = ImportListText.Text;

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        if (c.QueryGuid("job") is { } id)
        {
            try { _job = await readJob.ExecuteAsync<MediaImportJobStatusV1>(new MediaImportJobParametersV1(id), c.Ct); }
            catch (KeyNotFoundException) { c.Fail(Error.NotFound("job_not_found", "No such import.")); }
            return;
        }

        try { _latest = (await latest.ExecuteAsync<MediaImportLatestJobV1>(new MediaImportParametersV1(), c.Ct)).JobId; }
        catch (System.Security.SecurityException) { _off = true; }     // the Library or Requests module is off: no form that cannot work
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        _kind = ImportListText.Kinds.Contains(form.Get("kind")) ? form.Get("kind") : "movie";
        _action = Enum.TryParse<MediaImportActionType>(form.Get("action"), out var parsed) && Enum.IsDefined(parsed) ? ((byte)parsed).ToString(CultureInfo.InvariantCulture) : "1";
        switch (form.Get("step"))
        {
            case "load":
                return await ReadFile(c);
            case "preview":
            {
                var text = form.Get("list");
                if (text.Length > MaxChars) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The list is too long.", new Dictionary<string, string> { ["list"] = "too_long" }));
                if (ImportListText.ToJson(text, _kind) is not { } json) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The list is empty.", new Dictionary<string, string> { ["list"] = "required" }));
                return await Preview(c, json, text);
            }
            case "queue":
                return await Queue(c, form);
            default:
                return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        }
    }

    // the file only fills the box (strict UTF-8, at most the size the backend takes), so the person sees the list and chooses the kind before the preview
    private async ValueTask<PageResult> ReadFile(PageContext c)
    {
        if (c.Request.Form.Files.GetFile("file") is not { Length: > 0 } file) return PageResult.Again(Err("required"));
        if (file.Length > MaxChars) return PageResult.Again(Err("import_too_large"));
        try
        {
            await using var stream = file.OpenReadStream();
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true));
            _text = (await reader.ReadToEndAsync(c.Ct)).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException) { return PageResult.Again(Err("invalid_text")); }
        return PageResult.Render();
    }

    private async ValueTask<PageResult> Preview(PageContext c, string json, string text)
    {
        _text = text;
        _format = ImportListText.Detect(text, _kind).Format;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { _preview = await preview.ExecuteAsync<MediaImportPreviewV1>(new MediaImportParametersV1(), new MediaImportDataV1(null, json, ActionOf(_action)), c.Ct); }
        catch (DataValidationException e) { return PageResult.Again(Err(e.Code)); }
        return PageResult.Render();
    }

    private async ValueTask<PageResult> Queue(PageContext c, FormData form)
    {
        var json = form.Get("list");
        if (json.Length is 0 or > MaxChars || !int.TryParse(form.Get("count"), NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count is < 1 or > 2000) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        var picked = form.GetAll("pick").Select(x => int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1).ToHashSet();
        if (picked.Any(n => n < 0 || n >= count)) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        // nothing ticked: the preview is shown again, with the words
        if (picked.Count == 0) { _none = true; return await Preview(c, json, json); }

        var action = ActionOf(_action);
        var choices = Enumerable.Range(0, count).Select(i => new MediaImportChoiceV1(i, picked.Contains(i), null, null, null, null, null));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            var made = await queue.ExecuteAsync<MediaImportJobCreatedV1>(new MediaImportParametersV1(), new MediaImportDataV1(null, json, action, null, new BaseDataList<MediaImportChoiceV1>(choices)), c.Ct);
            return PageResult.Redirect(Path + "?job=" + made.JobId.ToString("D"), "import.hint.queued");
        }
        catch (DataValidationException e) { return PageResult.Again(Err(e.Code)); }
    }

    private static MediaImportActionType ActionOf(string value) => (MediaImportActionType)byte.Parse(value, CultureInfo.InvariantCulture);

    private static readonly HashSet<string> KnownErrors = ["required", "invalid_text", "import_invalid_json", "import_invalid_structure", "import_unsupported_version", "import_unknown_key", "import_empty", "import_too_many_items", "import_too_large", "out_of_range"];

    private static Error Err(string code) => new(ErrorKind.Invalid, code, "The list could not be read.", TextKey: "import.err." + (KnownErrors.Contains(code) ? code : "other"));

    public override void Define(PageBody page)
    {
        page.Title("import.title").Back(WorksPage.Path);
        if (_job is { } job) { Job(page, job); return; }
        if (_preview is { } listing) { Table(page, listing); return; }
        if (_off) { page.Add(new EmptyState(Ic.Folder, "import.off", "import.off_text", FeaturesPage.Path, "import.off_go", Ic.Right)); return; }
        Input(page);
    }

    // ---- step 1: the list ----

    private void Input(PageBody page)
    {
        page.Add(new Steps(1, 3));
        page.Add(new Muted("import.intro"));
        if (_latest is { } last) page.Add(Notice.Info(new QuietLink(Path + "?job=" + last.ToString("D"), "import.latest")));
        var kinds = ImportListText.Kinds.Select(k => new Choice(k, "works.filter." + k)).ToArray();
        var actions = new[] { new Choice("1", "import.action.add"), new Choice("2", "import.action.monitor"), new Choice("3", "import.action.search") };
        page.Add(new Form(Path,
            new HiddenField("step", "preview"),
            new FormControl("list", "import.f.list", Form, ControlKind.Multiline, 0, _text).Hint("import.f.list_hint").Required(),
            new FormSelect("kind", "import.f.kind", Form, kinds, _kind) { Dropdown = true },
            new FormSegmented("action", "import.f.action", Form, actions, _action),
            new ActionBar(null, null, Button.Primary("import.preview"))) { Id = "paste" });
        page.Add(new Muted("import.or_file"));
        page.Add(new FileDrop(Path, "file") { Id = "import-file", Accept = ".json,.txt,.csv,.xml,application/json,text/plain,text/csv,text/xml", HintKey = "import.drop_hint", SubmitKey = "import.load", Hidden = [("step", "load")] });
    }

    // ---- step 2: the preview ----

    private void Table(PageBody page, MediaImportPreviewV1 listing)
    {
        var rows = listing.Rows.ToArray();
        page.Add(new Steps(2, 3));
        page.Add(Notice.Info("import.fmt." + _format));
        if (_none) page.Add(Notice.Warn("import.none"));
        if (listing.ProviderFailure is not null) page.Add(Notice.Warn("import.provider_failure"));
        else if (listing.Unsearched > 0) page.Add(Notice.Info(new Say("import.unsearched", ("n", listing.Unsearched.ToString(CultureInfo.InvariantCulture)))));
        var titles = rows.ToDictionary(r => r.Index, r => r.Title ?? "");
        var columns = new Column<MediaImportRowV1>[]
        {
            new("import.col.title", (ref Html h, MediaImportRowV1 r) =>
            {
                var on = r.StatusTypeId is not (MediaImportStatusType.Invalid or MediaImportStatusType.Duplicate);
                h.Open(Tag.Label); h.Class("check"u8);
                h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, "pick"); h.Set(Attr.Value, Number(r.Index)); h.AttrT(Attr.AriaLabel, "import.tick");
                if (on) { if (r.IsIncluded) h.Flag(Attr.Checked); } else h.Flag(Attr.Disabled);
                h.Open(Tag.Span); h.Text(r.Title ?? ""); h.Close(Tag.Span);
                h.Close(Tag.Label);
                PreviewCause(ref h, r, titles);
            }),
            new("import.col.year", static (ref Html h, MediaImportRowV1 r) => { if (r.ReleaseYear is { } y) h.Text(Number(y)); }) { Width = ColumnWidth.Narrow, From = ColumnFrom.M },
            new("import.col.match", static (ref Html h, MediaImportRowV1 r) =>
            {
                if (r.MatchTitle is { } m) { h.Text(m); if (r.MatchYear is { } my) h.Text(" (" + Number(my) + ")"); }
                else h.T("import.no_match");
            }) { From = ColumnFrom.M },
            new("import.col.type", static (ref Html h, MediaImportRowV1 r) =>
            {
                var key = "works.filter." + r.TypeKey;
                if (h.Texts.Has(key)) h.T(key); else h.Text(r.TypeKey);
            }) { From = ColumnFrom.L },
            new("import.col.state", static (ref Html h, MediaImportRowV1 r) =>
                new StateChip("import.status." + r.StatusTypeId.ToString().ToLowerInvariant(), r.StatusTypeId is MediaImportStatusType.Invalid ? "fail" : r.StatusTypeId is MediaImportStatusType.New ? "ok" : "wait").Write(ref h)) { State = true },
        };
        page.Add(new Form(Path,
            new HiddenField("step", "queue"), new HiddenField("list", listing.Json), new HiddenField("count", Number(rows.Length)), new HiddenField("action", _action),
            new Muted(new Say("import.summary", ("n", Number(rows.Length)), ("action", ActionName(_action)))),
            new Table<MediaImportRowV1>(rows, columns, "import.empty") { Key = "import-list" },
            new ActionBar(null, null, new LinkButton(Path, "common.cancel", ButtonKind.Quiet), Button.Primary("import.run", Ic.Check))) { Id = "queue" });
    }

    // ---- the cause in words, under the title of a row ----

    // every value the backend writes (MediaImportParser and MediaImportPlanner) has its words; anything else gets the general sentence
    private static void PreviewCause(ref Html h, MediaImportRowV1 r, IReadOnlyDictionary<int, string> titles)
    {
        if (r.StatusTypeId == MediaImportStatusType.Duplicate && r.DuplicateOf is { } first)
        {
            var row = Number(first + 1);
            var title = titles.GetValueOrDefault(first, "");
            Under(ref h);
            h.T("import.cause.duplicate", ("n", row), ("title", title));
            h.Close(Tag.Div);
        }
        else if (r.Problem is { Length: > 0 } problem)
        {
            var key = "import.problem." + problem.Replace('_', '-');
            Under(ref h);
            h.T(h.Texts.Has(key) ? key : "import.cause.other");
            // the detail names the field of the person's own list; a type mismatch only repeats the Type column
            if (r.ProblemDetail is { Length: > 0 } detail && problem != "type_mismatch") h.Text(" (" + detail + ")");
            h.Close(Tag.Div);
        }
    }

    // a finished row that did not do what was asked says why; a row still on its way says what is being done
    private static void JobCause(ref Html h, MediaImportJobRowV1 r)
    {
        var detail = r.Detail?.Replace('_', '-');
        // provider-retry is a step while the row runs; once it ended, it says that the provider did not answer
        var cause = detail is "no-match" or "isbn-no-match" or "needs-review" or "unavailable" or "rate-limited" ? "import.cause." + detail : null;
        string? key = r.OutcomeTypeId switch
        {
            null => detail is null ? null : cause ?? (h.Texts.Has("import.progress." + detail) ? "import.progress." + detail : "import.progress.other"),
            MediaImportOutcomeType.NotFound => cause ?? "import.cause.not-found",
            MediaImportOutcomeType.Unavailable => cause ?? "import.cause.unavailable",
            MediaImportOutcomeType.NeedsReview => cause ?? "import.cause.review",
            MediaImportOutcomeType.Excluded => "import.problem.excluded",
            // a title that is there failed at the monitoring
            MediaImportOutcomeType.Failed => r.WorkId is null ? "import.cause.failed" : "import.cause.monitor-failed",
            _ => null,
        };
        if (key is null) return;
        Under(ref h);
        if (key == "import.cause.needs-review" && r.CandidateCount is { } count && count > 0) h.T("import.cause.needs-review-count", ("n", Number(count)));
        else h.T(key);
        h.Close(Tag.Div);
    }

    private static void Under(ref Html h) { h.Open(Tag.Div); h.Class("muted"u8); }

    // the error of a stopped job: the codes of the backend's ServiceError, in the words of the Logs page where it has them
    private static string JobErrorKey(Html h, string error)
    {
        var own = "import.error." + error.Replace('_', '-');
        return h.Texts.Has(own) ? own : ErrorWords.Key(h.Texts, error) ?? "import.job.failed_text";
    }

    private static string ActionName(string action) => action switch { "3" => "search", "2" => "monitor", _ => "add" };

    // ---- step 3: the job ----

    private static void Job(PageBody page, MediaImportJobStatusV1 job)
    {
        page.Add(new Steps(3, 3));
        var state = job.StatusTypeId switch { OperationStatusType.Completed => "ok", OperationStatusType.Failed => "fail", _ => "wait" };
        var running = job.StatusTypeId is OperationStatusType.Queued or OperationStatusType.Running;
        var line = new Compose((ref Html h) =>
        {
            new StateChip("import.job." + job.StatusTypeId.ToString().ToLowerInvariant(), state).Write(ref h);
            h.Text(" "); h.T("import.job.count", ("done", Number(job.ProcessedCount)), ("total", Number(job.TotalCount)));
        });
        page.Add(new Card("import.job.title", line, running ? new LinkButton(Path + "?job=" + job.JobId.ToString("D"), "import.job.refresh", ButtonKind.Tonal) : new LinkButton(Path, "import.job.another", ButtonKind.Tonal)));
        if (job.ErrorKey is { } error) page.Add(Notice.Danger(new Compose((ref Html h) => h.T(JobErrorKey(h, error)))));
        var columns = new Column<MediaImportJobRowV1>[]
        {
            new("import.col.title", static (ref Html h, MediaImportJobRowV1 r) =>
            {
                if (r.WorkId is { } id) { h.Open(Tag.A); h.Set(Attr.Href, WorkPage.Path + Number(id)); h.Text(r.Title ?? ""); h.Close(Tag.A); }
                else h.Text(r.Title ?? "");
                JobCause(ref h, r);
            }),
            new("import.col.result", static (ref Html h, MediaImportJobRowV1 r) =>
            {
                if (r.OutcomeTypeId is { } outcome) { var key = "import.outcome." + outcome.ToString().ToLowerInvariant(); h.T(h.Texts.Has(key) ? key : "import.cause.other"); }
                else h.T("import.job.waiting");
            }) { State = false },
        };
        page.Add(new Table<MediaImportJobRowV1>(job.Rows.ToArray(), columns, "import.empty") { Key = "import-report" });
    }
}
