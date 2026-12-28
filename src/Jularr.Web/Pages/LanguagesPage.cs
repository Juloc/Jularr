using System.Globalization;
using System.Text.RegularExpressions;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Localization.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Service.Admin.Localization.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// Languages: the interface languages as one slim list (name, code, a switch, how much of the texts is translated, direction) with ONE save for the page; "Texts" on a row opens the text catalog of that language
/// (<see cref="LanguageTextsPage"/>). "Add language" is a dialog page (<see cref="LanguageNewPage"/>). Only the languages that were changed are written (the backend checks the version of each: a language changed elsewhere meanwhile is refused).
/// The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
// three trips: the mapped account, the languages, the progress
[Page(Path, DownloadsPage.Permission, MaxBody = 16384), Budget(Trips = 3)]
public sealed class LanguagesPage(BaseSessionBridge bridge, ReadUiLocalesV1 read, ReadUiLocaleProgressV1 readProgress, UpdateUiLocaleV1 update) : Page
{
    public const string Path = SystemViews.Languages;
    internal const string New = Path + "/new";
    private const string FormId = "languages-form";

    // a locale code: two or three letters, then a region or script (en, de, pt-BR, zh-Hant)
    internal static readonly Regex CodeShape = new("^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})?$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static string Texts(string code) => Path + "/" + code + "/texts";

    private IReadOnlyList<UiLocaleDetailsV1> _locales = [];
    private Dictionary<long, UiLocaleProgressV1> _progress = [];

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _locales = (await read.ExecuteAsync<PageResult<UiLocaleDetailsV1>>(new ReadUiLocalesParametersV1(1, Jularr.Backend.Data.PageRequest.MaximumPageSize), c.Ct)).Items;
        _progress = (await readProgress.ExecuteAsync<BaseDataList<UiLocaleProgressV1>>(new ReadUiLocaleProgressParametersV1(), c.Ct)).ToDictionary(x => x.UiLocaleId);
    }

    // What the form posts, checked here; the backend checks again. A language whose fields were not sent stays as it is.
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var locales = (await read.ExecuteAsync<PageResult<UiLocaleDetailsV1>>(new ReadUiLocalesParametersV1(1, Jularr.Backend.Data.PageRequest.MaximumPageSize), c.Ct)).Items;
        var wrong = new Dictionary<string, string>();
        var changes = new List<(UiLocaleDetailsV1 Locale, UpdateUiLocaleDataV1 Data)>();
        foreach (var locale in locales)
        {
            var id = locale.Id.ToString(CultureInfo.InvariantCulture);
            if (form.Get("v_" + id).Length == 0) continue;
            if (!long.TryParse(form.Get("v_" + id), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
            var name = form.Get("name_" + id).Trim();
            if (name.Length == 0) wrong["name_" + id] = "required"; else if (name.Length > 60) wrong["name_" + id] = "too_long";
            if (form.Get("rtl_" + id) is not ("0" or "1")) wrong["rtl_" + id] = "invalid";
            var on = form.Get("on_" + id) == "1";
            var rtl = form.Get("rtl_" + id) == "1";
            if (name != locale.Name || on != locale.IsEnabled || rtl != locale.IsRightToLeft) changes.Add((locale, new UpdateUiLocaleDataV1(name, on, rtl, version)));
        }

        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));
        try
        {
            foreach (var (locale, data) in changes) await update.ExecuteAsync<UpdateResult>(new UpdateUiLocaleParametersV1(locale.Id), data, c.Ct);
        }
        catch (DataValidationException exception)
        {
            // English cannot be switched off, or a language changed since the page was shown
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The languages could not be saved.", TextKey: "languages.err." + exception.Code));
        }

        return PageResult.Redirect(Path, "languages.admin_saved");
    }

    public override void Define(PageBody page)
    {
        page.Title("languages.admin_title");
        page.Add(SystemViews.LanguageTabs(Path));
        page.Action(new LinkButton(New, "languages.add", ButtonKind.Neutral) { IconName = Ic.Plus });
        if (_locales.Count == 0) { page.Add(new EmptyState(Ic.Globe, "languages.empty", "languages.empty_text")); return; }
        page.Action(new Button("common.save", ButtonKind.Primary) { FormId = FormId, IconName = Ic.Check });
        var form = Form;
        Column<UiLocaleDetailsV1>[] columns =
        [
            new("languages.col.name", (ref Html h, UiLocaleDetailsV1 r) => new FormControl("name_" + Id(r), "languages.col.name", form, ControlKind.Text, 60, r.Name).LabelHidden().Required().Write(ref h)),
            new("languages.col.code", (ref Html h, UiLocaleDetailsV1 r) => { h.Open(Tag.Span); h.Text(r.Locale); h.Close(Tag.Span); }) { Width = ColumnWidth.Narrow },
            new("languages.col.on", (ref Html h, UiLocaleDetailsV1 r) =>
            {
                new HiddenField("v_" + Id(r), r.CatalogVersion.ToString(CultureInfo.InvariantCulture)).Write(ref h);
                new FormSwitch("on_" + Id(r), "languages.on", form, r.IsEnabled).Write(ref h);
            }) { Width = ColumnWidth.Narrow },
            new("languages.col.done", (ref Html h, UiLocaleDetailsV1 r) =>
            {
                var percent = Percent(r.Id);
                h.Num(percent); h.Text(" %");
            }) { End = true, Width = ColumnWidth.Narrow, PhoneText = r => Percent(r.Id).ToString(CultureInfo.InvariantCulture) + " %" },
            new("languages.col.direction", (ref Html h, UiLocaleDetailsV1 r) =>
                new FormSelect("rtl_" + Id(r), "languages.col.direction", form, [new Choice("0", "languages.ltr"), new Choice("1", "languages.rtl")], r.IsRightToLeft ? "1" : "0") { Dropdown = true, LabelInside = true }.Write(ref h)) { Width = ColumnWidth.Medium },
            new("languages.col.texts", (ref Html h, UiLocaleDetailsV1 r) =>
            {
                h.Open(Tag.A); h.Set(Attr.Href, Texts(r.Locale)); h.T("languages.texts"); h.Close(Tag.A);
            }) { Width = ColumnWidth.Narrow },
        ];
        page.Add(new Form(Path, new Table<UiLocaleDetailsV1>(_locales, columns, "languages.empty") { LabelKey = "languages.admin_title" }) { Id = FormId });
    }

    private static string Id(UiLocaleDetailsV1 r) => r.Id.ToString(CultureInfo.InvariantCulture);

    // whole percent, rounded down so 99.9 does not read as done
    private int Percent(long localeId) => _progress.TryGetValue(localeId, out var p) && p.Total > 0 ? (int)(p.Translated * 100 / p.Total) : 0;
}

/// <summary>
/// Add a language (<c>/admin/languages/new</c>), a form dialog: its code (a locale such as <c>pt-BR</c>), its name and its direction. A code that is not a locale, or is taken, is refused and the form shows what was typed. The language starts switched off
/// (the backend's default) and empty: its texts are translated in the text catalog.
/// </summary>
[Page(LanguagesPage.New, DownloadsPage.Permission, MaxBody = 4096), Budget(Trips = 2)]
public sealed class LanguageNewPage(BaseSessionBridge bridge, CreateUiLocaleV1 create) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var wrong = new Dictionary<string, string>();
        var code = form.Get("code").Trim();
        if (code.Length == 0) wrong["code"] = "required"; else if (!LanguagesPage.CodeShape.IsMatch(code)) wrong["code"] = "invalid";
        var name = form.Get("name").Trim();
        if (name.Length == 0) wrong["name"] = "required"; else if (name.Length > 60) wrong["name"] = "too_long";
        if (form.Get("rtl") is not ("0" or "1")) wrong["rtl"] = "invalid";
        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));

        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await create.ExecuteAsync<CreateUiLocaleResultV1>(new CreateUiLocaleParametersV1(), new CreateUiLocaleDataV1(code, name, form.Get("rtl") == "1"), c.Ct); }
        catch (DataValidationException exception)
        {
            // a code that is no locale (invalid_locale) or already there (duplicate_value)
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The language could not be added.", TextKey: "languages.err." + exception.Code));
        }

        return PageResult.Redirect(LanguagesPage.Path, "languages.hint.added");
    }

    public override void Define(PageBody page)
    {
        var form = Form;
        page.Title("languages.add").AddDialog(new FormDialog<object>("languages.add", LanguagesPage.New, LanguagesPage.Path, new object(), _ =>
        [
            new FormControl("code", "languages.f.code", form, ControlKind.Text, 16, "").Required().Raw().Hint("languages.f.code_hint"),
            new FormControl("name", "languages.f.name", form, ControlKind.Text, 60, "").Required(),
            new FormSelect("rtl", "languages.col.direction", form, [new Choice("0", "languages.ltr"), new Choice("1", "languages.rtl")], "0") { Dropdown = true },
        ]) { SubmitKey = "languages.add", SubmitIcon = Ic.Plus });
    }
}
