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
/// Quality profiles, tab "Release profiles": words a release must or must not carry, for one media type or all, with the tags a title must carry for the profile to apply. The list shows each profile with its words (short) and tags;
/// the form is <see cref="ReleaseProfileEditPage"/>, the question before a delete <see cref="ReleaseProfileDeletePage"/>. The data comes from the backend's services as the mapped account. Nothing here changes how releases are scored.
/// </summary>
[Page(Path, DownloadsPage.Permission), Budget(Trips = 4)]
public sealed class ReleaseProfilesPage(BaseSessionBridge bridge, ReadReleaseProfilesV1 read, ReadAcquisitionTagsV1 readTags) : Page
{
    public const string Path = "/admin/profiles/releases";
    internal const string New = Path + "/new";
    private const int PageSize = 25;

    internal static string Edit(long id) => Path + "/" + id.ToString(CultureInfo.InvariantCulture);

    private IReadOnlyList<ReleaseProfileDetailsV1> _items = [];
    private IReadOnlyDictionary<long, string> _tags = new Dictionary<long, string>();
    private int _number = 1;

    public override async ValueTask Load(PageContext c)
    {
        _number = Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            _items = (await read.ExecuteAsync<PageResult<ReleaseProfileDetailsV1>>(new ReadAcquisitionPolicyParametersV1(null, _number, PageSize), c.Ct)).Items;
            _tags = await TagNames(readTags, c.Ct);
        }
        catch (SecurityException) { /* the Acquisition module or the right is off: the empty state says so */ }
    }

    // every tag by its id (a hundred are far more than a home setup has)
    internal static async Task<IReadOnlyDictionary<long, string>> TagNames(ReadAcquisitionTagsV1 readTags, CancellationToken ct) =>
        (await readTags.ExecuteAsync<PageResult<AcquisitionTagDetailsV1>>(new ReadAcquisitionTagsParametersV1(1, 100), ct)).Items.ToDictionary(x => x.Id, x => x.Label);

    public override void Define(PageBody page)
    {
        page.Title("profiles.title");
        page.Action(new LinkButton(New, "relprof.new", ButtonKind.Primary) { IconName = Ic.Plus });
        page.Add(ProfileViews.Tabs(Path));
        if (_items.Count == 0 && _number == 1)
        {
            page.Add(new EmptyState(Ic.Shield, "relprof.empty", "relprof.empty_text", New, "relprof.new"));
            return;
        }

        page.Add(new Card(null, new RowList([.. _items.Select(item => (IComponent)Row(item))])) { Flush = true });
        page.Add(new Pager(_items.Count == PageSize ? Path + "?page=" + (_number + 1).ToString(CultureInfo.InvariantCulture) : null));
    }

    private ListRow Row(ReleaseProfileDetailsV1 item)
    {
        var line = new Compose((ref Html h) =>
        {
            if (item.MediaTypeId is { } type) h.T("rules.media." + type.ToString().ToLowerInvariant()); else h.T("relprof.all_types");
            if (item.Required.Length > 0) { h.Text(" · "); h.T("relprof.required_short", ("words", Short(item.Required))); }
            if (item.Ignored.Length > 0) { h.Text(" · "); h.T("relprof.ignored_short", ("words", Short(item.Ignored))); }
            var tags = item.TagIds.Select(id => _tags.TryGetValue(id, out var label) ? label : null).OfType<string>().ToArray();
            if (tags.Length > 0) { h.Text(" · "); h.T("relprof.tags_short", ("tags", string.Join(", ", tags))); }
        });
        var end = item.IsEnabled ? Array.Empty<IComponent>() : [new StateChip("relprof.off", "warn")];
        return new ListRow(new Lead(Ic.Shield, item.IsEnabled ? "accent" : null), new Text(item.Name), line, end) { Href = Edit(item.Id) };
    }

    // the first three words, then how many more
    internal static string Short(string[] words) => words.Length <= 3 ? string.Join(", ", words) : string.Join(", ", words.Take(3)) + " +" + (words.Length - 3).ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// The release profile form, for a new profile (<c>/admin/profiles/releases/new</c>) and an existing one (<c>/admin/profiles/releases/{id}</c>): one form, one save. The words are one per line (a line between slashes is a pattern). A failed save shows what was typed again.
/// </summary>
[Page(ReleaseProfilesPage.Path + "/{id}", DownloadsPage.Permission, MaxBody = 16384), Budget(Trips = 5)]
public sealed class ReleaseProfileEditPage(BaseSessionBridge bridge, ReadReleaseProfileV1 read, ReadAcquisitionTagsV1 readTags, ReadAcquisitionConnectionsV1 readConnections, SaveReleaseProfileV1 save) : Page
{
    private static readonly MediaType[] Types = [MediaType.Movie, MediaType.Series, MediaType.Book, MediaType.Music, MediaType.Game];
    private bool _isNew;
    private long _id;
    private ReleaseProfileDetailsV1? _item;
    private IReadOnlyList<AcquisitionTagDetailsV1> _tags = [];
    private IReadOnlyList<AcquisitionConnectionDetailsV1> _indexers = [];

    // "new" or a positive id
    private static bool TryKey(string? key, out bool isNew, out long id)
    {
        id = 0;
        isNew = key == "new";
        return isNew || (long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0);
    }

    public override async ValueTask Load(PageContext c)
    {
        if (!TryKey(c.Route("id"), out _isNew, out _id)) { c.Fail(Error.NotFound("release_profile_not_found", "No such release profile.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            if (!_isNew) _item = await read.ExecuteAsync<ReleaseProfileDetailsV1>(new ReleaseProfileParametersV1(_id), c.Ct);
            _tags = (await readTags.ExecuteAsync<PageResult<AcquisitionTagDetailsV1>>(new ReadAcquisitionTagsParametersV1(1, 100), c.Ct)).Items;
            _indexers = (await readConnections.ExecuteAsync<PageResult<AcquisitionConnectionDetailsV1>>(new ReadAcquisitionConnectionsParametersV1(1, 100, AcquisitionConnectionRole.Search), c.Ct)).Items;
        }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("release_profile_not_found", "No such release profile.")); }
    }

    private static string[] Words(string text) => text.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    // The same codes the quality profile editor knows, else the general words.
    internal static string ErrorKey(string code) => code is "required" or "invalid_type" or "outdated_version" or "unknown_reference" or "duplicate_value" or "in_use" ? "relprof.err." + code : "relprof.err.other";

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!TryKey(c.Route("id"), out var isNew, out var id)) return PageResult.Fail(Error.NotFound("release_profile_not_found", "No such release profile."));
        var wrong = new Dictionary<string, string>();
        var name = form.Get("name").Trim();
        if (name.Length == 0) wrong["name"] = "required"; else if (name.Length > 100) wrong["name"] = "too_long";
        MediaType? type = null;
        if (form.Get("type") is { Length: > 0 } typeText)
        {
            if (byte.TryParse(typeText, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && Types.Contains((MediaType)number)) type = (MediaType)number; else wrong["type"] = "invalid";
        }

        var required = Words(form.Get("required"));
        var ignored = Words(form.Get("ignored"));
        if (required.Length + ignored.Length == 0) wrong["required"] = "required";
        if (required.Length > 100 || required.Any(x => x.Length > 500)) wrong["required"] = "too_long";
        if (ignored.Length > 100 || ignored.Any(x => x.Length > 500)) wrong["ignored"] = "too_long";
        long? indexer = null;
        if (form.Get("indexer") is { Length: > 0 } indexerText)
        {
            if (long.TryParse(indexerText, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0) indexer = value; else wrong["indexer"] = "invalid";
        }

        var tags = new List<long>();
        foreach (var text in form.GetAll("tags").Distinct().Take(100))
        {
            if (long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var tag) && tag > 0) tags.Add(tag); else wrong["tags"] = "invalid";
        }

        long? version = null;
        if (!isNew)
        {
            if (!long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var v) || v <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
            version = v;
        }

        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));

        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            await save.ExecuteAsync<SavedAcquisitionPolicyV1>(new SaveAcquisitionPolicyParametersV1(),
                new SaveReleaseProfileDataV1(isNew ? null : id, type, name, form.Get("enabled") == "1", required, ignored, indexer, [.. tags], version), c.Ct);
        }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The release profile could not be saved.", TextKey: ErrorKey(exception.Code)));
        }

        return PageResult.Redirect(ReleaseProfilesPage.Path, "relprof.hint.saved");
    }

    public override void Define(PageBody page)
    {
        page.Title("relprof.profile").Back(ReleaseProfilesPage.Path).Layout("narrow stack");
        var item = _item;
        var typeChoices = new[] { new Choice("", "relprof.all_types") }.Concat(Types.Select(t => new Choice(((byte)t).ToString(CultureInfo.InvariantCulture), "rules.media." + t.ToString().ToLowerInvariant()))).ToArray();
        var indexerChoices = new[] { new Choice("", "relprof.any_indexer") }.Concat(_indexers.Select(x => new Choice(x.Id.ToString(CultureInfo.InvariantCulture), "", Text: x.Name))).ToArray();
        var tagRows = _tags.Select(t => new CheckRow(t.Id.ToString(CultureInfo.InvariantCulture), null, item?.TagIds.Contains(t.Id) ?? false, t.Label)).ToArray();
        var children = new List<IComponent>();
        if (item is not null) children.Add(new HiddenField("version", item.Version.ToString(CultureInfo.InvariantCulture)));
        children.Add(new FormControl("name", "relprof.f.name", Form, ControlKind.Text, 100, item?.Name ?? "").Required());
        children.Add(new FormSwitch("enabled", "relprof.f.enabled", Form, item?.IsEnabled ?? true));
        children.Add(new FormSelect("type", "relprof.f.type", Form, typeChoices, item?.MediaTypeId is { } t0 ? ((byte)t0).ToString(CultureInfo.InvariantCulture) : "") { Dropdown = true });
        children.Add(new FormControl("required", "relprof.f.required", Form, ControlKind.Multiline, 4000, string.Join("\n", item?.Required ?? [])).Hint("relprof.f.words_hint"));
        children.Add(new FormControl("ignored", "relprof.f.ignored", Form, ControlKind.Multiline, 4000, string.Join("\n", item?.Ignored ?? [])).Hint("relprof.f.words_hint"));
        children.Add(new FormSelect("indexer", "relprof.f.indexer", Form, indexerChoices, item?.AcquisitionConnectionId is { } i0 ? i0.ToString(CultureInfo.InvariantCulture) : "") { Dropdown = true });
        if (tagRows.Length > 0) children.Add(new CheckList("tags", "relprof.f.tags", Form, tagRows));
        var bar = new List<IComponent> { new LinkButton(ReleaseProfilesPage.Path, "common.cancel", ButtonKind.Quiet), new Button("common.save", ButtonKind.Primary) };
        if (item is not null) bar.Insert(0, new LinkButton(ReleaseProfileDeletePage.Address(item.Id), "relprof.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash });
        children.Add(new ActionBar(null, null, [.. bar]));
        page.Add(new Form(_isNew ? ReleaseProfilesPage.New : ReleaseProfilesPage.Edit(_id), [.. children]));
    }
}

/// <summary>The question before a release profile is deleted (DIALOG-01). A title no longer meets the profile's words afterwards; nothing else depends on it.</summary>
[Page(ReleaseProfilesPage.Path + "/{id}/delete", DownloadsPage.Permission, MaxBody = 1024), Budget(Trips = 6)]
public sealed class ReleaseProfileDeletePage(BaseSessionBridge bridge, ReadReleaseProfileV1 read, DeleteReleaseProfileV1 delete) : Page
{
    internal static string Address(long id) => ReleaseProfilesPage.Edit(id) + "/delete";

    private ReleaseProfileDetailsV1? _item;

    public override async ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) { c.Fail(Error.NotFound("release_profile_not_found", "No such release profile.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _item = await read.ExecuteAsync<ReleaseProfileDetailsV1>(new ReleaseProfileParametersV1(id), c.Ct); }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("release_profile_not_found", "No such release profile.")); }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("release_profile_not_found", "No such release profile."));
        if (!long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await delete.ExecuteAsync<UpdateResult>(new DeleteReleaseProfileParametersV1(id, version), default(NoData), c.Ct); }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The release profile could not be deleted.", TextKey: ReleaseProfileEditPage.ErrorKey(exception.Code)));
        }

        return PageResult.Redirect(ReleaseProfilesPage.Path, "relprof.hint.deleted");
    }

    public override void Define(PageBody page)
    {
        var item = _item!;
        page.Title("relprof.delete").AddDialog(new ConfirmDialog("relprof.delete_title", [new Muted(new Say("relprof.delete_text", ("name", item.Name)))], "relprof.delete",
            Address(item.Id), ReleaseProfilesPage.Edit(item.Id), icon: Ic.Trash, problem: Form.Problem)
        {
            Fields = [new HiddenField("version", item.Version.ToString(CultureInfo.InvariantCulture))],
            TitleValues = [("name", item.Name)],
        });
    }
}
