using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Admin.Instance.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Service.Admin.Instance.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// Features (the old Modules and Media types in one, owner 2026-12-20): the media types on top, the modules below in the areas people know, each with its full name and a short explanation; "needs ..." is a link to the switch of the module it needs.
/// One form, one save: it saves the media types and the modules together. The backend refuses a module whose dependency is off (and the like); the page then shows the form again with what was typed and the reason.
/// The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>). The Caching module's two settings stay as they are (they move to the catalog page).
/// A media type is saved after the modules in a step of its own; the modules are the likelier refusal, so they go first.
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 16384), Budget(Trips = 4)]
public sealed class FeaturesPage(BaseSessionBridge bridge, ReadInstanceModulesV1 readModules, ReadCachingSettingsV1 readCaching, UpdateInstanceModulesV1 updateModules, ReadInstanceMediaV1 readMedia, UpdateInstanceMediaV1 updateMedia, IConfiguration configuration) : JularrPage(bridge)
{
    public const string Path = SystemViews.Features;

    private IReadOnlyList<InstanceModuleDetailsV1> _modules = [];
    private IReadOnlyList<InstanceMediaDetailsV1> _media = [];

    // the areas in the order of the page; a module that is in none (a new one) goes to the first
    private static readonly (string Area, string[] Keys)[] Areas =
    [
        ("general", ["Library", "Requests", "Profiles", "Collections", "Calendar", "Statistics", "Notifications", "HomeLayout", "UnitGroups", "Franchises", "DiscoverCache", "LocalDiscovery", "AniList", "Diagnostics"]),
        ("watch", ["Playback", "Trickplay", "Subtitles", "ProgressSync"]),
        ("read", ["Reading", "Translation", "TranslationBrowser", "Ocr", "SmartPdf", "Uploads"]),
        ("play", ["Emulation"]),
        ("acquisition", ["Acquisition", "Browser", "Vpn", "Torrent"]),
        ("devices", ["Devices"]),
    ];

    // the module of the old sign-up: base's sign-up is set on its own page of the installation, so there is no switch here; its row stays as it is
    private const string OldSignUp = "Registration";
    private const string Installation = "/settings/installation";

    private static string AreaOf(string key) => Areas.FirstOrDefault(a => a.Keys.Contains(key)).Area ?? Areas[0].Area;

    public override async ValueTask Load(PageContext c)
    {
        await Loading(c, async () =>
        {
            _modules = [.. await readModules.ExecuteAsync<BaseDataList<InstanceModuleDetailsV1>>(new ReadInstanceModulesParametersV1(), c.Ct)];
            _media = [.. await readMedia.ExecuteAsync<BaseDataList<InstanceMediaDetailsV1>>(new ReadInstanceMediaParametersV1(), c.Ct)];
        });
    }

    // What the form posts: every switch as shown with the version it was shown at, so one save is one consistent step (a stale version is refused by the backend).
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        return await Posting(c, async () =>
        {
            var modules = await readModules.ExecuteAsync<BaseDataList<InstanceModuleDetailsV1>>(new ReadInstanceModulesParametersV1(), c.Ct);
            var media = await readMedia.ExecuteAsync<BaseDataList<InstanceMediaDetailsV1>>(new ReadInstanceMediaParametersV1(), c.Ct);
            var inputs = new List<InstanceModuleInputV1>();
            foreach (var module in modules)
            {
                if (module.Key == OldSignUp)
                {
                    inputs.Add(new InstanceModuleInputV1(module.Id, module.IsEnabled, module.Version));
                    continue;
                }

                if (!TryVersion(form.Get("mv." + module.Key), out var version)) return Unreadable();
                inputs.Add(new InstanceModuleInputV1(module.Id, form.Get("m." + module.Key) == "1", version));
            }

            var changes = new List<UpdateInstanceMediaDataV1>();
            foreach (var item in media)
            {
                if (!TryVersion(form.Get("tv." + item.Key), out var version)) return Unreadable();
                var on = form.Get("t." + item.Key) == "1";
                if (on != item.IsEnabled) changes.Add(new UpdateInstanceMediaDataV1(item.Key, on, version));
            }

            try
            {
                var caching = await readCaching.ExecuteAsync<CachingSettingsV1>(new ReadInstanceModulesParametersV1(), c.Ct);
                await updateModules.ExecuteAsync<UpdateResult>(new UpdateInstanceModulesParametersV1(),
                    new UpdateInstanceModulesDataV1(new BaseDataList<InstanceModuleInputV1>(inputs), caching.CatalogDetailKeepDays, caching.DetailsDiscoverAhead), c.Ct);
                // the types before the subtypes: a subtype turns on only below an enabled type
                var bySubtype = media.ToDictionary(item => item.Key, item => item.IsSubtype);
                try
                {
                    foreach (var change in changes.OrderBy(change => bySubtype[change.Key]))
                    {
                        await updateMedia.ExecuteAsync<UpdateResult>(new UpdateInstanceMediaParametersV1(), change, c.Ct);
                    }
                }
                catch (DataValidationException)
                {
                    // the modules are saved already: the page opens fresh and says so, and that the media types were not (all) saved
                    await LibraryKind.ReadOnAsync(configuration["BASE_DB"]!, c.Ct);
                    return PageResult.Redirect(Path, "features.hint.media_not_saved");
                }
            }
            catch (DataValidationException exception)
            {
                return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The features could not be saved.", TextKey: "features.err." + exception.Code));
            }

            await LibraryKind.ReadOnAsync(configuration["BASE_DB"]!, c.Ct);     // the menu shows the media that are on
            return PageResult.Redirect(Path, "features.hint.saved");
        });
    }

    private static bool TryVersion(string text, out long version) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out version) && version > 0;

    public override void Define(PageBody page)
    {
        page.Title("features.title");
        page.Add(SystemViews.SettingsTabs(Path));
        if (_modules.Count == 0 && _media.Count == 0) return;
        var children = new List<IComponent>();
        var types = _media.Select(item => new Anchored("t_" + item.Key, new IComponent[]
        {
            new HiddenField("tv." + item.Key, item.Version.ToString(CultureInfo.InvariantCulture)),
            new FormSwitch("t." + item.Key, "features.t." + item.Key.ToLowerInvariant(), Form, item.IsEnabled, item.HasLibrary ? null : "features.t.no_library"),
        })).ToArray();
        if (types.Length > 0) children.Add(new Card("features.media", [.. types]));
        foreach (var (area, _) in Areas)
        {
            var rows = _modules.Where(module => module.Key != OldSignUp && AreaOf(module.Key) == area).Select(module => ModuleRow(module)).ToList();
            if (rows.Count == 0) continue;
            if (area == Areas[0].Area) rows.Add(SignUpElsewhere());
            children.Add(new Card("features.area." + area, [.. rows]));
        }

        children.Add(new ActionBar(null, null, [new Button("common.save", ButtonKind.Primary)]));
        page.Add(new Form(Path, [.. children]));
    }

    private static IComponent SignUpElsewhere() => new Muted(new Compose((ref Html h) =>
    {
        h.T("features.signup");
        h.Text(" ");
        h.Open(Tag.A); h.Set(Attr.Href, Installation); h.T("install.title"); h.Close(Tag.A);
    }));

    private IComponent ModuleRow(InstanceModuleDetailsV1 module)
    {
        var key = module.Key.ToLowerInvariant();
        var parts = new List<IComponent>
        {
            new HiddenField("mv." + module.Key, module.Version.ToString(CultureInfo.InvariantCulture)),
            new FormSwitch("m." + module.Key, "features.m." + key, Form, module.IsEnabled, "features.d." + key),
        };
        if (module.Requires.Length > 0) parts.Add(new Muted(new Compose((ref Html h) =>
        {
            h.T("features.needs");
            for (var i = 0; i < module.Requires.Length; i++)
            {
                h.Text(i == 0 ? " " : ", ");
                h.Open(Tag.A); h.Set(Attr.Href, "#m_" + module.Requires[i]); h.T("features.m." + module.Requires[i].ToLowerInvariant()); h.Close(Tag.A);
            }
        })));
        return new Anchored("m_" + module.Key, [.. parts]);
    }

    /// <summary>A part with an address inside the page (<c>#id</c>), so a "needs ..." link can lead to a switch.</summary>
    private sealed class Anchored(string id, IComponent[] children) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Div); h.Set(Attr.Id, id);
            foreach (var child in children) child.Write(ref h);
            h.Close(Tag.Div);
        }
    }
}
