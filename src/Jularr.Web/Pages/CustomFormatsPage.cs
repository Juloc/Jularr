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
/// The Custom formats tab of Quality profiles (<c>/admin/profiles/formats</c>): each format with its conditions in short and in how many profiles it scores. 25 per page. The data comes from <see cref="ReadCustomFormatsV1"/> and
/// <see cref="ReadAcquisitionProfilesV1"/> as the account the base admin maps to (<see cref="BaseSessionBridge"/>). The editor is <see cref="CustomFormatEditPage"/>, the question before a delete <see cref="CustomFormatDeletePage"/>,
/// the import <see cref="CustomFormatImportPage"/>. How a release is scored does not change.
/// </summary>
[Page(Path, DownloadsPage.Permission), Budget(Trips = 4)]
public sealed class CustomFormatsPage(BaseSessionBridge bridge, ReadCustomFormatsV1 read, ReadAcquisitionProfilesV1 readProfiles) : Page
{
    public const string Path = ProfileViews.Formats;
    internal const string New = Path + "/new";
    internal const string Import = Path + "/import";
    private const int PageSize = 25;

    internal static string Edit(long id) => Path + "/" + id.ToString(CultureInfo.InvariantCulture);

    private IReadOnlyList<CustomFormatDetailsV1> _formats = [];
    private IReadOnlyList<AcquisitionProfileDetailsV1> _profiles = [];
    private int _number;

    public override async ValueTask Load(PageContext c)
    {
        _number = Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        // without the Acquisition module there are no formats
        try
        {
            _formats = (await read.ExecuteAsync<PageResult<CustomFormatDetailsV1>>(new ReadCustomFormatsParametersV1(_number, PageSize), c.Ct)).Items;
            _profiles = [.. await readProfiles.ExecuteAsync<BaseDataList<AcquisitionProfileDetailsV1>>(new ReadAcquisitionProfilesParametersV1(), c.Ct)];
        }
        catch (SecurityException) { _formats = []; }
    }

    public override void Define(PageBody page)
    {
        page.Title("profiles.title");
        page.Action(new LinkButton(Import, "formats.import", ButtonKind.Quiet));
        page.Action(new LinkButton(New, "formats.new", ButtonKind.Primary) { IconName = Ic.Plus });
        page.Add(ProfileViews.Tabs(Path));
        if (_formats.Count == 0) { page.Add(new EmptyState(Ic.List, "formats.empty", "formats.empty_text")); return; }
        var rows = _formats.Select(item => (IComponent)Row(item)).ToArray();
        page.Add(new Card(null, new RowList(rows)) { Flush = true });
        page.Add(new Pager(_formats.Count == PageSize ? Path + "?page=" + (_number + 1).ToString(CultureInfo.InvariantCulture) : null));
    }

    private ListRow Row(CustomFormatDetailsV1 item)
    {
        var used = _profiles.Count(profile => profile.FormatScores.Any(score => score.FormatId == item.Id));
        var line = new Compose((ref Html h) =>
        {
            var first = item.Conditions.Take(2).ToArray();
            for (var i = 0; i < first.Length; i++)
            {
                if (i > 0) h.Text(", ");
                h.T("formats.kind." + first[i].Kind.ToString().ToLowerInvariant());
                if (first[i].Value is { Length: > 0 } value) h.Text(" " + (value.Length > 40 ? value[..40] + "…" : value));
            }

            if (item.Conditions.Count > first.Length) h.Text(" +" + (item.Conditions.Count - first.Length).ToString(CultureInfo.InvariantCulture));
            h.Text(" · ");
            h.T(used == 0 ? "formats.unused" : used == 1 ? "formats.used_one" : "formats.used", ("count", DownloadViews.Number(used)));
        });
        return new ListRow(new Lead(Ic.List, null), new Text(item.Name), line) { Href = Edit(item.Id) };
    }
}

/// <summary>
/// The editor of one custom format, for a new one (<c>/admin/profiles/formats/new</c>) and an existing one (<c>/admin/profiles/formats/{id}</c>): the name, whether it counts when renaming and its conditions, one form and one save (<see cref="SaveCustomFormatV1"/>).
/// A condition is a row of fields named <c>c{n}-...</c>; a row without a kind is no condition, so the form shows the conditions there are and two empty rows to add more (a save shows two more). A failed save shows what was typed again with the error.
/// </summary>
[Page(CustomFormatsPage.Path + "/{id}", DownloadsPage.Permission, MaxBody = 65536), Budget(Trips = 4)]
public sealed class CustomFormatEditPage(BaseSessionBridge bridge, ReadCustomFormatV1 read, SaveCustomFormatV1 save) : Page
{
    private const int MaxConditions = 64;
    private bool _isNew;
    private long _id;
    private CustomFormatDetailsV1? _format;

    private static bool TryKey(string? key, out bool isNew, out long id)
    {
        id = 0;
        isNew = key == "new";
        return isNew || (long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0);
    }

    public override async ValueTask Load(PageContext c)
    {
        if (!TryKey(c.Route("id"), out _isNew, out _id)) { c.Fail(Error.NotFound("format_not_found", "No such format.")); return; }
        if (_isNew) return;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _format = await read.ExecuteAsync<CustomFormatDetailsV1>(new CustomFormatParametersV1(_id), c.Ct); }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("format_not_found", "No such format.")); }
    }

    private static string F(int i, string field) => "c" + i.ToString(CultureInfo.InvariantCulture) + "-" + field;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!TryKey(c.Route("id"), out var isNew, out var id)) return PageResult.Fail(Error.NotFound("format_not_found", "No such format."));
        var wrong = new Dictionary<string, string>();
        var name = form.Get("name").Trim();
        if (name.Length == 0) wrong["name"] = "required"; else if (name.Length > 100) wrong["name"] = "too_long";
        long? version = null;
        if (!isNew)
        {
            if (!long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var v) || v <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
            version = v;
        }

        var conditions = new List<FormatConditionV1>();
        for (var i = 0; i < MaxConditions; i++)
        {
            if (form.Get(F(i, "kind")).Length == 0) continue;
            if (!byte.TryParse(form.Get(F(i, "kind")), NumberStyles.None, CultureInfo.InvariantCulture, out var kind) || !Enum.IsDefined((FormatConditionKind)kind)) { wrong[F(i, "kind")] = "invalid"; continue; }
            var label = form.Get(F(i, "name")).Trim();
            if (label.Length == 0) label = ((FormatConditionKind)kind).ToString(); // the backend wants a name; the kind's name is the default
            if (label.Length > 100) wrong[F(i, "name")] = "too_long";
            var value = form.Get(F(i, "value")).Trim();
            if (value.Length > 500) wrong[F(i, "value")] = "too_long";
            int? resolution = null;
            if (form.Get(F(i, "resolution")).Trim() is { Length: > 0 } r)
            {
                if (int.TryParse(r, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) resolution = n; else wrong[F(i, "resolution")] = "invalid";
            }

            decimal? Limit(string field)
            {
                if (form.Get(F(i, field)).Trim() is not { Length: > 0 } text) return null;
                if (decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d)) return d;
                wrong[F(i, field)] = "invalid";
                return null;
            }

            conditions.Add(new FormatConditionV1(label, (FormatConditionKind)kind, form.Get(F(i, "negate")) == "1", form.Get(F(i, "required")) == "1", value.Length == 0 ? null : value,
                form.Get(F(i, "except")) == "1", resolution, Limit("minimum"), Limit("maximum")));
        }

        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));
        if (conditions.Count == 0) return PageResult.Again(new Error(ErrorKind.Invalid, "out_of_range", "A format needs a condition.", TextKey: "formats.err.no_conditions"));

        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            await save.ExecuteAsync<SavedCustomFormatV1>(new SaveCustomFormatParametersV1(),
                new SaveCustomFormatDataV1(isNew ? null : id, name, form.Get("renaming") == "1", new BaseDataList<FormatConditionV1>(conditions), version), c.Ct);
        }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The format could not be saved.", TextKey: exception.Code is "duplicate_value" or "outdated_version" ? "formats.err." + exception.Code : "formats.err.save"));
        }

        return PageResult.Redirect(CustomFormatsPage.Path, "formats.hint.saved");
    }

    private static Choice[] Kinds { get; } =
        [new("", "formats.kind_none"), .. Enum.GetValues<FormatConditionKind>().Select(kind => new Choice(((byte)kind).ToString(CultureInfo.InvariantCulture), "formats.kind." + kind.ToString().ToLowerInvariant()))];

    public override void Define(PageBody page)
    {
        page.Title("formats.format").Back(CustomFormatsPage.Path).Layout("narrow stack");
        var format = _format;
        var existing = format?.Conditions.ToArray() ?? [];
        var children = new List<IComponent>();
        if (format is not null) children.Add(new HiddenField("version", format.Version.ToString(CultureInfo.InvariantCulture)));
        children.Add(new FormControl("name", "formats.f.name", Form, ControlKind.Text, 100, format?.Name ?? "").Required());
        children.Add(new FormSwitch("renaming", "formats.f.renaming", Form, format?.IncludeWhenRenaming ?? false));
        children.Add(new Muted(new Say("formats.conditions_info")));
        var count = Math.Min(MaxConditions, Math.Max(existing.Length, 1) + 2);
        for (var i = 0; i < count; i++)
        {
            var item = i < existing.Length ? existing[i] : null;
            children.Add(new Card(null,
                new FormSelect(F(i, "kind"), "formats.f.kind", Form, Kinds, item is null ? "" : ((byte)item.Kind).ToString(CultureInfo.InvariantCulture)) { Dropdown = true },
                new FormControl(F(i, "name"), "formats.f.label", Form, ControlKind.Text, 100, item?.Name ?? ""),
                new FormControl(F(i, "value"), "formats.f.value", Form, ControlKind.Text, 500, item?.Value ?? ""),
                new FormControl(F(i, "resolution"), "formats.f.resolution", Form, ControlKind.Number, 0, item?.Resolution?.ToString(CultureInfo.InvariantCulture) ?? ""),
                new FormControl(F(i, "minimum"), "formats.f.minimum", Form, ControlKind.Text, 20, item?.Minimum?.ToString(CultureInfo.InvariantCulture) ?? "").Hints(inputmode: "decimal"),
                new FormControl(F(i, "maximum"), "formats.f.maximum", Form, ControlKind.Text, 20, item?.Maximum?.ToString(CultureInfo.InvariantCulture) ?? "").Hints(inputmode: "decimal"),
                new FormSwitch(F(i, "required"), "formats.f.required", Form, item?.Required ?? false),
                new FormSwitch(F(i, "negate"), "formats.f.negate", Form, item?.Negate ?? false),
                new FormSwitch(F(i, "except"), "formats.f.except", Form, item?.ExceptLanguage ?? false)));
        }

        var bar = new List<IComponent> { new LinkButton(CustomFormatsPage.Path, "common.cancel", ButtonKind.Quiet), new Button("common.save", ButtonKind.Primary) };
        if (format is not null) bar.Insert(0, new LinkButton(CustomFormatDeletePage.Address(format.Id), "formats.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash });
        children.Add(new ActionBar(null, null, [.. bar]));
        page.Add(new Form(_isNew ? CustomFormatsPage.New : CustomFormatsPage.Edit(_id), [.. children]));
    }
}

/// <summary>The question before a format is deleted (DIALOG-01): the profiles that score it lose that score. The post carries the version the question showed; a format changed meanwhile is not deleted.</summary>
[Page(CustomFormatsPage.Path + "/{id}/delete", DownloadsPage.Permission, MaxBody = 1024), Budget(Trips = 4)]
public sealed class CustomFormatDeletePage(BaseSessionBridge bridge, ReadCustomFormatV1 read, DeleteCustomFormatV1 delete) : Page
{
    internal static string Address(long id) => CustomFormatsPage.Edit(id) + "/delete";

    private CustomFormatDetailsV1? _format;

    private static bool TryId(string? text, out long id) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;

    public override async ValueTask Load(PageContext c)
    {
        if (!TryId(c.Route("id"), out var id)) { c.Fail(Error.NotFound("format_not_found", "No such format.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _format = await read.ExecuteAsync<CustomFormatDetailsV1>(new CustomFormatParametersV1(id), c.Ct); }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("format_not_found", "No such format.")); }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!TryId(c.Route("id"), out var id)) return PageResult.Fail(Error.NotFound("format_not_found", "No such format."));
        if (!long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await delete.ExecuteAsync<UpdateResult>(new DeleteCustomFormatParametersV1(id, version), default(NoData), c.Ct); }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The format could not be deleted.", TextKey: "formats.err.outdated_version"));
        }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("format_not_found", "No such format.")); }

        return PageResult.Redirect(CustomFormatsPage.Path, "formats.hint.deleted");
    }

    public override void Define(PageBody page)
    {
        var format = _format!;
        page.Title("formats.delete").AddDialog(new ConfirmDialog("formats.delete_title", [new Muted(new Say("formats.delete_text", ("name", format.Name)))], "formats.delete",
            Address(format.Id), CustomFormatsPage.Edit(format.Id), icon: Ic.Trash, problem: Form.Problem)
        {
            Fields = [new HiddenField("version", format.Version.ToString(CultureInfo.InvariantCulture))],
            TitleValues = [("name", format.Name)],
        });
    }
}

/// <summary>The import of formats (<c>/admin/profiles/formats/import</c>): Sonarr, Radarr or TRaSH JSON pasted as text, read by <see cref="ImportCustomFormatsV1"/>. A failed import shows the text again.</summary>
[Page(CustomFormatsPage.Import, DownloadsPage.Permission, MaxBody = 1048576), Budget(Trips = 3)]
public sealed class CustomFormatImportPage(BaseSessionBridge bridge, ImportCustomFormatsV1 import) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var wrong = new Dictionary<string, string>();
        var json = form.Get("json").Trim();
        if (json.Length == 0) wrong["json"] = "required";
        var source = form.Get("source") switch { "2" => TakeoverSourceType.Sonarr, "3" => TakeoverSourceType.Radarr, _ => (TakeoverSourceType?)null };
        if (source is null) wrong["source"] = "invalid";
        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await import.ExecuteAsync<BaseDataList<SavedCustomFormatV1>>(new SaveCustomFormatParametersV1(), new ImportCustomFormatsDataV1(source!.Value, json), c.Ct); }
        catch (DataValidationException) { return PageResult.Again(new Error(ErrorKind.Invalid, "invalid", "The import could not be read.", TextKey: "formats.err.import")); }
        return PageResult.Redirect(CustomFormatsPage.Path, "formats.hint.imported");
    }

    public override void Define(PageBody page)
    {
        page.Title("formats.import").Back(CustomFormatsPage.Path).Layout("narrow stack");
        page.Add(new Form(CustomFormatsPage.Import,
            new Muted(new Say("formats.import_info")),
            new FormSegmented("source", "formats.f.source", Form, [new Choice("3", "formats.source.radarr"), new Choice("2", "formats.source.sonarr")], "3"),
            new FormControl("json", "formats.f.json", Form, ControlKind.Multiline, 1000000, "").Required(),
            new ActionBar(null, null, new LinkButton(CustomFormatsPage.Path, "common.cancel", ButtonKind.Quiet), new Button("formats.import", ButtonKind.Primary))));
    }
}
