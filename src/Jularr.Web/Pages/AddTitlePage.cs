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
/// The search for a new title as it stands now: the words and the kind of the address, the two switches of the account, each catalog with what it has answered and the found titles. The window and the piece of it that is
/// asked for again after every answer load the same thing. The first load begins the search (<see cref="MetadataSearchRuns"/>), which asks every kind on its own; nothing waits for it.
/// </summary>
public sealed class AddTitle(BaseSessionBridge bridge, ReadMetadataSearchProvidersV1 readProviders, MetadataSearchRuns runs, SettingsStore settings, TextCatalog catalog)
{
    public const string Region = "hits";
    public const string MonitorKey = "jularr.add.monitor", SearchKey = "jularr.add.search";
    private const string StreamStart = "/api/live/metadata-search/";
    private const int WaitingRows = 6, MaxWords = 200;

    private static readonly string[] Kinds = [MetadataSearchRuns.AllKinds, "movie", "series", "anime", "manga", "lightnovel", "book", "music", "game"];

    private TextSet _texts = TextSet.Empty;

    public MetadataSearchState? State { get; private set; }
    public string Words { get; private set; } = "";
    public string Kind { get; private set; } = MetadataSearchRuns.AllKinds;

    /// <summary>The catalog whose titles alone are shown, or null.</summary>
    public string? From { get; private set; }

    public bool Monitor { get; private set; } = true;
    public bool SearchNow { get; private set; } = true;

    public string Address => AddressOf(AddTitlePage.Path, Words, Kind, From);

    private static string AddressOf(string path, string words, string kind, string? from) =>
        path + "?kind=" + kind + (words.Length > 0 ? "&q=" + Uri.EscapeDataString(words) : "") + (from is null ? "" : "&from=" + from);

    /// <summary>What went wrong, or null. <paramref name="again"/>: the search was asked for by hand, so a catalog that failed is asked anew.</summary>
    public async ValueTask<Error?> LoadAsync(PageContext c, bool again = false)
    {
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        Words = (c.Query("q") ?? "").Trim();
        if (Words.Length > MaxWords) Words = Words[..MaxWords];
        Kind = c.Query("kind") is { } kind && Kinds.Contains(kind) ? kind : MetadataSearchRuns.AllKinds;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return Error.Forbidden("no_account");
        // the service refuses a person who may not add titles, before anything is asked of a catalog
        var providers = await readProviders.ExecuteAsync<BaseDataList<ProviderDetailsV1>>(new SearchMetadataParametersV1(), c.Ct);
        if (Words.Length > 0) State = runs.Start(Kind, Words, [.. providers], again);
        // a press on a catalog that did not answer asks it again
        if (State is not null && c.Request.Method != "POST" && c.Query("retry") is { Length: > 0 } retry) State = runs.AskAgain(State.Id, retry) ?? State;
        From = c.Query("from") is { } from && State?.Providers.Any(provider => provider.Key == from) == true ? from : null;
        var kept = await settings.GetAllAsync(c.Caller!.UserId, c.Ct);
        (Monitor, SearchNow) = (kept.GetValueOrDefault(MonitorKey) != "false", kept.GetValueOrDefault(SearchKey) != "false");
        return null;
    }

    public IComponent Live() => new LiveRegion(Region, AddressOf(AddTitlePartRoute.Path, Words, Kind, From), StreamStart + State!.Id, Content(null)) { Readings = true, Waiting = State.IsRunning };

    public IComponent Content(long? focus)
    {
        var state = State!;
        var shown = state.Hits.Where(hit => From is null || hit.Question.ProviderKey == From).ToArray();
        var parts = new List<IComponent>(3) { new Chips("works.add.catalogs", [.. state.Providers.Select(Catalog)]) { Wrap = true } };
        if (shown.Length > 0) parts.Add(new MetadataHits(shown, TitleAddress, Key, _texts, focus).List());
        else if (!state.IsRunning) parts.Add(new EmptyState(Ic.Search, "works.add.none", "works.add.none_text"));
        parts.Add(new Muted(new Compose((ref Html h) => Standing(ref h, state, shown.Length))));
        return new El(Tag.Div, [.. parts]).Class("stack");
    }

    /// <summary>The address of one found title in this search.</summary>
    public string HitAddress(MetadataHit hit) => Address + "&hit=" + hit.Key.ToString(CultureInfo.InvariantCulture);

    // the title of a row leads to the title where it is here, else to what the catalog says of it
    private string TitleAddress(MetadataHit hit) => hit.WorkId is { } work ? WorkPage.Path + work.ToString(CultureInfo.InvariantCulture) : HitAddress(hit);

    public string KindWord(MetadataHit hit) => MediaCards.Plain(_texts, "works.kind." + hit.Question.Kind);

    public HitKey Key(MetadataHit hit) => hit.WorkId is { } work
        ? new HitKey(hit.IsAdded ? "works.add.added" : "works.add.here", hit.IsAdded ? Ic.Right : Ic.Eye, WorkPage.Path + work.ToString(CultureInfo.InvariantCulture))
        : new HitKey("works.add.add", Ic.Plus, Post: new MediaPost(HitAddress(hit), (AddTitlePage.ActionField, AddTitlePage.AddAction)));

    // a catalog with how it stands: a ring while it is asked, then the number of its titles (a press shows only those), or why there are none
    private Chip Catalog(MetadataProviderAnswer provider)
    {
        var name = MetadataHits.ProviderName(provider.Key);
        string Why(string key) => MediaCards.Plain(_texts, key).Replace("{name}", name, StringComparison.Ordinal);
        var on = From == provider.Key;
        var href = AddressOf(AddTitlePage.Path, Words, Kind, on ? null : provider.Key);
        return provider.Status switch
        {
            MetadataAnswerStatus.Asked => new Chip(href, null, on, name) { Waiting = true },
            MetadataAnswerStatus.Answered => new Chip(href, null, on, name, Ic.Check, Count: provider.Count),
            MetadataAnswerStatus.Failed => new Chip(Address + "&retry=" + provider.Key, null, false, Why("works.add.failed_catalog"), Ic.Refresh, Tone: "danger"),
            MetadataAnswerStatus.NotSetUp => new Chip(ProvidersPage.Path, null, false, Why("works.add.not_set_up"), Ic.Alert, Tone: "danger"),
            _ => new Chip(ProvidersPage.Path, null, false, Why("works.add.off"), Ic.Alert, Tone: "warn"),
        };
    }

    private void Standing(ref Html h, MetadataSearchState state, int shown)
    {
        static string Number(int n) => n.ToString(CultureInfo.CurrentCulture);
        var asked = state.Providers.Count(provider => provider.Status is not (MetadataAnswerStatus.NotSetUp or MetadataAnswerStatus.Off));
        if (state.IsRunning) h.T("works.add.asking", ("done", Number(asked - state.Providers.Count(provider => provider.Status == MetadataAnswerStatus.Asked))), ("catalogs", Number(asked)));
        else h.T("works.add.found", ("count", Number(shown)));
    }

    /// <summary>Opens the stream the window follows and lets the running searches speak on it.</summary>
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var hub = endpoints.ServiceProvider.GetRequiredService<LiveHub>();
        endpoints.ServiceProvider.GetRequiredService<MetadataSearchRuns>().Changed += name => hub.PublishRegion(Topic(name), Region);
        endpoints.MapLiveStream(StreamStart + "{run}", WorkPage.Permission, call => Topic(call["run"]), [LiveValue.Check("run", MetadataSearchRuns.IsName)]);
    }

    private static string Topic(string name) => "metadata-search:" + name;
}

/// <summary>
/// "Add a title" (<c>/works/add</c>) as a window over the list of titles: one search field and the kind, the switches "monitor" and "search now" of the account, the catalogs that are asked and what they found. A row adds its title
/// (<see cref="ImportMetadataWorkV1"/>; the found entry is looked up again in the kept search, nothing else of the browser is trusted) and the window stays. A title that is here has its way there instead.
/// </summary>
[Budget(Calls = 4, Trips = 40)]
[Page(Path, WorkPage.Permission, MaxBody = 4096)]
public sealed class AddTitlePage(BaseSessionBridge bridge, AddTitle add, MetadataSearchRuns runs, ImportMetadataWorkV1 import, SettingsStore settings, IConfiguration configuration, ILogger<AddTitlePage> logger) : Page
{
    public const string Path = "/works/add";
    public const string ActionField = "do", AddAction = "add";
    private const string ToggleField = "toggle";

    private long? _focus;
    private string? _message;
    private MetadataHit? _detail;

    public override async ValueTask Load(PageContext c)
    {
        if (c.Request.Method == "POST") return;
        if (await add.LoadAsync(c, again: c.Query("go") is not null) is { } error) { c.Fail(error); return; }
        if (add.State is not { } state) return;
        if (long.TryParse(c.Query("hit"), NumberStyles.None, CultureInfo.InvariantCulture, out var hit)) _detail = runs.FindHit(state.Id, hit);
        if (long.TryParse(c.Query("at"), NumberStyles.None, CultureInfo.InvariantCulture, out var at)) _focus = at;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (await add.LoadAsync(c) is { } error) return PageResult.Fail(error);
        if (c.Query(ToggleField) is not null)
        {
            // the two switches are one form that saves at once; a switch that is off is not in it
            await settings.SetAsync(c.Caller!.UserId, AddTitle.MonitorKey, form.Get("monitor") == "1" ? "true" : "false", c.Ct);
            await settings.SetAsync(c.Caller!.UserId, AddTitle.SearchKey, form.Get("search") == "1" ? "true" : "false", c.Ct);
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
            Detail(page, hit);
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

    // what the catalog says of one found title, in full; the way back leads to its row
    private void Detail(PageBody page, MetadataHit hit)
    {
        var result = hit.Result;
        var key = add.Key(hit);
        IComponent act = key.Post is { } post
            ? new PostButton(post.Action, key.TextKey) { IconName = key.Icon, Kind = ButtonKind.Primary, Fields = post.Fields }
            : new LinkButton(key.Href!, key.TextKey, ButtonKind.Primary) { IconName = key.Icon };
        var facts = string.Join(" · ", new[] { add.KindWord(hit), result.ReleaseYear?.ToString(CultureInfo.InvariantCulture) }.OfType<string>().Concat(MetadataHits.Facts(hit)));
        var back = add.Address + "&at=" + hit.Key.ToString(CultureInfo.InvariantCulture);
        page.AddDialog(new DialogCard("works.add", back, [new PanelHead(result.Title, facts, result.Overview)], [], [act], 'w') { CrossGoesBack = true });
    }
}

internal static class AddTitlePartRoute
{
    public const string Path = "/works/add/hits";
}

/// <summary>The catalogs and the found titles of a running search, asked for again when a catalog has answered.</summary>
[Budget(Calls = 3, Trips = 12)]
[Part(AddTitlePartRoute.Path, WorkPage.Permission)]
public sealed class AddTitlePart(AddTitle add) : Part
{
    public override async ValueTask Load(PageContext c)
    {
        if (await add.LoadAsync(c) is { } error) c.Fail(error);
        else if (add.State is null) c.Fail(Error.Invalid("invalid", "Nothing was searched."));
    }

    public override IComponent Define() => add.Content(null);
}
