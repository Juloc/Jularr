using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Instance.V1;
using Jularr.Backend.Data.Admin.Translation.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Service.Admin.Instance.V1;
using Jularr.Backend.Service.Admin.Translation.V1;
using Jularr.Backend.Service.Core;
using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>
/// Translation (local book translation), one page in two parts (the owner's choice of 2026-12-20 in docs/plans/admin-pages.md): on top what runs now (the book with its progress) and the books translated so far (25 per page, each linking to its work page);
/// below, folded, "Setup": the machines, the default model and the free space as ONE form with ONE save, and three buttons that answer with a hint (check the machines, download a model, test a model). The save calls the three save services
/// in order (machines, model, free space) and stops at the first refusal, showing what was typed. Without the Translation module the page says so and links to Features. The data comes from the backend's services (no SQL here), called as the account the base
/// admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
// five trips: the mapped account, the modules, the models, the progress, the books
[Page(Path, DownloadsPage.Permission, MaxBody = 8192), Budget(Trips = 5)]
public sealed class TranslationPage(BaseSessionBridge bridge, ReadInstanceModulesV1 readModules, ReadLocalTranslationModelsV1 readModels, ReadBookTranslationProgressV1 readProgress, ReadTranslatedBooksV1 readBooks,
    SaveTranslationMachinesV1 saveMachines, SaveTranslationModelV1 saveModel, SaveTranslationFreeBytesV1 saveFreeBytes, CheckTranslationMachinesV1 check, PullLocalTranslationModelV1 pull,
    BenchmarkLocalTranslationModelV1 benchmark) : Page
{
    public const string Path = SystemViews.Translation;
    private const string WorkPage = "/works/";
    private const int PageSize = 25;
    private const int MaxMachineText = 2000;

    private bool _off;
    private int _number = 1;
    private LocalTranslationModelsV1? _models;
    private BookTranslationProgressV1? _progress;
    private IReadOnlyList<TranslatedBookV1> _books = [];

    private static string Address(int page) => page > 1 ? Path + "?page=" + page.ToString(CultureInfo.InvariantCulture) : Path;

    public override async ValueTask Load(PageContext c)
    {
        _number = Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _off = !await ModuleOnAsync(c.Ct);
        if (_off) return;
        _models = await readModels.ExecuteAsync<LocalTranslationModelsV1>(cancellationToken: c.Ct);
        _progress = await readProgress.ExecuteAsync<BookTranslationProgressV1>(cancellationToken: c.Ct);
        _books = (await readBooks.ExecuteAsync<PageResult<TranslatedBookV1>>(new TranslatedBooksParametersV1(_number, PageSize), c.Ct)).Items;
    }

    /// <summary>Whether the instance has the Translation module on; the translation services refuse every call while it is off.</summary>
    private async Task<bool> ModuleOnAsync(CancellationToken ct) =>
        (await readModules.ExecuteAsync<BaseDataList<InstanceModuleDetailsV1>>(new ReadInstanceModulesParametersV1(), ct)).Any(m => m.Key == "Translation" && m.IsEnabled);

    // ---- the posts: the setup form (do=save) and the three buttons (check, pull, test) ----

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var action = form.Get("do");
        if (action is not ("save" or "check" or "pull" or "test")) return PageResult.Fail(Error.Invalid("invalid", "Unknown action."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        if (!await ModuleOnAsync(c.Ct)) return PageResult.Redirect(Path);
        try
        {
            switch (action)
            {
                case "check":
                    await check.ExecuteAsync<UpdateResult>(new LocalTranslationModelsParametersV1(), default(NoData), c.Ct);
                    return PageResult.Redirect(Path, "translation.hint.checked");
                case "pull":
                    if (!int.TryParse(form.Get("machine"), NumberStyles.None, CultureInfo.InvariantCulture, out var machine) || machine > 100 || form.Get("model") is not { Length: > 0 and <= 100 } pulled) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
                    await pull.ExecuteAsync<UpdateResult>(new LocalTranslationPullParametersV1(pulled, machine), default(NoData), c.Ct);
                    return PageResult.Redirect(Path, "translation.hint.pulled");
                case "test":
                    if (form.Get("model") is not { Length: > 0 and <= 100 } tested) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
                    var result = await benchmark.ExecuteAsync<LocalTranslationBenchmarkV1>(new LocalTranslationModelParametersV1(tested), default(NoData), c.Ct);
                    var speed = result.TokensPerSecond.Length == 0 ? 0 : (int)Math.Round(result.TokensPerSecond.Average(), MidpointRounding.AwayFromZero);
                    return PageResult.Redirect(Path, "translation.hint.tested", [("speed", speed)]);
                default:
                    return await SaveAsync(c, form);
            }
        }
        catch (DataValidationException exception) { return Refused(exception.Code); }
        catch (ServiceUnavailableException exception) { return Refused(exception.Code); }
    }

    private static PageResult Refused(string code) => PageResult.Again(new Error(ErrorKind.Invalid, code, "The step was refused.", TextKey: "translation.err." + code));

    // One save for the three settings: what is typed is checked here, then the services are called in order and the first refusal ends it (the page shows what was typed). The free space is only saved when it was changed, so a figure
    // that was shown rounded does not replace the exact one by saving the form again.
    private async Task<PageResult> SaveAsync(PageContext c, FormData form)
    {
        var machineText = form.Get("machines");
        var model = form.Get("model").Trim();
        var freeText = form.Get("free").Trim();
        var wrong = new Dictionary<string, string>();
        if (machineText.Length > MaxMachineText) wrong["machines"] = "too_long";
        if (model.Length > 100) wrong["model"] = "invalid";
        long? freeBytes = null;
        if (freeText.Length > 0 && freeText != form.Get("free_was"))
        {
            if (!double.TryParse(freeText.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var gigabytes)) wrong["free"] = "invalid";
            else if (gigabytes is < 0 or > 1_000_000) wrong["free"] = "out_of_range";
            else freeBytes = (long)Math.Round(gigabytes * 1e9);
        }

        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));

        var machines = machineText.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        await saveMachines.ExecuteAsync<UpdateResult>(new LocalTranslationModelsParametersV1(), new TranslationMachinesDataV1(machines), c.Ct);
        await saveModel.ExecuteAsync<UpdateResult>(new LocalTranslationModelsParametersV1(), new TranslationModelDataV1(model.Length == 0 ? null : model), c.Ct);
        if (freeBytes is { } bytes) await saveFreeBytes.ExecuteAsync<UpdateResult>(new LocalTranslationModelsParametersV1(), new TranslationFreeBytesDataV1(bytes), c.Ct);
        return PageResult.Redirect(Path, "translation.hint.saved");
    }

    // ---- the page ----

    public override void Define(PageBody page)
    {
        page.Title("translation.title");
        page.Add(SystemViews.LanguageTabs(Path));
        if (_off) { page.Add(new EmptyState(Ic.Globe, "translation.off", "translation.off_text", SystemViews.Features, "translation.off_link", Ic.List)); return; }
        page.Add(new Card("translation.now", NowPart()));
        page.Add(BooksCard());
        if (_models is { } models) page.Add(SetupCard(models));
    }

    private IComponent NowPart()
    {
        if (_progress is not { } progress) return new Muted("translation.nothing");
        if (progress.IssueKey is { } issue) return new Muted(new T("translation.issue." + issue.ToLowerInvariant()));
        if (progress.Current is not { } current)
        {
            var open = progress.Languages.Sum(language => (long)language.Total - language.Done);
            return new Muted(progress.Languages.Length == 0 ? "translation.nothing" : open == 0 ? "translation.all_done" : "translation.waiting");
        }

        var book = progress.Books.FirstOrDefault(entry => entry.Title == current.Title && entry.Volume == current.Volume);
        var title = current.Volume is { } volume ? current.Title + " · " + volume : current.Title;
        var line = new Compose((ref Html h) => h.T("translation.where", ("section", Number(current.Section)), ("language", LanguageName(current.Language))));
        var extra = new List<IComponent>();
        if (book is { Total: > 0 }) extra.Add(new Meter(Math.Min(book.Done, book.Total), book.Total) { TextKey = "translation.sections_of", LabelText = title });
        return new RowList(new ListRow(new Lead(Ic.Globe, "accent"), new Text(title), line, new StateChip("translation.running")) { Href = book is null ? null : WorkPage + Number(book.WorkId), Extra = extra });
    }

    private Card BooksCard()
    {
        var rows = _books.Select(book => (IComponent)BookRow(book)).ToArray();
        if (rows.Length == 0) return new Card("translation.books", new Muted("translation.books_empty"));
        var foot = new Pager(_books.Count == PageSize ? Address(_number + 1) : null);
        return new Card("translation.books", new RowList(rows), foot) { Flush = true };
    }

    private static ListRow BookRow(TranslatedBookV1 book)
    {
        var title = book.Volume is { } volume ? book.Title + " · " + volume : book.Title;
        var line = new Compose((ref Html h) =>
        {
            h.Text(LanguageName(book.Language)); h.Text(" · ");
            h.T("translation.sections_done", ("done", Number(book.Translated)), ("total", Number(book.Sections)));
        });
        return new ListRow(new Lead(Ic.Book, book.IsComplete() ? "ok" : null), new Text(title), line, new StateChip(book.IsComplete() ? "translation.complete" : "translation.partial", book.IsComplete() ? "ok" : "wait")) { Href = WorkPage + Number(book.WorkId) };
    }

    private static string LanguageName(string code)
    {
        try { return CultureInfo.GetCultureInfo(code).DisplayName; }
        catch (CultureNotFoundException) { return code; }
    }

    // ---- Setup: folded, open after a refused post ----

    private FoldCard SetupCard(LocalTranslationModelsV1 models)
    {
        var parts = new List<IComponent>();
        // a refusal that belongs to no field stands at the top of the card; the fields show their own wrong codes
        if (Form.Problem is { } problem) parts.Add(Notice.Danger(new ProblemText(problem)));
        parts.Add(new Muted("translation.setup_help"));
        parts.Add(MachineRows(models));
        parts.Add(new Form(Path, [.. SetupFields(models)]) { Id = "translation-setup" });
        parts.Add(Actions(models));
        parts.Add(ModelRows(models));
        return new FoldCard("translation.setup", [.. parts]) { Open = Form.Entered || Form.Problem is not null };
    }

    private IComponent MachineRows(LocalTranslationModelsV1 models)
    {
        if (!models.Configured) return new Muted("translation.no_machine");
        var rows = models.Machines.Select(machine =>
        {
            var (state, tone) = machine.CheckedAt is null ? ("translation.machine.unchecked", "wait") : machine.Reachable ? ("translation.machine.online", "ok") : ("translation.machine.offline", "fail");
            var line = machine.Reachable ? new Text(string.Join(", ", machine.Installed.Where(models.Approved.Contains))) : (IComponent)new T(machine.LastError is { } reason && TextsHave(reason) ? "translation.machine.error." + reason.ToLowerInvariant() : "translation.machine.no_answer");
            return (IComponent)new ListRow(new Lead(machine.Reachable ? Ic.Check : Ic.Alert, tone == "ok" ? "ok" : null), new Text(machine.Address), line, new StateChip(state, tone));
        }).ToArray();
        return new RowList(rows);
    }

    // the reasons the backend names (timeout, unreachable, invalid_answer)
    private static bool TextsHave(string reason) => reason.ToLowerInvariant() is "timeout" or "unreachable" or "invalid_answer";

    private IEnumerable<IComponent> SetupFields(LocalTranslationModelsV1 models)
    {
        var saved = models.DefaultModel ?? "";
        var choices = new List<Choice> { new("", "translation.model_auto") };
        choices.AddRange(models.Choices.Select(choice => new Choice(choice, "", Text: choice)));
        if (saved.Length > 0 && !models.Choices.Contains(saved, StringComparer.Ordinal)) choices.Add(new Choice(saved, "", Text: saved));
        var free = Math.Round(models.VerifiedFreeBytes / 1e9, 1).ToString("0.#", CultureInfo.InvariantCulture);
        yield return new FormControl("machines", "translation.f.machines", Form, ControlKind.Multiline, MaxMachineText, string.Join('\n', models.Machines.Select(machine => machine.Address))).Hint("translation.f.machines_hint");
        yield return new FormSelect("model", "translation.f.model", Form, [.. choices], saved) { Dropdown = true }.Hint("translation.f.model_hint");
        yield return new FormControl("free", "translation.f.free", Form, ControlKind.Text, 12, free).Hint("translation.f.free_hint").Hints(inputmode: "decimal");
        yield return new HiddenField("do", "save");
        yield return new HiddenField("free_was", free);
        yield return new ActionBar(null, null, new Button("common.save", ButtonKind.Primary));
    }

    // Check machines: one button, the answer is a hint.
    private static IComponent Actions(LocalTranslationModelsV1 models) =>
        models.Configured ? new ActionBar(null, null, new PostButton(Path, "translation.check") { Mini = false, IconName = Ic.Refresh, Fields = [("do", "check")] }) : new Muted("translation.no_machine_hint");

    // The approved models: Test on an installed one, Download (to the first machine that answers and lacks it) on a missing one; the download in progress says so.
    private static IComponent ModelRows(LocalTranslationModelsV1 models)
    {
        var downloading = models.DownloadState is "queued" or "downloading";
        var rows = models.Approved.Select(model =>
        {
            var installed = models.Installed.Contains(model, StringComparer.Ordinal);
            var place = Array.FindIndex(models.Machines, machine => machine.Reachable && !machine.Installed.Contains(model, StringComparer.Ordinal));
            var end = new List<IComponent> { new StateChip(installed ? "translation.model.installed" : "translation.model.missing", installed ? "ok" : "wait") };
            if (installed && models.Problem is null) end.Add(new PostButton(Path, "translation.test") { Fields = [("do", "test"), ("model", model)] });
            else if (!installed && place >= 0 && !downloading) end.Add(new PostButton(Path, "translation.pull") { IconName = Ic.Down, Fields = [("do", "pull"), ("model", model), ("machine", place.ToString(CultureInfo.InvariantCulture))] });
            return (IComponent)new ListRow(new Lead(Ic.Cpu, null), new Text(model), null, [.. end]);
        }).ToArray();
        if (rows.Length == 0) return new Muted("translation.no_model");
        var list = new RowList(rows);
        return models.DownloadState is "idle" ? list : new Compose((ref Html h) =>
        {
            new Muted(new Say("translation.download." + models.DownloadState, ("model", models.DownloadModel), ("progress", Number(models.DownloadProgress)))).Write(ref h);
            list.Write(ref h);
        });
    }
}
