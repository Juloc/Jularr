using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Admin.Instance.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Public.Localization.V1;
using Jularr.Backend.Service.Admin.Instance.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Localization.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// Instance (first page of the menu entry Settings): the settings that stay here (docs/plans/admin-pages.md, System, "Instance"): name and language, the limits, the caches and the history, in cards of one form with one save. The settings that belong to other
/// pages (backup interval and count, media server sync, library scan, wanted search, public address, proxies) are not shown and a save keeps their stored values unchanged: the save reads the settings, changes the shown fields and writes them all.
/// A failed save shows what was typed again with the error at its field. The data comes from <see cref="ReadInstanceSettingsV1"/> and <see cref="UpdateInstanceSettingsV1"/>, called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
// the mapped account, the settings, the languages (a post: the account, the settings, the save)
[Page(Path, DownloadsPage.Permission, MaxBody = 8192), Budget(Trips = 4)]
public sealed class InstancePage(BaseSessionBridge bridge, ReadInstanceSettingsV1 read, UpdateInstanceSettingsV1 update, ReadUiLocalesV1 readLocales) : Page
{
    public const string Path = "/admin/settings";

    private InstanceSettingsDetailsV1? _settings;
    private IReadOnlyList<UiLocaleDetailsV1> _locales = [];

    // the whole-number fields: post name, label key, smallest and largest value (as the backend's fields allow)
    private static readonly (string Name, string Label, int Min, int Max)[] Numbers =
    [
        ("collection_limit", "instance.f.collection_limit", 1, 1000),
        ("unit_group_limit", "instance.f.unit_group_limit", 1, 1000),
        ("cache_megabytes", "instance.f.cache_megabytes", 0, 1_048_576),
        ("cache_works", "instance.f.cache_works", 0, 10_000),
        ("history_days", "instance.f.history_days", 1, 3650),
        ("history_megabytes", "instance.f.history_megabytes", 1, 100_000),
    ];

    // the backend's field names and the controls that show them
    private static readonly Dictionary<string, string> Controls = new(StringComparer.Ordinal)
    {
        ["Name"] = "name", ["UiLocaleId"] = "locale", ["SubtitleLanguages"] = "subtitles", ["CollectionLimit"] = "collection_limit", ["UnitGroupLimit"] = "unit_group_limit",
        ["ReadingCacheMegabytes"] = "cache_megabytes", ["ReadingCacheWorks"] = "cache_works", ["HistoryRetentionDays"] = "history_days", ["HistoryMegabytes"] = "history_megabytes",
    };

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _settings = await read.ExecuteAsync<InstanceSettingsDetailsV1>(new ReadInstanceSettingsParametersV1(), c.Ct);
        _locales = [.. await readLocales.ExecuteAsync<BaseDataList<UiLocaleDetailsV1>>(cancellationToken: c.Ct)];
    }

    // What the form posts, checked here; the backend checks again.
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var wrong = new Dictionary<string, string>();
        var name = form.Get("name").Trim();
        if (name.Length == 0) wrong["name"] = "required"; else if (name.Length > 128) wrong["name"] = "too_long";
        if (!long.TryParse(form.Get("locale"), NumberStyles.None, CultureInfo.InvariantCulture, out var locale) || locale <= 0) wrong["locale"] = "invalid";
        var subtitles = form.Get("subtitles").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (subtitles.Length > 10 || subtitles.Any(x => x.Length > 8)) wrong["subtitles"] = "invalid";
        var numbers = new Dictionary<string, int>();
        foreach (var (field, _, min, max) in Numbers)
        {
            var text = form.Get(field).Trim();
            if (text.Length == 0) wrong[field] = "required";
            else if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) wrong[field] = "invalid";
            else if (n < min || n > max) wrong[field] = "out_of_range";
            else numbers[field] = n;
        }

        if (!long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));

        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            // the settings of other pages are not in the form: the public address is written back as it is stored, every other one is left out (null keeps it)
            var current = await read.ExecuteAsync<InstanceSettingsDetailsV1>(new ReadInstanceSettingsParametersV1(), c.Ct);
            var data = new UpdateInstanceSettingsDataV1(name, locale, version, numbers["cache_megabytes"], numbers["cache_works"], form.Get("confirm_sources") == "1",
                null, numbers["history_days"], numbers["history_megabytes"], numbers["collection_limit"], numbers["unit_group_limit"], subtitles, current.PublicUrl);
            await update.ExecuteAsync<UpdateResult>(new UpdateInstanceSettingsParametersV1(), data, c.Ct);
        }
        catch (DataValidationException exception)
        {
            // a settings page changed meanwhile, or a value the backend refuses (at its field)
            if (!Controls.TryGetValue(exception.Field, out var control)) return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The settings could not be saved.", TextKey: "instance.err.changed"));
            return PageResult.ShowAgain(new Error(ErrorKind.Invalid, exception.Code, "The form has wrong fields.", new Dictionary<string, string> { [control] = "invalid" }));
        }

        return PageResult.Redirect(Path, "instance.hint.saved");
    }

    public override void Define(PageBody page)
    {
        page.Title("instance.title");
        page.Add(SystemViews.SettingsTabs(Path));
        var s = _settings!;
        var languages = _locales.Select(x => new Choice(x.Id.ToString(CultureInfo.InvariantCulture), "", Text: x.Name)).ToArray();
        string Start(string field) => field switch
        {
            "collection_limit" => s.CollectionLimit, "unit_group_limit" => s.UnitGroupLimit, "cache_megabytes" => s.ReadingCacheMegabytes, "cache_works" => s.ReadingCacheWorks,
            "history_days" => s.HistoryRetentionDays, _ => s.HistoryMegabytes,
        } is var n ? n.ToString(CultureInfo.InvariantCulture) : "";
        IComponent Number(string field) => Numbers.Single(x => x.Name == field) is var (_, label, min, max)
            ? new FormControl(field, label, Form, ControlKind.Number, 0, Start(field)).Required().Range(min.ToString(CultureInfo.InvariantCulture), max.ToString(CultureInfo.InvariantCulture)) : throw new InvalidOperationException(field);
        page.Add(new Form(Path,
            new HiddenField("version", s.Version.ToString(CultureInfo.InvariantCulture)),
            new Card("instance.general",
                new FormControl("name", "instance.f.name", Form, ControlKind.Text, 128, s.Name).Required(),
                new FormSelect("locale", "instance.f.locale", Form, languages, s.UiLocaleId.ToString(CultureInfo.InvariantCulture)) { Dropdown = true }),
            new Card("instance.limits",
                new FormSwitch("confirm_sources", "instance.f.confirm_sources", Form, s.UsersConfirmSources, "instance.f.confirm_sources_hint"),
                new FormControl("subtitles", "instance.f.subtitles", Form, ControlKind.Text, 80, string.Join(", ", s.SubtitleLanguages)).Hint("instance.f.subtitles_hint"),
                Number("collection_limit"), Number("unit_group_limit")),
            new Card("instance.caches", Number("cache_megabytes"), Number("cache_works")),
            new Card("instance.history", Number("history_days"), Number("history_megabytes")),
            new ActionBar(null, null, new Button("common.save", ButtonKind.Primary))));
    }
}
