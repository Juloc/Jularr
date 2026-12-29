using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// Takeover, the second tab of Sources (<c>/admin/sources/takeover</c>): read another *arr app once and take it over, as a wizard of three steps on one address. Step 1 asks for the app, its address and its key and posts to this page; the answer is
/// step 2, the PREVIEW (<see cref="RunTakeoverV1"/> with Apply false: nothing is written), which lists what would be taken over, maps each root folder to a library (the suggestion preselected) and offers the quality sizes that differ as ticks. Its post is step 3,
/// "Take over" (Apply true), and ends on the Sources page with a hint. The state of step 2 travels in hidden fields and is never believed: the last step reads everything again and the service checks it once more. The API key is never in an address and never
/// written back: step 2 asks for it again (as the old page did), the field is empty after every answer. A failure of either run shows step 1 again with the error, the typed address kept and the key empty.
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 32768), Budget(Trips = 8)]
public sealed class TakeoverPage(BaseSessionBridge bridge, RunTakeoverV1 run) : Page
{
    public const string Path = SourceViews.Takeover;
    private const int MaxFolders = 50, MaxSizes = 50;

    // what the preview answered (step 2); null shows step 1
    private IReadOnlyList<TakeoverItemV1>? _items;
    private TakeoverSourceType _source;
    private string _url = "";

    // the root folders of the preview with the libraries each can go to, in the order of the preview
    private static List<(string Path, List<TakeoverItemV1> Libraries)> Folders(IReadOnlyList<TakeoverItemV1> items)
    {
        var folders = new List<(string Path, List<TakeoverItemV1> Libraries)>();
        foreach (var item in items.Where(x => x is { TakeoverItemTypeId: TakeoverItemType.RootFolder, LibraryRootId: not null }))
        {
            var at = folders.FindIndex(x => x.Path == item.Name);
            if (at < 0) folders.Add((item.Name, [item])); else folders[at].Libraries.Add(item);
        }

        return folders;
    }

    // nothing is read when the page opens: the form is empty; only the person's account must map
    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) c.Fail(Error.Forbidden("no_account"));
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var wrong = new Dictionary<string, string>();
        var url = form.Get("url").Trim();
        var key = form.Get("key");
        if (!byte.TryParse(form.Get("source"), NumberStyles.None, CultureInfo.InvariantCulture, out var number) || !Enum.IsDefined((TakeoverSourceType)number)) wrong["source"] = "invalid";
        if (url.Length == 0) wrong["url"] = "required";
        else if (url.Length > 500 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) wrong["url"] = "invalid";
        if (key.Trim().Length == 0) wrong["key"] = "required"; else if (key.Length > 200) wrong["key"] = "too_long";
        var apply = form.Get("step") == "apply";

        // the folders chosen and the sizes ticked on step 2: read again here, the service checks them against what the source holds
        var rootFolders = new List<string>();
        var sizes = new List<string>();
        if (apply)
        {
            for (var i = 0; i < MaxFolders && form.Get("folder" + i.ToString(CultureInfo.InvariantCulture)) is { Length: > 0 } path; i++)
            {
                var library = form.Get("library" + i.ToString(CultureInfo.InvariantCulture));
                if (library.Length == 0) continue;
                if (path.Length > 500 || !long.TryParse(library, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) { wrong["library"] = "invalid"; continue; }
                rootFolders.Add(id.ToString(CultureInfo.InvariantCulture) + ":" + path);
            }

            foreach (var size in form.GetAll("sizes").Distinct().Take(MaxSizes + 1))
            {
                if (size.Length is 0 or > 100 || sizes.Count >= MaxSizes) wrong["sizes"] = "invalid"; else sizes.Add(size);
            }
        }

        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));

        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var source = (TakeoverSourceType)number;
        try
        {
            var data = new RunTakeoverDataV1(source, url.TrimEnd('/'), key, apply, apply ? [.. rootFolders] : null, null, null, apply && sizes.Count > 0 ? [.. sizes] : null);
            IReadOnlyList<TakeoverItemV1> items = [.. await run.ExecuteAsync<BaseDataList<TakeoverItemV1>>(new TakeoverParametersV1(), data, c.Ct)];
            if (apply)
            {
                var done = items.Count(x => x.OutcomeKey is "takeover_added" or "takeover_wanted");
                return PageResult.Redirect(SourcesPage.Path, "takeover.hint.done", [("n", done)]);
            }

            _items = items;
            _source = source;
            _url = url;
            return PageResult.Render();
        }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden("module_off")); }
        catch (DataValidationException exception) { return PageResult.Again(Problem(exception.Code)); }
        catch (ServiceUnavailableException exception) { return PageResult.Again(Problem(exception.Code)); }
    }

    // the words of a refusal; a code without words says that it failed
    private static Error Problem(string code) =>
        new(ErrorKind.Invalid, code, "The takeover could not run.", TextKey: code is "takeover_unreachable" or "takeover_authentication_failed" or "invalid_url" ? "takeover.err." + code : "takeover.err.failed");

    private static readonly Column<TakeoverItemV1>[] Columns =
    [
        new("takeover.col.kind", static (ref Html h, TakeoverItemV1 item) => h.T("takeover.kind." + item.TakeoverItemTypeId.ToString().ToLowerInvariant())) { Width = ColumnWidth.Narrow },
        new("takeover.col.name", static (ref Html h, TakeoverItemV1 item) => h.Text(item.Name)) { KeepWide = true },
        new("takeover.col.outcome", static (ref Html h, TakeoverItemV1 item) =>
        {
            if (h.Texts.Has("takeover.outcome." + item.OutcomeKey)) h.T("takeover.outcome." + item.OutcomeKey); else h.T("takeover.outcome.other");
        }),
    ];

    public override void Define(PageBody page)
    {
        page.Title("takeover.title");
        page.Add(SourceViews.Tabs(Path));
        page.Layout("stack");
        page.Add(new FlowSteps("takeover.steps", _items is null ? "connect" : "review",
            new FlowStep("connect", "takeover.step.connect", Path), new FlowStep("review", "takeover.step.review"), new FlowStep("apply", "takeover.step.apply")));
        if (_items is null) Connect(page); else Review(page, _items);
    }

    private void Connect(PageBody page)
    {
        var choices = Enum.GetValues<TakeoverSourceType>().Select(x => new Choice(((byte)x).ToString(CultureInfo.InvariantCulture), "takeover.source." + x.ToString().ToLowerInvariant())).ToArray();
        page.Add(new Muted("takeover.connect_text"));
        page.Add(new Form(Path,
            new HiddenField("step", "connect"),
            new FormSelect("source", "takeover.f.source", Form, choices, ((byte)TakeoverSourceType.Prowlarr).ToString(CultureInfo.InvariantCulture)) { Dropdown = true },
            new FormControl("url", "takeover.f.url", Form, ControlKind.Text, 500).Required().Hint("takeover.f.url_hint"),
            new FormControl("key", "takeover.f.key", Form, ControlKind.Password, 200).Required().NoEcho().Hint("takeover.f.key_hint"),
            new ActionBar(null, null, new Button("takeover.preview", ButtonKind.Primary))));
    }

    private void Review(PageBody page, IReadOnlyList<TakeoverItemV1> items)
    {
        var shown = items.Where(x => x.LibraryRootId is null).ToArray();
        var folders = Folders(items);
        var sizes = items.Where(x => x is { TakeoverItemTypeId: TakeoverItemType.QualitySize, OutcomeKey: "takeover_size_differs" }).ToArray();
        var children = new List<IComponent>
        {
            new HiddenField("step", "apply"),
            new HiddenField("source", ((byte)_source).ToString(CultureInfo.InvariantCulture)),
            new HiddenField("url", _url),
            new Muted("takeover.review_text"),
            new Card("takeover.items", new Table<TakeoverItemV1>(shown, Columns, "takeover.empty")),
        };
        for (var i = 0; i < Math.Min(folders.Count, MaxFolders); i++)
        {
            var number = i.ToString(CultureInfo.InvariantCulture);
            var libraries = folders[i].Libraries;
            var chosen = libraries.FirstOrDefault(x => x.OutcomeKey is "takeover_assigned") ?? libraries.FirstOrDefault(x => x.OutcomeKey is "takeover_suggested");
            var options = new List<Choice> { new("", "takeover.library_default") };
            options.AddRange(libraries.Select(x => new Choice(x.LibraryRootId!.Value.ToString(CultureInfo.InvariantCulture), "takeover.library_default", Text: x.LibraryName)));
            children.Add(new HiddenField("folder" + number, folders[i].Path));
            children.Add(new Muted(new Text(folders[i].Path)));
            children.Add(new FormSelect("library" + number, "takeover.folder_label", Form, [.. options], chosen?.LibraryRootId?.ToString(CultureInfo.InvariantCulture) ?? "") { Dropdown = true }.Hint("takeover.folder_hint"));
        }

        if (sizes.Length > 0)
            children.Add(new CheckList("sizes", "takeover.sizes", Form, [.. sizes.Select(x => new CheckRow(SizeQuality(x), null, false, x.Name))]));
        children.Add(new FormControl("key", "takeover.f.key", Form, ControlKind.Password, 200).Required().NoEcho().Hint("takeover.key_again"));
        children.Add(new ActionBar(null, null, new LinkButton(Path, "takeover.back", ButtonKind.Quiet), new Button("takeover.apply", ButtonKind.Primary)));
        page.Add(new Form(Path, [.. children]));
    }

    // "WEBDL-1080p: 5 / 20 / 100 MB/min" is the quality WEBDL-1080p, the name the service takes the tick by
    private static string SizeQuality(TakeoverItemV1 item) => item.Name.IndexOf(": ", StringComparison.Ordinal) is > 0 and var end ? item.Name[..end] : item.Name;
}
