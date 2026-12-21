using System.Globalization;
using System.Text.RegularExpressions;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Instance.V1;
using Jularr.Backend.Data.Admin.Speech.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.User.Speech.V1;
using Jularr.Backend.Service.Admin.Instance.V1;
using Jularr.Backend.Service.Admin.Speech.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// Speech, the read-aloud voices (the owner's decision of 2026-12-20 in docs/plans/admin-pages.md): one sentence of explanation, a search and a language filter in the address, the voices 25 to a page, each with ONE state (off or active) and one post button
/// "Switch on" or "Switch off"; the sample is a plain link to the voice's sample and the details (licence, checksum, size) are folded in the row. "Refresh list" is the page's action. Without the Reading module (speech needs it) the page says so and leads to Features.
/// The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>). A plain page without script: switching a voice on downloads it inside the post, so the browser waits until it is
/// there; there is no live percent, because the service gives no progress.
/// </summary>
// four trips: the mapped account, the modules, the voices, the voices of the next page
[Page(Path, DownloadsPage.Permission), Budget(Trips = 4)]
public sealed class SpeechPage(BaseSessionBridge bridge, ReadInstanceModulesV1 readModules, ReadSpeechModelsV1 read) : Page
{
    public const string Path = SystemViews.Speech;
    internal const string Module = "Reading";
    internal const int PageSize = 25;

    private bool _moduleOff;
    private string _q = "", _language = "";
    private int _number = 1;
    private SpeechModelCatalogV1? _catalog;
    private bool _more;

    internal static string Address(string q, string language, int page)
    {
        var parts = new List<string>(3);
        if (q.Length > 0) parts.Add("q=" + Uri.EscapeDataString(q));
        if (language.Length > 0) parts.Add("language=" + Uri.EscapeDataString(language));
        if (page > 1) parts.Add("page=" + page.ToString(CultureInfo.InvariantCulture));
        return parts.Count == 0 ? Path : Path + "?" + string.Join('&', parts);
    }

    internal static async Task<bool> ModuleOnAsync(ReadInstanceModulesV1 readModules, CancellationToken ct) =>
        (await readModules.ExecuteAsync<BaseDataList<InstanceModuleDetailsV1>>(new ReadInstanceModulesParametersV1(), ct)).Any(m => m.Key == Module && m.IsEnabled);

    public override async ValueTask Load(PageContext c)
    {
        _q = (c.Query("q") ?? "").Trim();
        if (_q.Length > 100) _q = _q[..100];
        _language = (c.Query("language") ?? "").Trim();
        if (_language.Length > 20) _language = "";
        _number = Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _moduleOff = !await ModuleOnAsync(readModules, c.Ct);
        if (_moduleOff) return;
        try
        {
            _catalog = await read.ExecuteAsync<SpeechModelCatalogV1>(Parameters(_number), c.Ct);
            _more = _catalog.Models.Items.Count == PageSize && (await read.ExecuteAsync<SpeechModelCatalogV1>(Parameters(_number + 1), c.Ct)).Models.Items.Count > 0;
        }
        catch (ServiceUnavailableException) { c.Fail(new Error(ErrorKind.Unavailable, "speech_catalog_unavailable", "The voice list cannot be read.")); }
    }

    private SearchSpeechModelsParametersV1 Parameters(int page) => new(_q.Length == 0 ? null : _q, _language.Length == 0 ? null : _language, page, PageSize);

    public override void Define(PageBody page)
    {
        page.Title("speech.title");
        page.Add(SystemViews.LanguageTabs(Path));
        if (_moduleOff) { page.Add(new EmptyState(Ic.Volume, "speech.module_off", "speech.module_off_text", SystemViews.Features, "speech.module_off_link", Ic.Sliders)); return; }
        page.Action(new PostButton(SpeechRefreshPage.Path, "speech.refresh") { IconName = Ic.Refresh, Mini = false });
        page.Add(new Muted("speech.explain"));
        if (_catalog is not { } catalog) return;

        var languages = catalog.Languages.Select(x => MenuItem.Link(null, Address(_q, x, 1), current: x == _language, text: x)).ToList();
        languages.Insert(0, MenuItem.Link("speech.all_languages", Address(_q, "", 1), current: _language.Length == 0));
        var chips = _language.Length == 0 ? [] : new[] { new ToolbarChip("", Address(_q, "", 1), "speech.chip_language", [("language", _language)]) };
        page.Add(new Toolbar("speech.search", Path)
        {
            SearchPlaceholderKey = "speech.search", SearchValue = _q, Keep = _language.Length == 0 ? [] : [("language", _language)], Chips = chips,
            Menu = new Menu("speech.filter_language", [MenuItem.Heading("speech.filter_language"), .. languages]) { IconName = Ic.Globe },
        });

        if (catalog.Models.Items.Count == 0) { page.Add(new EmptyState(Ic.Search, "speech.empty", "speech.empty_text")); return; }
        var here = Address(_q, _language, _number);
        page.Add(new Card(null, new RowList(catalog.Models.Items.Select(voice => (IComponent)Row(voice, here)))) { Flush = true });
        page.Add(new Pager(_more ? Address(_q, _language, _number + 1) : null));
    }

    private static IComponent Row(SpeechModelV1 voice, string here)
    {
        var line = new Compose((ref Html h) => { h.Text(voice.Language); h.Text(" · "); h.Bytes(voice.SizeBytes); });
        var fields = new (string Name, string Value)[] { ("version", DownloadViews.Number(voice.Revision)), ("next", here) };
        IComponent button = voice.IsEnabled
            ? new PostButton(SpeechSwitchPage.Address(voice.Sha256), "speech.switch_off") { IconName = Ic.X, Fields = [.. fields, ("on", "0")] }
            : new PostButton(SpeechSwitchPage.Address(voice.Sha256), "speech.switch_on")
            {
                Kind = ButtonKind.Primary, IconName = Ic.Check, Fields = [.. fields, ("on", "1")],
                ConfirmHref = voice.RequiresLicenseAcceptance ? SpeechSwitchPage.Address(voice.Sha256) + "?next=" + Uri.EscapeDataString(here) : null,
            };
        var state = new StateChip(voice.IsEnabled ? "speech.state_active" : "speech.state_off", voice.IsEnabled ? "ok" : "paused");
        var end = new List<IComponent> { state };
        if (voice.SampleUrl is { } sample) end.Add(new LinkButton(sample, "speech.sample", ButtonKind.Quiet) { IconName = Ic.Volume, Mini = true, NewTab = true });
        end.Add(button);
        var details = new FoldCard("speech.details", new Facts(
            ("speech.license", Linked(voice.LicenseUrl, voice.RequiresLicenseAcceptance ? null : voice.License, "speech.license_review")),
            ("speech.checksum", new MonoText(voice.Sha256)),
            ("speech.size", new Compose((ref Html h) => h.Bytes(voice.SizeBytes))),
            ("speech.source", Linked(voice.Source, null, "speech.source_open"))));
        return new ListRow(new Lead(Ic.Volume, voice.IsEnabled ? "accent" : null), new Text(voice.Name), line, [.. end]) { Extra = [details] };
    }

    private static Compose Linked(string href, string? text, string key) => new((ref Html h) =>
    {
        h.Open(Tag.A); h.Set(Attr.Href, href); h.Set(Attr.Rel, "noopener noreferrer"); if (text is null) h.T(key); else h.Text(text); h.Close(Tag.A);
    });
}

/// <summary>
/// Switch a voice on or off: the post door of the row's button (back to the list), and the question for a voice whose licence must be accepted (a get shows it; the post with the box "accept" switches it on). Switching on downloads the voice inside the post.
/// The hash must be one of the catalogue's; the backend checks the licence and the version again.
/// </summary>
[Page(Start + "{hash}", DownloadsPage.Permission, MaxBody = 2048)]
public sealed class SpeechSwitchPage(BaseSessionBridge bridge, ReadInstanceModulesV1 readModules, ReadSpeechModelsV1 read, UpdateSpeechModelV1 update) : Page
{
    public const string Start = SpeechPage.Path + "/switch/";
    private static readonly Regex HashRule = new("^[0-9a-f]{64}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    internal static string Address(string hash) => Start + hash;

    private SpeechModelV1? _voice;
    private long _version;
    private string _next = SpeechPage.Path;

    // one voice by its hash: the catalogue is read page by page (it is small), null when no voice has it
    private async Task<SpeechModelV1?> FindAsync(string? hash, CancellationToken ct)
    {
        if (hash is null || !HashRule.IsMatch(hash)) return null;
        for (var number = 1; number <= 40; number++)
        {
            var items = (await read.ExecuteAsync<SpeechModelCatalogV1>(new SearchSpeechModelsParametersV1(page: number, pageSize: 100), ct)).Models.Items;
            if (items.FirstOrDefault(x => x.Sha256 == hash) is { } found) return found;
            if (items.Count < 100) return null;
        }

        return null;
    }

    private static string Back(string? next) => next is { Length: > 0 } && RequestChecks.LocalOrNull(next) is { } local && (local == SpeechPage.Path || local.StartsWith(SpeechPage.Path + "?", StringComparison.Ordinal)) ? local : SpeechPage.Path;

    public override async ValueTask Load(PageContext c)
    {
        _next = Back(c.Query("next"));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _voice = await FindAsync(c.Route("hash"), c.Ct);
        // the question is only for a voice that is off and has conditions
        if (_voice is not { IsEnabled: false, RequiresLicenseAcceptance: true }) { c.Fail(Error.NotFound("voice_not_found", "No such voice.")); return; }
        _version = _voice.Revision;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var on = form.Get("on");
        if (on is not ("0" or "1") || !long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version)) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var back = Back(form.Get("next"));
        var voice = await FindAsync(c.Route("hash"), c.Ct);
        if (voice is null) return PageResult.Fail(Error.NotFound("voice_not_found", "No such voice."));
        if (!await SpeechPage.ModuleOnAsync(readModules, c.Ct)) return PageResult.Redirect(back);
        var enable = on == "1";
        try { await update.ExecuteAsync<UpdateResult>(new SpeechModelParametersV1(voice.Sha256), new UpdateSpeechModelDataV1(enable, version, form.Get("accept") == "1"), c.Ct); }
        catch (DataValidationException exception) { return PageResult.Fail(new Error(ErrorKind.Invalid, exception.Code, "The voice could not be changed.", TextKey: "speech.err." + exception.Code)); }
        catch (ServiceUnavailableException exception) { return PageResult.Fail(new Error(ErrorKind.Unavailable, exception.Code, "The voice could not be downloaded.", TextKey: "speech.err." + exception.Code)); }
        return PageResult.Redirect(back, enable ? "speech.hint.on" : "speech.hint.off");
    }

    public override void Define(PageBody page)
    {
        var voice = _voice!;
        page.Title("speech.accept_title").AddDialog(new ConfirmDialog("speech.accept_title", [new Muted(new Say("speech.accept_text", ("name", voice.Name), ("license", voice.License)))], "speech.accept", Address(voice.Sha256), _next,
            danger: false, icon: Ic.Check)
        {
            Fields = [new HiddenField("on", "1"), new HiddenField("accept", "1"), new HiddenField("next", _next), new HiddenField("version", _version.ToString(CultureInfo.InvariantCulture))],
        });
    }
}

/// <summary>The post door of "Refresh list": the catalogue looks for new voices (metadata only, no download), then back to <see cref="SpeechPage"/>. The service allows one refresh a minute.</summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class SpeechRefreshPage(BaseSessionBridge bridge, ReadInstanceModulesV1 readModules, RefreshSpeechModelsV1 refresh) : Page
{
    public const string Path = SpeechPage.Path + "/refresh";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        if (!await SpeechPage.ModuleOnAsync(readModules, c.Ct)) return PageResult.Redirect(SpeechPage.Path);
        try { await refresh.ExecuteAsync<UpdateResult>(new SpeechModelsParametersV1(), default(NoData), c.Ct); }
        catch (ServiceUnavailableException exception) { return PageResult.Fail(new Error(ErrorKind.Unavailable, exception.Code, "The list could not be refreshed.", TextKey: "speech.err." + exception.Code)); }
        return PageResult.Redirect(SpeechPage.Path, "speech.hint.refreshed");
    }

    public override void Define(PageBody page) { }
}
