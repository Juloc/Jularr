using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// The editor of one set-up source (an indexer, a subtitle provider or a direct source), for an existing one (<c>/admin/sources/{id}</c>) and a new one (<c>/admin/sources/new?type=...&amp;name=...&amp;url=...</c>, as the catalogue's "Set up" opens it):
/// one form, one save (<see cref="CreateAcquisitionConnectionV1"/>, <see cref="UpdateAcquisitionConnectionV1"/>). A failed save shows what was typed again with the error. A key or password is never written into the page, stored or typed: a field left empty keeps the stored key
/// (the backend's own rule: no key sent means the stored one stays). "Test" posts the same form and answers on the same page with every typed field kept; the backend's test (<see cref="TestAcquisitionConnectionV1"/>) takes no typed values and tests the connection as it is
/// SAVED, so the page says so and never saves behind the person's back. Delete asks first (<see cref="SourceDeletePage"/>). Download servers and clients are not here (they belong to the Downloads pages).
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 8192), Budget(Trips = 8)]
public sealed class SourceEditPage(BaseSessionBridge bridge, ReadAcquisitionConnectionV1 read, CreateAcquisitionConnectionV1 create, UpdateAcquisitionConnectionV1 update, TestAcquisitionConnectionV1 test) : Page
{
    public const string Path = SourcesPage.Path + "/{id}";
    internal const string New = SourcesPage.Path + "/new";

    internal static string Address(long id) => SourcesPage.Path + "/" + id.ToString(CultureInfo.InvariantCulture);

    /// <summary>The address of a new source of this kind, with what the catalogue knows of it.</summary>
    internal static string NewAddress(AcquisitionConnectionType type, string name, string? url) =>
        New + "?type=" + type + "&name=" + Uri.EscapeDataString(name) + (url is null ? "" : "&url=" + Uri.EscapeDataString(url));

    // the sources this page edits; download servers and clients are the Downloads pages' (and the torrent engine has no settings)
    internal static bool Editable(AcquisitionConnectionType type) => type is AcquisitionConnectionType.Newznab or AcquisitionConnectionType.Nyaa or AcquisitionConnectionType.Gutenberg or AcquisitionConnectionType.Opds
        or AcquisitionConnectionType.AnnasArchive or AcquisitionConnectionType.Narou or AcquisitionConnectionType.OpenSubtitles or AcquisitionConnectionType.SubDl;

    private static bool IsIndexer(AcquisitionConnectionType type) => type is not (AcquisitionConnectionType.OpenSubtitles or AcquisitionConnectionType.SubDl);
    private static bool HasKey(AcquisitionConnectionType type) => type is AcquisitionConnectionType.Newznab or AcquisitionConnectionType.Opds or AcquisitionConnectionType.AnnasArchive or AcquisitionConnectionType.OpenSubtitles or AcquisitionConnectionType.SubDl;
    private static bool HasUsername(AcquisitionConnectionType type) => type is AcquisitionConnectionType.Opds or AcquisitionConnectionType.OpenSubtitles;
    private static string KeyLabel(AcquisitionConnectionType type) => type switch { AcquisitionConnectionType.Opds => "sources.f.password", AcquisitionConnectionType.AnnasArchive => "sources.f.member_key", _ => "sources.f.api_key" };

    private static readonly int[] Intervals = [24, 72, 168, 336, 720];
    private static readonly MediaType[] Media = [MediaType.Movie, MediaType.Series, MediaType.Book, MediaType.Music, MediaType.Game];

    // a field of the backend's check, named as this form names it
    private static readonly Dictionary<string, string> FieldNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Name"] = "name", ["BaseUrl"] = "url", ["ApiKey"] = "key", ["Username"] = "username", ["Password"] = "password", ["Priority"] = "priority", ["Categories"] = "categories",
        ["MediaTypeIds"] = "media", ["SearchIntervalHours"] = "interval", ["QueryLimit"] = "query_limit", ["GrabLimit"] = "grab_limit"
    };

    private bool _isNew;
    private AcquisitionConnectionType _type;
    private AcquisitionConnectionDetailsV1? _item;
    private string _suggestedName = "", _suggestedUrl = "";
    private AcquisitionConnectionTestV1? _tested;

    private static bool TryKey(string? key, out bool isNew, out long id)
    {
        id = 0;
        isNew = key == "new";
        return isNew || (long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0);
    }

    private static bool TryType(string? text, out AcquisitionConnectionType type) =>
        Enum.TryParse(text, true, out type) && Enum.IsDefined(type) && Editable(type);

    public override async ValueTask Load(PageContext c)
    {
        if (!TryKey(c.Route("id"), out _isNew, out var id)) { c.Fail(Error.NotFound("source_not_found", "No such source.")); return; }
        if (_isNew)
        {
            if (!TryType(c.Query("type"), out _type)) { c.Fail(Error.NotFound("source_not_found", "No such kind of source.")); return; }
            _suggestedName = Cut(c.Query("name"), 128);
            _suggestedUrl = Cut(c.Query("url"), 500);
            return;
        }

        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _item = await read.ExecuteAsync<AcquisitionConnectionDetailsV1>(new AcquisitionConnectionParametersV1(id), c.Ct); }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("source_not_found", "No such source.")); return; }
        catch (SecurityException) { c.Fail(Error.Forbidden()); return; }
        if (!Editable(_item.AcquisitionConnectionTypeId)) { c.Fail(Error.NotFound("source_not_found", "No such source.")); return; }
        _type = _item.AcquisitionConnectionTypeId;
    }

    private static string Cut(string? text, int length) => text is null ? "" : text.Length > length ? text[..length] : text;

    // What the form posts, checked here; the backend checks again. A field the kind does not show keeps its stored value (or the default of a new source).
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!TryKey(c.Route("id"), out var isNew, out var id)) return PageResult.Fail(Error.NotFound("source_not_found", "No such source."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        AcquisitionConnectionDetailsV1? stored = null;
        AcquisitionConnectionType type;
        try
        {
            if (isNew)
            {
                if (!TryType(c.Query("type"), out type)) return PageResult.Fail(Error.NotFound("source_not_found", "No such kind of source."));
            }
            else
            {
                stored = await read.ExecuteAsync<AcquisitionConnectionDetailsV1>(new AcquisitionConnectionParametersV1(id), c.Ct);
                type = stored.AcquisitionConnectionTypeId;
                if (!Editable(type)) return PageResult.Fail(Error.NotFound("source_not_found", "No such source."));
            }
        }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("source_not_found", "No such source.")); }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden()); }

        try
        {
            // the test belongs to a saved source and runs the backend's test of it as saved
            if (!isNew && form.Get("do") == "test")
            {
                _tested = await test.ExecuteAsync<AcquisitionConnectionTestV1>(new AcquisitionConnectionParametersV1(id), default(NoData), c.Ct);
                return PageResult.Again(new Error(ErrorKind.Invalid, "test", "The test ran.", TextKey: "sources.test.title"));
            }

            var wrong = new Dictionary<string, string>();
            var data = Read(form, type, stored, wrong);
            if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));
            if (isNew) await create.ExecuteAsync<CreateAcquisitionConnectionResultV1>(data, c.Ct);
            else await update.ExecuteAsync<UpdateResult>(new AcquisitionConnectionParametersV1(id), data, c.Ct);
        }
        catch (DataValidationException exception)
        {
            return FieldNames.TryGetValue(exception.Field, out var field)
                ? PageResult.ShowAgain(new Error(ErrorKind.Invalid, exception.Code, "The source could not be saved.", new Dictionary<string, string> { [field] = exception.Code }))
                : PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The source could not be saved.", TextKey: "sources.err.other"));
        }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("source_not_found", "No such source.")); }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden()); }

        return PageResult.Redirect(SourcesPage.Path, "sources.hint.saved");
    }

    private static SaveAcquisitionConnectionDataV1 Read(FormData form, AcquisitionConnectionType type, AcquisitionConnectionDetailsV1? stored, Dictionary<string, string> wrong)
    {
        var name = form.Get("name").Trim();
        if (name.Length == 0) wrong["name"] = "required"; else if (name.Length > 128) wrong["name"] = "too_long";
        var url = form.Get("url").Trim();
        if (url.Length == 0) wrong["url"] = "required"; else if (url.Length > 500) wrong["url"] = "too_long";
        var priority = Number(form, "priority", 1, 100, true, wrong) ?? 0;

        // an empty key (or password) sends none: the backend then keeps the stored one
        string? key = null, username = null, password = null;
        if (HasKey(type) && form.Get("key").Trim() is { Length: > 0 } typedKey) { key = typedKey; if (key.Length > 256) wrong["key"] = "too_long"; }
        if (HasUsername(type) && form.Get("username").Trim() is { Length: > 0 } typedUser) { username = typedUser; if (username.Length > 128) wrong["username"] = "too_long"; }
        if (type == AcquisitionConnectionType.OpenSubtitles && form.Get("password") is { Length: > 0 } typedPassword) { password = typedPassword; if (password.Length > 256) wrong["password"] = "too_long"; }

        var enabled = form.Get("enabled") == "1";
        var searchesAutomatically = stored?.SearchesAutomatically ?? true;
        var searchesInteractively = stored?.SearchesInteractively ?? true;
        var interval = stored?.SearchIntervalHours ?? 168;
        var readsFeed = stored?.ReadsFeed ?? true;
        int[] categories = stored?.Categories ?? [], media = stored?.MediaTypeIds ?? [];
        int? queryLimit = stored?.QueryLimit, grabLimit = stored?.GrabLimit;
        if (IsIndexer(type))
        {
            searchesAutomatically = form.Get("auto") == "1";
            searchesInteractively = form.Get("interactive") == "1";
            if (int.TryParse(form.Get("interval"), NumberStyles.None, CultureInfo.InvariantCulture, out var hours) && (Intervals.Contains(hours) || hours == stored?.SearchIntervalHours)) interval = hours;
            else wrong["interval"] = "invalid";
        }

        if (type == AcquisitionConnectionType.Newznab)
        {
            readsFeed = form.Get("reads_feed") == "1";
            var parts = form.Get("categories").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 50 || parts.Any(x => !int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n is < 1 or > 999999)) wrong["categories"] = "invalid";
            else categories = [.. parts.Select(x => int.Parse(x, CultureInfo.InvariantCulture))];
            var rows = Media.Select(x => new CheckRow(((int)x).ToString(CultureInfo.InvariantCulture), null)).ToArray();
            if (!CheckList.TryRead(form, "media", rows, out var ticked)) wrong["media"] = "invalid";
            else media = [.. ticked.Select(x => int.Parse(x, CultureInfo.InvariantCulture))];
            queryLimit = Number(form, "query_limit", 1, int.MaxValue, false, wrong);
            grabLimit = Number(form, "grab_limit", 1, int.MaxValue, false, wrong);
        }

        return new SaveAcquisitionConnectionDataV1(name, type, url, key, enabled, priority, categories, null, null, null, username, null, password, media, searchesAutomatically, queryLimit, grabLimit,
            readsFeed: readsFeed, searchesInteractively: searchesInteractively, searchIntervalHours: interval);
    }

    private static int? Number(FormData form, string field, int min, int max, bool required, Dictionary<string, string> wrong)
    {
        var text = form.Get(field).Trim();
        if (text.Length == 0) { if (required) wrong[field] = "required"; return null; }
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) { wrong[field] = "invalid"; return null; }
        if (n < min || n > max) { wrong[field] = "out_of_range"; return null; }
        return n;
    }

    public override void Define(PageBody page)
    {
        page.Title(_isNew ? "sources.new" : "sources.edit").Back(SourcesPage.Path).Layout("narrow stack");
        var item = _item;
        // the result of a test (and any other problem that belongs to no field) is the page's own notice; the typed fields stay as they were typed
        if (Form.Problem is { } problem) page.Add(_tested is { } result ? TestNotice(result) : Notice.Danger(new ProblemText(problem)));
        page.Add(new Muted("sources.kind." + _type.ToString().ToLowerInvariant()));
        if (item is not null) page.Add(SourcesPage.StateOf(item));

        var children = new List<IComponent>();
        children.Add(new FormControl("name", "sources.f.name", Form, ControlKind.Text, 128, item?.Name ?? _suggestedName).Required());
        children.Add(new FormControl("url", "sources.f.url", Form, ControlKind.Text, 500, item?.BaseUrl ?? _suggestedUrl).Required().Raw().Hints("url", "url"));
        if (HasUsername(_type)) children.Add(new FormControl("username", "sources.f.username", Form, ControlKind.Text, 128, item?.Username ?? "").Raw().Hints("off"));
        if (HasKey(_type))
        {
            // never the stored or a typed key: empty means "keep the stored one"
            var keyField = new FormControl("key", KeyLabel(_type), Form, ControlKind.Password, 256).NoEcho().Hints("new-password");
            children.Add(item is { HasApiKey: true } ? keyField.Hint("sources.f.key_stored") : keyField);
        }

        if (_type == AcquisitionConnectionType.OpenSubtitles)
        {
            var passwordField = new FormControl("password", "sources.f.password", Form, ControlKind.Password, 256).NoEcho().Hints("new-password");
            children.Add(item is null ? passwordField : passwordField.Hint("sources.f.password_stored"));
        }

        children.Add(new FormControl("priority", "sources.f.priority", Form, ControlKind.Number, 0, (item?.Priority ?? (_type == AcquisitionConnectionType.Newznab ? 25 : 50)).ToString(CultureInfo.InvariantCulture)).Required().Range("1", "100").Hint("sources.f.priority_hint"));
        children.Add(new FormSwitch("enabled", "sources.f.enabled", Form, item?.IsEnabled ?? true));
        if (_type == AcquisitionConnectionType.Newznab)
        {
            var chosen = item?.MediaTypeIds ?? [];
            children.Add(new CheckList("media", "sources.f.media", Form, [.. Media.Select(x => new CheckRow(((int)x).ToString(CultureInfo.InvariantCulture), "sources.media." + x.ToString().ToLowerInvariant(), chosen.Contains((int)x)))]));
            children.Add(new FormControl("categories", "sources.f.categories", Form, ControlKind.Text, 400, string.Join(", ", item?.Categories ?? [])).Raw().Hint("sources.f.categories_hint"));
            children.Add(new FormSwitch("reads_feed", "sources.f.reads_feed", Form, item?.ReadsFeed ?? true));
        }

        if (IsIndexer(_type))
        {
            children.Add(new FormSwitch("auto", "sources.f.auto", Form, item?.SearchesAutomatically ?? true));
            children.Add(new FormSwitch("interactive", "sources.f.interactive", Form, item?.SearchesInteractively ?? true));
            var current = item?.SearchIntervalHours ?? 168;
            var choices = Intervals.Select(x => new Choice(x.ToString(CultureInfo.InvariantCulture), "sources.interval." + x.ToString(CultureInfo.InvariantCulture))).ToList();
            if (!Intervals.Contains(current)) choices.Add(new Choice(current.ToString(CultureInfo.InvariantCulture), "sources.interval.other", Text: current.ToString(CultureInfo.InvariantCulture) + " h"));
            children.Add(new FormSelect("interval", "sources.f.interval", Form, [.. choices], current.ToString(CultureInfo.InvariantCulture)) { Dropdown = true }.Hint("sources.f.interval_hint"));
        }

        if (_type == AcquisitionConnectionType.Newznab)
        {
            children.Add(new FormControl("query_limit", "sources.f.query_limit", Form, ControlKind.Number, 0, item?.QueryLimit?.ToString(CultureInfo.InvariantCulture) ?? "").Range("1", null).Hint("sources.f.limit_hint"));
            children.Add(new FormControl("grab_limit", "sources.f.grab_limit", Form, ControlKind.Number, 0, item?.GrabLimit?.ToString(CultureInfo.InvariantCulture) ?? "").Range("1", null).Hint("sources.f.limit_hint"));
        }

        var bar = new List<IComponent> { new LinkButton(SourcesPage.Path, "common.cancel", ButtonKind.Quiet), new Button("common.save", ButtonKind.Primary) };
        if (item is not null)
        {
            bar.Insert(0, new Button("sources.test", ButtonKind.Quiet) { Name = "do", Value = "test", NoValidate = true, IconName = Ic.Refresh });
            bar.Insert(0, new LinkButton(SourceDeletePage.Address(item.Id), "sources.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash });
        }

        children.Add(new ActionBar(null, null, [.. bar]));
        page.Add(new Form(_isNew ? New + "?type=" + _type : Address(item!.Id), [.. children]));
    }

    // the backend's answer to the test: reachable (with the server's version and the search modes it names) or the reason; always with the words that it tested the SAVED source
    private static Notice TestNotice(AcquisitionConnectionTestV1 result)
    {
        var line = new Compose((ref Html h) =>
        {
            if (result.IsAvailable)
            {
                h.T("sources.test.ok");
                if (result.ServerVersion is { Length: > 0 } version) h.Text(" · " + version);
                if (result.SearchModes.Length > 0) h.Text(" · " + string.Join(", ", result.SearchModes));
            }
            else
            {
                var key = "sources.test.err." + result.ErrorKey;
                if (result.ErrorKey is not null && h.Texts.Has(key)) h.T(key);
                else { h.T("sources.test.err.unknown"); if (result.ErrorKey is not null) h.Text(" (" + result.ErrorKey + ")"); }
            }
        });
        IComponent[] content = [line, new Muted("sources.test.saved_only")];
        return result.IsAvailable ? Notice.Ok(content) : Notice.Danger(content);
    }
}

/// <summary>The question before a source is deleted (DIALOG-01): searches and subtitles stop using it; release history keeps its rows. The version of the source goes with the post, so a source that changed since the question is not deleted blindly.</summary>
[Page(SourceEditPage.Path + "/delete", DownloadsPage.Permission, MaxBody = 1024), Budget(Trips = 4)]
public sealed class SourceDeletePage(BaseSessionBridge bridge, ReadAcquisitionConnectionV1 read, DeleteAcquisitionConnectionV1 delete) : Page
{
    internal static string Address(long id) => SourceEditPage.Address(id) + "/delete";

    private AcquisitionConnectionDetailsV1? _item;

    public override async ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) { c.Fail(Error.NotFound("source_not_found", "No such source.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _item = await read.ExecuteAsync<AcquisitionConnectionDetailsV1>(new AcquisitionConnectionParametersV1(id), c.Ct); }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("source_not_found", "No such source.")); return; }
        catch (SecurityException) { c.Fail(Error.Forbidden()); return; }
        if (!SourceEditPage.Editable(_item.AcquisitionConnectionTypeId)) c.Fail(Error.NotFound("source_not_found", "No such source."));
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("source_not_found", "No such source."));
        if (!long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            // only a source this page edits is deleted here (the download servers and clients are the Downloads pages')
            var item = await read.ExecuteAsync<AcquisitionConnectionDetailsV1>(new AcquisitionConnectionParametersV1(id), c.Ct);
            if (!SourceEditPage.Editable(item.AcquisitionConnectionTypeId)) return PageResult.Fail(Error.NotFound("source_not_found", "No such source."));
            await delete.ExecuteAsync<UpdateResult>(new DeleteAcquisitionConnectionParametersV1(id, version), default(NoData), c.Ct);
        }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The source could not be deleted.", TextKey: exception.Code is "outdated_version" or "in_use" ? "sources.err." + exception.Code : "sources.err.other"));
        }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("source_not_found", "No such source.")); }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden()); }

        return PageResult.Redirect(SourcesPage.Path, "sources.hint.deleted");
    }

    public override void Define(PageBody page)
    {
        var item = _item!;
        page.Title("sources.delete").AddDialog(new ConfirmDialog("sources.delete_title", [new Muted(new Say("sources.delete_text", ("name", item.Name)))], "sources.delete",
            Address(item.Id), SourceEditPage.Address(item.Id), icon: Ic.Trash, problem: Form.Problem)
        {
            Fields = [new HiddenField("version", item.Version.ToString(CultureInfo.InvariantCulture))],
            TitleValues = [("name", item.Name)],
        });
    }
}
