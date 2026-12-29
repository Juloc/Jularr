using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web;
using Base.Web.Settings;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Admin.Provider.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jularr.Web.Pages;

/// <summary>
/// "Add a title" (<c>/works/add</c>) as a window over the list of titles: one search field and the kind, the switches "monitor" and "search now" of the account, the catalogs that are asked and what they found. A row adds its title
/// (<see cref="ImportMetadataWorkV1"/>; the found entry is looked up again in the kept search, nothing else of the browser is trusted) and the window stays. A title that is here has its way there instead.
/// </summary>
[Budget(Calls = 4, Trips = 40)]
[Page(Path, WorkPage.Permission, MaxBody = 4096)]
public sealed class AddTitlePage(BaseSessionBridge bridge, TitleSearch add, MetadataSearchRuns runs, ImportMetadataWorkV1 import, SettingsStore settings, IConfiguration configuration, ILogger<AddTitlePage> logger) : Page
{
    public const string Path = "/works/add";
    public const string ActionField = "do", AddAction = "add";
    private const string ToggleField = "toggle";

    private long? _focus;
    private string? _message;
    private MetadataHit? _detail;

    public override async ValueTask Load(PageContext c)
    {
        AddTitleKeys.Use(add);
        if (c.Request.Method == "POST") return;
        if (await add.LoadAsync(c, again: c.Query("go") is not null) is { } error) { c.Fail(error); return; }
        if (add.State is not { } state) return;
        if (long.TryParse(c.Query("hit"), NumberStyles.None, CultureInfo.InvariantCulture, out var hit)) _detail = runs.FindHit(state.Id, hit);
        if (long.TryParse(c.Query("at"), NumberStyles.None, CultureInfo.InvariantCulture, out var at)) _focus = at;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        AddTitleKeys.Use(add);
        if (await add.LoadAsync(c) is { } error) return PageResult.Fail(error);
        if (c.Query(ToggleField) is not null)
        {
            // the two switches are one form that saves at once; a switch that is off is not in it
            await settings.SetAsync(c.Caller!.UserId, TitleSearch.MonitorKey, form.Get("monitor") == "1" ? "true" : "false", c.Ct);
            await settings.SetAsync(c.Caller!.UserId, TitleSearch.SearchKey, form.Get("search") == "1" ? "true" : "false", c.Ct);
        }
        else if (form.Get(ActionField) == AddAction && long.TryParse(c.Query("hit"), NumberStyles.None, CultureInfo.InvariantCulture, out var key))
        {
            await AddAsync(c, key);
        }
        else return PageResult.Fail(Error.Invalid("invalid", "Unknown action."));

        // without script there is no window to write again: the page is loaded anew, unless it has something to say
        if (!c.Request.Headers.ContainsKey("X-Base-Dialog") && _message is null) return PageResult.Redirect(add.Address);
        return await add.LoadAsync(c) is { } after ? PageResult.Fail(after) : PageResult.Render();
    }

    private async ValueTask AddAsync(PageContext c, long key)
    {
        if (add.State is not { } state || runs.FindHit(state.Id, key) is not { } hit) { _message = "works.add.too_old"; return; }
        _focus = key;
        // a second press, or a title that came meanwhile: nothing is added twice
        if (!runs.TryBeginAdd(state.Id, key)) return;
        long? work = null;
        string? problem = null;
        try
        {
            // a preview asks no catalog
            if (PreviewMode.IsOn(configuration)) problem = "works.add.preview";
            else
            {
                await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
                if (scope is null) problem = "works.add.not_allowed";
                else
                {
                    var (type, result) = (hit.Question.MediaTypeId, hit.Result);
                    var added = await import.ExecuteAsync<WorkDetailsV1>(new CreateWorkParametersV1(),
                        new ImportMetadataWorkDataV1(type, result.ExternalId, hit.Question.MediaSubtypeId, result.Namespace, add.Monitor, add.SearchNow && type != MediaType.Game), c.Ct);
                    work = added.Id;
                }
            }
        }
        catch (ServiceUnavailableException) { problem = "works.add.unreachable"; }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "A found title could not be added.");
            problem = "works.add.not_added";
        }
        finally
        {
            runs.EndAdd(state.Id, key, work, problem);
        }
    }

    public override void Define(PageBody page)
    {
        page.Title("works.add");
        if (_detail is { } hit)
        {
            page.AddDialog(HitView.Card("works.add", add, hit));
            return;
        }

        var body = new List<IComponent>(4);
        if (_message is { } message) body.Add(Notice.Warn(message));
        Choice[] kinds = [new(MetadataSearchRuns.AllKinds, "works.add.all"), .. WorksList.Kinds.Select(kind => new Choice(kind.Key, "works.filter." + kind.Key))];
        var words = new FormControl("q", "works.add.words", FormState.Empty, ControlKind.Search, 200, add.Words).LabelHidden();
        // the cursor is in the field, unless a row of the list takes it
        if (_focus is null) words.Autofocus();
        // the field takes the width that is left and keeps its key beside it; the kind goes under them where there is no room
        var line = new El(Tag.Div, new El(Tag.Div, words).Class("g"), new Button("works.add.search", ButtonKind.Primary) { IconName = Ic.Search, Name = "go", Value = "1" }).Class("row");
        body.Add(new Form(Path, new El(Tag.Div, line).Class("grow"), new FormSelect("kind", "works.type", FormState.Empty, kinds, add.Kind) { Dropdown = true, HideLabel = true }) { Get = true, Layout = "cluster" });
        body.Add(new Form(add.Address + "&" + ToggleField + "=1", new FormSwitch("monitor", "works.add.monitor", FormState.Empty, add.Monitor), new FormSwitch("search", "works.add.search_now", FormState.Empty, add.SearchNow))
            { Autosave = true, Layout = "cluster" });
        body.Add(add.State is null ? new EmptyState(Ic.Search, "works.add.start", "works.add.start_text") : _focus is null ? add.Live() : add.Content(_focus));
        page.AddDialog(new DialogCard("works.add", WorksPage.Path, [.. body], [], [], 'w'));
    }
}

internal static class AddTitlePartRoute
{
    public const string Path = "/works/add/hits";
}

/// <summary>What the key of a row does where a title is added: it adds, or it leads to the title that is here.</summary>
internal static class AddTitleKeys
{
    public static void Use(TitleSearch search) => search.For(AddTitlePage.Path, AddTitlePartRoute.Path, hit => hit.WorkId is { } work
        ? new HitKey(hit.IsAdded ? "works.add.added" : "works.add.here", hit.IsAdded ? Ic.Right : Ic.Eye, WorkPage.Path + WorkActions.Id(work))
        : new HitKey("works.add.add", Ic.Plus, Post: new MediaPost(search.HitAddress(hit), (AddTitlePage.ActionField, AddTitlePage.AddAction))));
}

/// <summary>The catalogs and the found titles of a running search, asked for again when a catalog has answered.</summary>
[Budget(Calls = 3, Trips = 12)]
[Part(AddTitlePartRoute.Path, WorkPage.Permission)]
public sealed class AddTitlePart(TitleSearch add) : Part
{
    public override async ValueTask Load(PageContext c)
    {
        AddTitleKeys.Use(add);
        if (await add.LoadAsync(c) is { } error) c.Fail(error);
        else if (add.State is null) c.Fail(Error.Invalid("invalid", "Nothing was searched."));
    }

    public override IComponent Define() => add.Content(null);
}
