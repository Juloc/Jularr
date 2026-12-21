using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// Quality profiles, tab "Tags": the tags a person named (a title carries them, a release profile applies to the titles that carry its tags), each with how many release profiles use it. The tags Jularr keeps itself are listed below and cannot be changed.
/// The form is <see cref="TagEditPage"/>, the question before a delete <see cref="TagDeletePage"/>.
/// </summary>
[Page(Path, DownloadsPage.Permission), Budget(Trips = 5)]
public sealed class TagsPage(BaseSessionBridge bridge, ReadAcquisitionTagsV1 readTags, ReadReleaseProfilesV1 readProfiles) : Page
{
    public const string Path = "/admin/profiles/tags";
    internal const string New = Path + "/new";
    private const int PageSize = 25;

    internal static string Edit(long id) => Path + "/" + id.ToString(CultureInfo.InvariantCulture);

    private IReadOnlyList<AcquisitionTagDetailsV1> _tags = [], _auto = [];
    private IReadOnlyList<ReleaseProfileDetailsV1> _profiles = [];
    private int _number = 1;

    public override async ValueTask Load(PageContext c)
    {
        _number = Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            _tags = (await readTags.ExecuteAsync<PageResult<AcquisitionTagDetailsV1>>(new ReadAcquisitionTagsParametersV1(_number, PageSize, automatic: false), c.Ct)).Items;
            _auto = _number > 1 ? [] : (await readTags.ExecuteAsync<PageResult<AcquisitionTagDetailsV1>>(new ReadAcquisitionTagsParametersV1(1, 100, automatic: true), c.Ct)).Items;
            _profiles = await UsedBy(readProfiles, c.Ct);
        }
        catch (SecurityException) { /* the Acquisition module or the right is off: the empty state says so */ }
    }

    internal static async Task<IReadOnlyList<ReleaseProfileDetailsV1>> UsedBy(ReadReleaseProfilesV1 readProfiles, CancellationToken ct) =>
        (await readProfiles.ExecuteAsync<PageResult<ReleaseProfileDetailsV1>>(new ReadAcquisitionPolicyParametersV1(null, 1, 100), ct)).Items;

    public override void Define(PageBody page)
    {
        page.Title("profiles.title");
        page.Action(new LinkButton(New, "tags.new", ButtonKind.Primary) { IconName = Ic.Plus });
        page.Add(ProfileViews.Tabs(Path));
        if (_tags.Count == 0 && _auto.Count == 0 && _number == 1)
        {
            page.Add(new EmptyState(Ic.Bookmark, "tags.empty", "tags.empty_text", New, "tags.new"));
            return;
        }

        if (_tags.Count > 0 || _number > 1)
        {
            page.Add(new Card(null, new RowList([.. _tags.Select(tag => (IComponent)Row(tag))])) { Flush = true });
            page.Add(new Pager(_tags.Count == PageSize ? Path + "?page=" + (_number + 1).ToString(CultureInfo.InvariantCulture) : null));
        }

        if (_auto.Count > 0)
        {
            page.Add(new Muted("tags.auto_text"));
            page.Add(new Card(null, new RowList([.. _auto.Select(tag => (IComponent)new ListRow(new Lead(Ic.Bookmark), new Text(tag.Label), null, []))])) { Flush = true });
        }
    }

    private ListRow Row(AcquisitionTagDetailsV1 tag)
    {
        var count = _profiles.Count(x => x.TagIds.Contains(tag.Id));
        var line = new Compose((ref Html h) => h.T(count == 1 ? "tags.used_one" : "tags.used", ("count", DownloadViews.Number(count))));
        return new ListRow(new Lead(Ic.Bookmark, "accent"), new Text(tag.Label), line, []) { Href = Edit(tag.Id) };
    }
}

/// <summary>The tag form, for a new tag (<c>/admin/profiles/tags/new</c>) and an existing one (<c>/admin/profiles/tags/{id}</c>): the name. A name is lower-case letters, digits, space, dash and underscore (the backend's rule). A failed save shows what was typed.</summary>
[Page(TagsPage.Path + "/{id}", DownloadsPage.Permission, MaxBody = 2048), Budget(Trips = 8)]
public sealed class TagEditPage(BaseSessionBridge bridge, ReadAcquisitionTagV1 read, SaveAcquisitionTagV1 save) : Page
{
    private bool _isNew;
    private long _id;
    private AcquisitionTagDetailsV1? _tag;

    private static bool TryKey(string? key, out bool isNew, out long id)
    {
        id = 0;
        isNew = key == "new";
        return isNew || (long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0);
    }

    internal static string ErrorKey(string code) => code is "invalid_type" or "outdated_version" or "in_use" or "duplicate_value" ? "tags.err." + code : "tags.err.other";

    public override async ValueTask Load(PageContext c)
    {
        if (!TryKey(c.Route("id"), out _isNew, out _id)) { c.Fail(Error.NotFound("tag_not_found", "No such tag.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        if (_isNew) return;
        try { _tag = await read.ExecuteAsync<AcquisitionTagDetailsV1>(new AcquisitionTagParametersV1(_id), c.Ct); }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("tag_not_found", "No such tag.")); return; }
        // a tag Jularr keeps itself is not edited
        if (_tag.AutoKey is not null) c.Fail(Error.NotFound("tag_not_found", "No such tag."));
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!TryKey(c.Route("id"), out var isNew, out var id)) return PageResult.Fail(Error.NotFound("tag_not_found", "No such tag."));
        var label = form.Get("label").Trim();
        var wrong = new Dictionary<string, string>();
        if (label.Length == 0) wrong["label"] = "required"; else if (label.Length > 50) wrong["label"] = "too_long";
        long? version = null;
        if (!isNew)
        {
            if (!long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var v) || v <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
            version = v;
        }

        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await save.ExecuteAsync<SavedAcquisitionPolicyV1>(new SaveAcquisitionPolicyParametersV1(), new SaveAcquisitionTagDataV1(isNew ? null : id, label, version), c.Ct); }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The tag could not be saved.", TextKey: ErrorKey(exception.Code)));
        }

        return PageResult.Redirect(TagsPage.Path, "tags.hint.saved");
    }

    public override void Define(PageBody page)
    {
        page.Title("tags.tag").Back(TagsPage.Path).Layout("narrow stack");
        var children = new List<IComponent>();
        if (_tag is not null) children.Add(new HiddenField("version", _tag.Version.ToString(CultureInfo.InvariantCulture)));
        children.Add(new FormControl("label", "tags.f.label", Form, ControlKind.Text, 50, _tag?.Label ?? "").Required().Hint("tags.f.label_hint"));
        var bar = new List<IComponent> { new LinkButton(TagsPage.Path, "common.cancel", ButtonKind.Quiet), new Button("common.save", ButtonKind.Primary) };
        if (_tag is not null) bar.Insert(0, new LinkButton(TagDeletePage.Address(_tag.Id), "tags.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash });
        children.Add(new ActionBar(null, null, [.. bar]));
        page.Add(new Form(_isNew ? TagsPage.New : TagsPage.Edit(_id), [.. children]));
    }
}

/// <summary>The question before a tag is deleted (DIALOG-01). It says how many release profiles ask for the tag; the backend refuses while one does or while a title carries it, and the page then says so.</summary>
[Page(TagsPage.Path + "/{id}/delete", DownloadsPage.Permission, MaxBody = 1024), Budget(Trips = 8)]
public sealed class TagDeletePage(BaseSessionBridge bridge, ReadAcquisitionTagV1 read, ReadReleaseProfilesV1 readProfiles, DeleteAcquisitionTagV1 delete) : Page
{
    internal static string Address(long id) => TagsPage.Edit(id) + "/delete";

    private AcquisitionTagDetailsV1? _tag;
    private int _used;

    public override async ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) { c.Fail(Error.NotFound("tag_not_found", "No such tag.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _tag = await read.ExecuteAsync<AcquisitionTagDetailsV1>(new AcquisitionTagParametersV1(id), c.Ct); }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("tag_not_found", "No such tag.")); return; }
        _used = (await TagsPage.UsedBy(readProfiles, c.Ct)).Count(x => x.TagIds.Contains(id));
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("tag_not_found", "No such tag."));
        if (!long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await delete.ExecuteAsync<UpdateResult>(new DeleteAcquisitionTagParametersV1(id, version), default(NoData), c.Ct); }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The tag could not be deleted.", TextKey: TagEditPage.ErrorKey(exception.Code)));
        }

        return PageResult.Redirect(TagsPage.Path, "tags.hint.deleted");
    }

    public override void Define(PageBody page)
    {
        var tag = _tag!;
        var text = _used > 0 ? new Say("tags.delete_used", ("name", tag.Label), ("count", DownloadViews.Number(_used))) : new Say("tags.delete_text", ("name", tag.Label));
        page.Title("tags.delete").AddDialog(new ConfirmDialog("tags.delete_title", [new Muted(text)], "tags.delete", Address(tag.Id), TagsPage.Edit(tag.Id), icon: Ic.Trash, problem: Form.Problem)
        {
            Fields = [new HiddenField("version", tag.Version.ToString(CultureInfo.InvariantCulture))],
            TitleValues = [("name", tag.Label)],
        });
    }
}
