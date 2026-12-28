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
/// Quality profiles, first tab (<c>/admin/profiles</c>): every profile with the media types it applies to (a star at the media types it is the default of), the first of its allowed qualities and whether upgrades are allowed. A row leads to the editor (<see cref="ProfileEditPage"/>), "New profile" to its question for the media type. The data comes from <see cref="ReadAcquisitionProfilesV1"/> as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
[Page(Path, DownloadsPage.Permission)]
public sealed class ProfilesPage(BaseSessionBridge bridge, ReadAcquisitionProfilesV1 read) : Page
{
    public const string Path = ProfileViews.Profiles;

    private IReadOnlyList<AcquisitionProfileDetailsV1> _profiles = [];

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        // without the Acquisition module there are no profiles
        try { _profiles = [.. await read.ExecuteAsync<BaseDataList<AcquisitionProfileDetailsV1>>(new ReadAcquisitionProfilesParametersV1(), c.Ct)]; }
        catch (SecurityException) { _profiles = []; }
    }

    internal static void MediaName(ref Html h, AcquisitionMediaKind kind)
    {
        var key = "rules.media." + kind.ToString().ToLowerInvariant();
        if (h.Texts.Has(key)) h.T(key); else h.Text(kind.ToString());
    }

    public override void Define(PageBody page)
    {
        page.Title("profiles.title");
        page.Action(new LinkButton(ProfileViews.New, "profiles.new", ButtonKind.Primary) { IconName = Ic.Plus });
        page.Add(ProfileViews.Tabs(ProfileViews.Profiles));
        Column<AcquisitionProfileDetailsV1>[] columns =
        [
            new("profiles.col.name", static (ref Html h, AcquisitionProfileDetailsV1 r) => h.Text(r.Name))
            {
                Link = static (ref Html h, AcquisitionProfileDetailsV1 r) => h.Set(Attr.Href, ProfileViews.Edit(r.Id))
            },
            new("profiles.col.applies", static (ref Html h, AcquisitionProfileDetailsV1 r) =>
            {
                if (r.MediaKinds.Length == 0) { h.Text("–"); return; }
                for (var i = 0; i < r.MediaKinds.Length; i++)
                {
                    if (i > 0) h.Text(", ");
                    MediaName(ref h, r.MediaKinds[i]);
                    if (r.DefaultFor.Contains(r.MediaKinds[i])) h.Text(" ★");
                }
            }),
            new("profiles.col.qualities", static (ref Html h, AcquisitionProfileDetailsV1 r) =>
            {
                if (r.AllowedQualities.Length == 0) { h.Text("–"); return; }
                h.Text(string.Join(", ", r.AllowedQualities.Take(3)));
                if (r.AllowedQualities.Length > 3) h.Text(" +" + (r.AllowedQualities.Length - 3).ToString(CultureInfo.InvariantCulture));
            }) { From = ColumnFrom.M },
            new("profiles.col.upgrade", static (ref Html h, AcquisitionProfileDetailsV1 r) => h.T(r.UpgradeAllowed ? "profiles.yes" : "profiles.no")) { From = ColumnFrom.M },
        ];
        page.Add(new Table<AcquisitionProfileDetailsV1>(_profiles, columns, "profiles.empty") { Key = "profiles" });
    }
}

/// <summary>
/// The Languages tab (<c>/admin/profiles/languages</c>): which languages are searched for titles nobody requested (the first language of every profile, or one fixed chain, and whether the original language comes last). One form, one save through
/// <see cref="SaveMonitoredLanguagesV1"/>; a failed save shows the choice again.
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 4096), Budget(Trips = 4)]
public sealed class ProfileLanguagesPage(BaseSessionBridge bridge, ReadMonitoredLanguagesV1 read, SaveMonitoredLanguagesV1 save) : Page
{
    public const string Path = ProfileViews.Languages;

    private MonitoredLanguagesV1? _current;

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _current = await read.ExecuteAsync<MonitoredLanguagesV1>(new MonitoredLanguagesParametersV1(), c.Ct); }
        catch (SecurityException) { _current = null; }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var wrong = new Dictionary<string, string>();
        string? Language(string field)
        {
            var value = form.Get(field).Trim();
            if (value.Length > 12) wrong[field] = "invalid";
            return value.Length == 0 ? null : value;
        }

        var first = Language("first");
        var second = Language("second");
        var mode = form.Get("mode") switch { "1" => MonitoredLanguageMode.AllProfiles, "2" => MonitoredLanguageMode.FixedChain, _ => (MonitoredLanguageMode?)null };
        if (mode is null) wrong["mode"] = "invalid";
        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));

        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            await save.ExecuteAsync<UpdateResult>(new MonitoredLanguagesParametersV1(), new SaveMonitoredLanguagesDataV1(mode!.Value, first, second, form.Get("original") == "1"), c.Ct);
        }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The languages could not be saved.", TextKey: "profiles.lang.err.save"));
        }

        return PageResult.Redirect(Path, "profiles.lang.hint.saved");
    }

    public override void Define(PageBody page)
    {
        page.Title("profiles.title");
        page.Add(ProfileViews.Tabs(ProfileViews.Languages));
        if (_current is not { } p) { page.Add(new Muted(new Say("profiles.lang.off"))); return; }
        var profileLanguages = p.Languages.Length == 0 ? "–" : string.Join(", ", p.Languages.Select(x => LanguageLabel.Name(x) ?? x));
        page.Add(new Card(null,
            new Form(Path,
                new Muted(new Say("profiles.lang.info")),
                new FormSegmented("mode", "profiles.lang.mode", Form, [new Choice("1", "profiles.lang.mode_all"), new Choice("2", "profiles.lang.mode_chain")], ((int)p.ModeId).ToString(CultureInfo.InvariantCulture)),
                new Muted(new Say("profiles.lang.profiles", ("languages", profileLanguages))),
                new FormSelect("first", "profiles.lang.first", Form, PlaybackSettingsPage.LanguageChoices(p.FirstLanguage, "profiles.lang.none"), p.FirstLanguage ?? "") { Dropdown = true },
                new FormSelect("second", "profiles.lang.second", Form, PlaybackSettingsPage.LanguageChoices(p.SecondLanguage, "profiles.lang.none"), p.SecondLanguage ?? "") { Dropdown = true },
                new FormSwitch("original", "profiles.lang.original", Form, p.UsesOriginal),
                new ActionBar(null, null, new Button("common.save", ButtonKind.Primary)))));
    }
}
