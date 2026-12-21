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

/// <summary>What the two text pages share: the language and the key of an address, checked strictly (an unknown or malformed one is a 404), and the one lookup of a language by its code.</summary>
internal static class LanguageTexts
{
    private const int Max = 100;

    // a key of the catalog: letters, digits, dots, dashes and underscores (the backend keeps keys up to 200)
    private static readonly Regex KeyShape = new("^[A-Za-z0-9][A-Za-z0-9._-]{0,199}$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static bool IsKey(string? key) => key is not null && KeyShape.IsMatch(key);

    // the language of the address, or null for a code that is malformed or not in the list (the list is read in the caller's scope)
    internal static async Task<UiLocaleDetailsV1?> FindAsync(ReadUiLocalesV1 read, string? code, CancellationToken ct)
    {
        if (code is null || !LanguagesPage.CodeShape.IsMatch(code)) return null;
        var locales = (await read.ExecuteAsync<PageResult<UiLocaleDetailsV1>>(new ReadUiLocalesParametersV1(1, Max), ct)).Items;
        return locales.FirstOrDefault(x => string.Equals(x.Locale, code, StringComparison.OrdinalIgnoreCase));
    }

    internal static Error NotFound() => Error.NotFound("text_not_found", "No such language or text.");
}

/// <summary>
/// The text catalog of one language (<c>/admin/languages/{code}/texts</c>), opened from <see cref="LanguagesPage"/>: a table of key and text, 25 to a page, with a search (key, English text or translation) and the chips "All" and "Missing only" in the address
/// (<c>?q=&amp;filter=missing&amp;page=</c>). A row opens <see cref="LanguageTextPage"/>. No developer columns (no key version, no status). An unknown or malformed code is a 404.
/// The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
// four trips: the mapped account, the languages, the texts, the progress (the counts of the chips)
[Page(Path, DownloadsPage.Permission), Budget(Trips = 4)]
public sealed class LanguageTextsPage(BaseSessionBridge bridge, ReadUiLocalesV1 readLocales, ReadUiMessagesV1 read, ReadUiLocaleProgressV1 readProgress) : Page
{
    public const string Path = LanguagesPage.Path + "/{code}/texts";
    internal const int PageSize = 25;
    private const int LastPage = 4000;       // the backend reads no further than 100 000 rows in

    internal static string Address(string code, string? query = null, bool missing = false, int page = 1)
    {
        var address = LanguagesPage.Texts(code);
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(query)) parts.Add("q=" + Uri.EscapeDataString(query));
        if (missing) parts.Add("filter=missing");
        if (page > 1) parts.Add("page=" + page.ToString(CultureInfo.InvariantCulture));
        return parts.Count == 0 ? address : address + "?" + string.Join('&', parts);
    }

    private UiLocaleDetailsV1? _locale;
    private IReadOnlyList<UiMessageDetailsV1> _items = [];
    private UiLocaleProgressV1? _progress;
    private string _query = "";
    private bool _missing;
    private int _number = 1;

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _locale = await LanguageTexts.FindAsync(readLocales, c.Route("code"), c.Ct);
        if (_locale is null) { c.Fail(LanguageTexts.NotFound()); return; }
        _query = (c.Query("q") ?? "").Trim();
        if (_query.Length > 100) _query = _query[..100];
        _missing = c.Query("filter") == "missing";
        _number = Math.Clamp(c.QueryInt("page") ?? 1, 1, LastPage);
        _items = (await read.ExecuteAsync<PageResult<UiMessageDetailsV1>>(new ReadUiMessagesParametersV1(_locale.Id, _number, PageSize, _query, _missing), c.Ct)).Items;
        _progress = (await readProgress.ExecuteAsync<BaseDataList<UiLocaleProgressV1>>(new ReadUiLocaleProgressParametersV1(), c.Ct)).FirstOrDefault(x => x.UiLocaleId == _locale.Id);
    }

    public override void Define(PageBody page)
    {
        var locale = _locale!;
        page.TitleOf(locale.Name).Back(LanguagesPage.Path);
        var total = (int)Math.Min(int.MaxValue, _progress?.Total ?? 0);
        var open = total - (int)Math.Min(int.MaxValue, _progress?.Translated ?? 0);
        page.Add(new Toolbar("texts.search_label", LanguagesPage.Texts(locale.Locale))
        {
            SearchValue = _query, SearchPlaceholderKey = "texts.search", Keep = _missing ? [("filter", "missing")] : [],
        });
        page.Add(new FilterChips("texts.filters",
            new CountChip(Address(locale.Locale, _query), "texts.filter.all", total, !_missing),
            new CountChip(Address(locale.Locale, _query, true), "texts.filter.missing", open, _missing)));
        Column<UiMessageDetailsV1>[] columns =
        [
            new("texts.col.key", static (ref Html h, UiMessageDetailsV1 r) => { h.Open(Tag.Span); h.Text(r.Key); h.Close(Tag.Span); }) { Link = (ref Html h, UiMessageDetailsV1 r) => h.Set(Attr.Href, LanguageTextPage.Address(locale.Locale, r.Key)), Width = ColumnWidth.Medium },
            new("texts.col.text", (ref Html h, UiMessageDetailsV1 r) =>
            {
                if (Done(r)) h.Text(r.Text!); else h.T("texts.missing");
            }),
        ];
        page.Add(new Card(null, new Table<UiMessageDetailsV1>(_items, columns, "texts.empty") { LabelKey = "texts.title" }) { Flush = true });
        page.Add(new Pager(_items.Count == PageSize && _number < LastPage ? Address(locale.Locale, _query, _missing, _number + 1) : null));
    }

    // a text with a usable translation: generated, reviewed or manual (not missing, not outdated)
    internal static bool Done(UiMessageDetailsV1 r) => r.Text is { Length: > 0 } && r.UiTranslationStatusTypeId is Jularr.Backend.Data.Enums.Localization.UiTranslationStatusType.Generated or Jularr.Backend.Data.Enums.Localization.UiTranslationStatusType.Reviewed or Jularr.Backend.Data.Enums.Localization.UiTranslationStatusType.Manual;
}

/// <summary>
/// One text of one language (<c>/admin/languages/{code}/texts/{key}</c>): the English source shown read-only, the translation in one field, one save. The versions of the text and of the translation travel with the form, so a text that changed meanwhile
/// (the English was edited, or someone else saved) is refused and the page asks to open it again. A translation must keep the placeholders of the English (the backend checks). An unknown code or key is a 404.
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 16384), Budget(Trips = 3)]
public sealed class LanguageTextPage(BaseSessionBridge bridge, ReadUiLocalesV1 readLocales, ReadUiMessagesV1 read, SaveUiTranslationV1 save) : Page
{
    public const string Path = LanguagesPage.Path + "/{code}/texts/{key}";

    internal static string Address(string code, string key) => LanguagesPage.Texts(code) + "/" + key;

    private UiLocaleDetailsV1? _locale;
    private UiMessageDetailsV1? _message;

    // the language and the one text of the address, or null for either when it is unknown
    private async Task<(UiLocaleDetailsV1? Locale, UiMessageDetailsV1? Message)> FindAsync(PageContext c)
    {
        var key = c.Route("key");
        if (!LanguageTexts.IsKey(key)) return (null, null);
        var locale = await LanguageTexts.FindAsync(readLocales, c.Route("code"), c.Ct);
        if (locale is null) return (null, null);
        var found = (await read.ExecuteAsync<PageResult<UiMessageDetailsV1>>(new ReadUiMessagesParametersV1(locale.Id, 1, 1, key: key), c.Ct)).Items;
        return (locale, found.Count == 1 ? found[0] : null);
    }

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        (_locale, _message) = await FindAsync(c);
        if (_locale is null || _message is null) c.Fail(LanguageTexts.NotFound());
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var text = form.Get("text").Trim();
        var wrong = new Dictionary<string, string>();
        if (text.Length == 0) wrong["text"] = "required"; else if (text.Length > 8192) wrong["text"] = "too_long";
        if (!long.TryParse(form.Get("mv"), NumberStyles.None, CultureInfo.InvariantCulture, out var messageVersion) || messageVersion <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        long? translationVersion = null;
        if (form.Get("tv").Length > 0)
        {
            if (!long.TryParse(form.Get("tv"), NumberStyles.None, CultureInfo.InvariantCulture, out var t) || t <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
            translationVersion = t;
        }

        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var (locale, message) = await FindAsync(c);
        if (locale is null || message is null) return PageResult.Fail(LanguageTexts.NotFound());
        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));
        try { await save.ExecuteAsync<UpdateResult>(new UiMessageParametersV1(message.Id, locale.Id), new SaveUiTranslationDataV1(messageVersion, translationVersion, text), c.Ct); }
        catch (DataValidationException exception)
        {
            // placeholders that differ from the English, a language that is off, or a text that changed since the page was shown
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The text could not be saved.", TextKey: "texts.err." + exception.Code));
        }

        return PageResult.Redirect(LanguagesPage.Texts(locale.Locale), "texts.hint.saved");
    }

    public override void Define(PageBody page)
    {
        var locale = _locale!;
        var message = _message!;
        var form = Form;
        const string id = "text-form";
        page.TitleOf(message.Key).Back(LanguagesPage.Texts(locale.Locale)).Layout("narrow stack");
        page.Action(new Button("common.save", ButtonKind.Primary) { FormId = id, IconName = Ic.Check });
        page.Add(new Card("texts.english", new Text(message.EnglishText)));
        var children = new List<IComponent>
        {
            new HiddenField("mv", message.Version.ToString(CultureInfo.InvariantCulture)),
            new HiddenField("tv", message.TranslationVersion?.ToString(CultureInfo.InvariantCulture) ?? ""),
            new FormControl("text", "texts.translation", form, ControlKind.Multiline, 8192, message.Text ?? "").Required(),
        };
        page.Add(new Form(Address(locale.Locale, message.Key), [.. children]) { Id = id });
    }
}
