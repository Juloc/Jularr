using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Jularr.Web.Pages;

/// <summary>
/// The matching of one title by hand, as the same window a title is added with: the title's name is searched at once in the catalogs of its kind, a row takes its entry. Before anything changes the window asks once and says what goes.
/// </summary>
public sealed class Rematch(BaseSessionBridge bridge, Jularr.Backend.Service.Admin.Media.V1.ReadWorkV1 readWork, PlanRematchWorkV1 plan, TitleSearch search)
{
    public TitleSearch Search => search;
    public WorkDetailsV1? Work { get; private set; }

    public static string AddressOf(long work) => WorkPage.Path + WorkActions.Id(work) + "/match";

    public async ValueTask<Error?> LoadAsync(PageContext c, bool again = false)
    {
        if (!WorkRemovePage.TryId(c, out var id)) return Error.NotFound("work_not_found", "No such title.");
        await using (var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct))
        {
            if (scope is null) return Error.Forbidden("no_account");
            try { Work = await readWork.ExecuteAsync<WorkDetailsV1>(new WorkParametersV1(id), c.Ct); }
            catch (KeyNotFoundException) { return Error.NotFound("work_not_found", "No such title."); }
        }

        var work = Work;
        var kind = work.MediaSubtypeId is { } subtype ? subtype.ToString().ToLowerInvariant() : work.MediaTypeId.ToString().ToLowerInvariant();
        // a catalog entry a title of this type cannot take (Narō's web novels) is not offered
        search.For(AddressOf(id), AddressOf(id) + "/hits", Key, kind, work.CanonicalTitle, hit => MetadataSearchRuns.CanRematch(work.MediaTypeId, hit.Result.Namespace));
        return await search.LoadAsync(c, again);
    }

    public string TakeAddress(MetadataHit hit) => search.Address + "&take=" + hit.Key.ToString(CultureInfo.InvariantCulture);

    private HitKey Key(MetadataHit hit) => hit.WorkId is not { } other ? new HitKey("work.match.take", Ic.Check, TakeAddress(hit)) { InWindow = true }
        : other == Work!.Id ? new HitKey("work.match.current", Ic.Check)
        : new HitKey("works.add.here", Ic.Eye, WorkPage.Path + WorkActions.Id(other));

    /// <summary>What taking this entry would delete, or the text key of why the entry cannot be read. The catalog is asked for it; nothing changes.</summary>
    public async ValueTask<(IReadOnlyList<RematchLossV1> Lost, string? Problem)> PlanAsync(PageContext c, MetadataHit hit)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return ([], "work.match.failed");
        var result = hit.Result;
        try
        {
            return ([.. await plan.ExecuteAsync<BaseDataList<RematchLossV1>>(new WorkParametersV1(Work!.Id), new RematchWorkDataV1(result.Namespace, result.ExternalId, result.Title, result.ReleaseYear, Work.Version), c.Ct)], null);
        }
        catch (ServiceUnavailableException) { return ([], "work.match.unreachable"); }
        catch (KeyNotFoundException) { return ([], "work.match.unknown"); }
        catch (Exception problem) when (problem is not OperationCanceledException) { return ([], "work.match.failed"); }
    }
}

/// <summary>"Change the match" (<c>/works/{id}/match</c>): the hits, one of them in full (<c>hit</c>) and the question before one is taken (<c>take</c>); the post there runs <see cref="RematchWorkV1"/> with the version the question saw.</summary>
[Budget(Calls = 6, Trips = 60)]
[Page("/works/{id}/match", WorkPage.Permission, MaxBody = 1024)]
public sealed class RematchPage(BaseSessionBridge bridge, Rematch match, MetadataSearchRuns runs, RematchWorkV1 rematch, IConfiguration configuration, ILogger<RematchPage> logger) : Page
{
    private const string VersionField = "version";

    private MetadataHit? _detail, _take;
    private long? _focus;
    private IReadOnlyList<RematchLossV1> _lost = [];
    private string? _problem;

    public override async ValueTask Load(PageContext c)
    {
        if (c.Request.Method == "POST") return;
        if (await match.LoadAsync(c, again: c.Query("go") is not null) is { } error) { c.Fail(error); return; }
        if (match.Search.State is not { } state) return;
        if (Number(c.Query("hit")) is { } hit) _detail = runs.FindHit(state.Id, hit);
        _focus = Number(c.Query("at"));
        if (Number(c.Query("take")) is { } take && runs.FindHit(state.Id, take) is { WorkId: null } chosen)
        {
            _take = chosen;
            (_lost, _problem) = await match.PlanAsync(c, chosen);
        }
    }

    private static long? Number(string? text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (await match.LoadAsync(c) is { } error) return PageResult.Fail(error);
        var work = match.Work!;
        var back = WorkPage.Path + WorkActions.Id(work.Id);
        if (Number(c.Query("take")) is not { } key || Number(form.Get(VersionField)) is not { } version) return PageResult.Fail(Error.Invalid("invalid", "No entry chosen."));
        if (match.Search.State is not { } state || runs.FindHit(state.Id, key) is not { WorkId: null } hit) return PageResult.Problem(back, "work.match.gone");
        // a preview changes nothing and asks no catalog
        if (PreviewMode.IsOn(configuration)) return PageResult.Redirect(back, "work.match.preview");
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var result = hit.Result;
        try
        {
            await rematch.ExecuteAsync<WorkDetailsV1>(new WorkParametersV1(work.Id), new RematchWorkDataV1(result.Namespace, result.ExternalId, result.Title, result.ReleaseYear, version), c.Ct);
            return PageResult.Redirect(back, "work.match.done");
        }
        catch (DataValidationException problem) when (problem.Code == "unknown_catalog_value") { return PageResult.Problem(back, "work.match.other_kind"); }
        catch (DataValidationException problem) when (problem.Code == "in_use") { return PageResult.Problem(back, "work.match.in_use"); }
        catch (DataValidationException problem) when (problem.Code == "outdated_version") { return PageResult.Problem(back, "work.match.outdated"); }
        // whatever goes wrong, the title stays as it was: the entry is read first and everything is written at once
        catch (ServiceUnavailableException) { return PageResult.Problem(back, "work.match.unreachable"); }
        catch (KeyNotFoundException) { return PageResult.Problem(back, "work.match.unknown"); }
        catch (Exception problem) when (problem is not OperationCanceledException)
        {
            logger.LogWarning(problem, "A title could not be matched anew.");
            return PageResult.Problem(back, "work.match.failed");
        }
    }

    public override void Define(PageBody page)
    {
        page.Title("work.rematch");
        if (match.Work is not { } work || match.Search.State is null) return;
        var back = WorkPage.Path + WorkActions.Id(work.Id);
        if (_take is { } take) { Question(page, work, take, back); return; }
        if (_detail is { } hit) { page.AddDialog(HitView.Card("work.rematch", match.Search, hit)); return; }

        var words = new FormControl("q", "works.add.words", FormState.Empty, ControlKind.Search, 200, match.Search.Words).LabelHidden();
        if (_focus is null) words.Autofocus();
        var line = new El(Tag.Div, new El(Tag.Div, words).Class("g"), new Button("works.add.search", ButtonKind.Primary) { IconName = Ic.Search, Name = "go", Value = "1" }).Class("row");
        page.AddDialog(new DialogCard("work.rematch", back,
            [new Form(Rematch.AddressOf(work.Id), line) { Get = true, Layout = "stack" }, _focus is null ? match.Search.Live() : match.Search.Content(_focus)], [], [], 'w'));
    }

    // one question before anything changes: what is replaced, what stays and what goes. No key has the cursor, so Enter takes nothing.
    private void Question(PageBody page, WorkDetailsV1 work, MetadataHit hit, string back)
    {
        var name = hit.Result.Title + " (" + string.Join(", ", new[] { MetadataHits.ProviderName(hit.Result.Namespace), hit.Result.ReleaseYear?.ToString(CultureInfo.InvariantCulture) }.OfType<string>()) + ")";
        var (lost, problem) = (_lost, _problem);
        var question = new Compose((ref Html h) =>
        {
            h.Open(Tag.P);
            h.Set(Attr.Data("rest"), "1");
            if (problem is not null) h.T(problem);
            else h.T("work.match.question", ("title", work.CanonicalTitle), ("entry", name));
            h.Close(Tag.P);
            foreach (var loss in lost)
            {
                h.Open(Tag.P); h.Open(Tag.B);
                h.T("work.match.lost." + loss.WorkUnitTypeId.ToString().ToLowerInvariant() + (loss.Count == 1 ? ".one" : ".other"), ("count", loss.Count.ToString(CultureInfo.InvariantCulture)));
                h.Close(Tag.B); h.Close(Tag.P);
            }
        });
        const string formId = "match-form";
        var cancel = new LinkButton(match.Search.Address, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X, Dialog = true };
        var send = new Form(match.TakeAddress(hit), new HiddenField(VersionField, work.Version.ToString(CultureInfo.InvariantCulture))) { Id = formId, Layout = "" };
        IComponent[] keys = problem is not null ? [cancel] : [cancel, new Button("work.match.take", lost.Count > 0 ? ButtonKind.Danger : ButtonKind.Primary) { FormId = formId, IconName = Ic.Check }];
        // the small card of a question; not ConfirmDialog, whose "Cancel" closes the whole window where this one leads back to the hits
        page.AddDialog(new DialogCard("work.rematch", match.Search.Address, [question, send], [], keys, 's') { CrossGoesBack = true });
    }
}

/// <summary>The catalogs and the found entries of a running search for a title's match, asked for again when a catalog has answered.</summary>
[Budget(Calls = 4, Trips = 16)]
[Part("/works/{id}/match/hits", WorkPage.Permission)]
public sealed class RematchPart(Rematch match) : Part
{
    public override async ValueTask Load(PageContext c)
    {
        if (await match.LoadAsync(c) is { } error) c.Fail(error);
        else if (match.Search.State is null) c.Fail(Error.Invalid("invalid", "Nothing was searched."));
    }

    public override IComponent Define() => match.Search.Content(null);
}
