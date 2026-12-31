using Jularr.Backend.Service.Core;
using System.Globalization;
using System.Text.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Instance.V1;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Instance;
using Jularr.Backend.Service.Admin.Instance.V1;
using Jularr.Frontend.Framework;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;

namespace Jularr.Frontend.Pages.Setup.Instance
{
    public sealed class InstanceModel(ReadInstanceSettingsV1 readSettings, ReadSetupModulesV1 readModules, ReadInstanceModulesV1 readDetails, ReadCachingSettingsV1 readCaching, ReadInstanceMediaV1 readMedia,
        ReadSetupProgressV1 readProgress, ReadWorksV1 readWorks, SaveSetupModulesV1 save, FrontendAssets assets, IAntiforgery antiforgery, UiText texts, HostSignIn signIn) : JularrPage
    {
        // The basic functions, as tinted cards in a grid.
        private static readonly string[] Basics = ["Library", "Playback", "Reading", "Requests", "Acquisition"];

        // A subtype switches on only below one of these types.
        private static readonly Dictionary<string, string> Parents = new() { ["Anime"] = "Movie Series", ["Manga"] = "Book", ["LightNovel"] = "Book" };

        // Only the five primary modules and the media types belong above.
        // Every smaller capability belongs once, in an accordion for its domain.
        private static readonly (string Title, string Icon, string[] Keys)[] Extras =
        [
            ("setup.modules.watch", "play", ["Trickplay", "Subtitles", "AniList"]),
            ("setup.modules.reading", "book", ["Translation", "TranslationBrowser", "Ocr", "SmartPdf", "Uploads"]),
            ("setup.modules.games", "gamepad", ["Emulation"]),
            ("setup.modules.discovery", "search", [CachingModule.Key, CachingModule.FullCatalogKey, "Franchises"]),
            ("setup.modules.personal", "bookmark", ["Notifications", "Collections", "Calendar", "Statistics", "UnitGroups", "HomeLayout"]),
            ("setup.modules.accounts", "users", ["ProgressSync", "Devices", "Registration"]),
            ("setup.modules.operations", "settings", ["Diagnostics"])
        ];

        private InstanceSettingsDetailsV1? _settings;
        private CachingSettingsV1? _caching;
        private SetupProgressV1? _progress;
        private IReadOnlyList<SetupModuleV1> _modules = [];
        private IReadOnlyList<InstanceModuleDetailsV1> _details = [];
        private IReadOnlyList<InstanceMediaDetailsV1> _media = [];
        private SaveSetupModulesDataV1? _input;
        private HashSet<string>? _taken;

        protected override void Define(Page page)
        {
            page.Title("setup.step.Modules");
            page.Asset("Pages/Setup/Instance/Instance.entry.ts");
            page.Asset("Pages/Setup/Instance/Instance.entry.scss");
            page.Asset("Framework/Components/OptionList.entry.scss");
            page.Asset("Framework/Components/Truncated.entry.ts");
            var csrf = antiforgery.GetAndStoreTokens(HttpContext).RequestToken;
            if (_settings is not { } settings || _progress is not { } progress || _caching is not { } caching) return;

            // After a takeover the media types start as what was taken over: the types that hold titles stay on, the others start off.
            var input = _input ?? new SaveSetupModulesDataV1(settings.Name, settings.Version, progress.Version,
                new BaseDataList<InstanceModuleInputV1>(_modules.Select(module => new InstanceModuleInputV1(module.Id, module.IsEnabled, module.Version))),
                new BaseDataList<UpdateInstanceMediaDataV1>(_media.Select(media => new UpdateInstanceMediaDataV1(media.Key, _taken is null || media.IsSubtype ? media.IsEnabled : _taken.Contains(media.Key), media.Version))),
                caching.CatalogDetailKeepDays, caching.DetailsDiscoverAhead);
            var presets = new Div(
                new OptionPreset(new Icon("spark", assets, 18), "setup.preset.complete", "setup.preset.complete.line", "complete"),
                new OptionPreset(new Icon("film", assets, 18), "setup.preset.mediaServer", "setup.preset.mediaServer.line", "mediaServer"),
                new OptionPreset(new Icon("download", assets, 18), "setup.preset.requests", "setup.preset.requests.line", "requests"))
                .Class("option-presets").Attribute("hidden", "hidden").Attribute("role", "group").TextAttribute("aria-label", "setup.presets");

            var keys = _modules.ToDictionary(module => module.Id, module => module.Key);
            var ids = _modules.ToDictionary(module => module.Key, module => module.Id);
            var details = _details.ToDictionary(module => module.Key);
            var enabled = input.Modules.Where(module => keys.ContainsKey(module.Id)).ToDictionary(module => keys[module.Id], module => module.IsEnabled);
            var mediaOn = input.Media.ToDictionary(media => media.Key, media => media.IsEnabled);
            var mediaInfo = _media.ToDictionary(media => media.Key);

            // One module as a row; the row keeps its place in the posted list through its id.
            void ModuleRow(Form<SaveSetupModulesDataV1> fields, string key, Func<IUiComponent, IUiComponent> place)
            {
                if (!ids.TryGetValue(key, out var id)) return;
                fields.Rows(item => item.Modules, (row, module) =>
                {
                    row.Hidden(item => item.Id);
                    row.Hidden(item => item.Version);
                    row.Switch(item => item.IsEnabled, "instance.module." + key, place);
                }, module => module.Id == id);
            }

            OptionRow Option(string key, IUiComponent control) =>
                new OptionRow(texts["instance.module." + key], texts["setup.module.help." + key], control).Data("module", key).Data("requires", string.Join(' ', details[key].Requires));

            // A module as a tinted card; the Caching module's card holds its settings and its sub-option modules.
            void ModuleOption(Form<SaveSetupModulesDataV1> fields, string key)
            {
                if (!details.ContainsKey(key) || key == CachingModule.FullCatalogKey) return;
                if (key == SignUpElsewhere.Module && signIn.IsBase)
                {
                    if (ids.TryGetValue(key, out var kept)) fields.Rows(item => item.Modules, (row, _) => row.Hidden(item => item.Id).Hidden(item => item.Version).Hidden(item => item.IsEnabled), module => module.Id == kept);
                    fields.Content(SignUpElsewhere.Note());
                    return;
                }

                if (key != CachingModule.Key)
                {
                    ModuleRow(fields, key, control => Option(key, control).Card());
                    return;
                }

                fields.Wrap(parts => new Div(new OptionRow(texts["instance.module." + key], null, parts[0]).Card().Data("module", key)
                    .Data("requires", string.Join(' ', details[key].Requires)).With(parts.Skip(1))).Class("ui-form__row"), card =>
                {
                    ModuleRow(card, key, control => control);
                    CachingModule.Parts(card, item => item.CatalogDetailKeepDays, item => item.DetailsDiscoverAhead, subs =>
                    {
                        if (details.TryGetValue(CachingModule.FullCatalogKey, out var full))
                        {
                            ModuleRow(subs, CachingModule.FullCatalogKey, control => CachingModule.FullCatalogRow(control, full.Requires, texts));
                        }
                    }, texts);
                });
            }

            string Count(IEnumerable<string> moduleKeys, IEnumerable<string> mediaKeys)
            {
                var modulesList = moduleKeys.ToList();
                var mediaList = mediaKeys.ToList();
                modulesList.RemoveAll(key => key == SignUpElsewhere.Module && signIn.IsBase);
                var on = modulesList.Count(key => enabled.GetValueOrDefault(key)) + mediaList.Count(key => mediaOn.GetValueOrDefault(key));
                return string.Format(CultureInfo.CurrentCulture, texts["setup.group.active"], on, modulesList.Count + mediaList.Count);
            }

            // A newly introduced module has to appear even before it is given an
            // explicit setup group; place unknown keys in Administration.
            var placed = new HashSet<string>(Basics.Concat(Extras.SelectMany(extra => extra.Keys)));
            var leftover = _modules.Select(module => module.Key).Where(key => !placed.Contains(key)).ToArray();
            var extraGroups = Extras.Select((extra, index) => (extra.Title, extra.Icon, Keys: extra.Keys.Concat(index == Extras.Length - 1 ? leftover : []).Where(ids.ContainsKey).ToArray())).ToList();

            var form = new Form<SaveSetupModulesDataV1>(fields =>
            {
                fields.Hidden(item => item.Version);
                fields.Hidden(item => item.SetupVersion);
                fields.Text(item => item.Name, "admin.instance.name");

                fields.Wrap(rows => new Div([.. rows]).Class("option-grid"), grid =>
                {
                    foreach (var key in Basics) ModuleOption(grid, key);
                });

                fields.Wrap(groups => new Div([.. groups]).Class("option-groups"), all =>
                {
                    foreach (var area in MediaAreas.All)
                    {
                        var types = area.Slugs.Select(slug => MediaAreas.Keys[slug]).Where(mediaInfo.ContainsKey).ToArray();
                        if (types.Length == 0) continue;
                        all.Wrap(group => new OptionGroup(new Icon(area.Icon, assets, 16), texts[area.LabelKey], Count([], types), true, assets, [.. group]), inside =>
                        {
                            foreach (var type in types)
                            {
                                inside.Wrap(parts => new Div([.. parts]).Class("option-type"), part =>
                                {
                                    part.Rows(item => item.Media, (row, media) =>
                                    {
                                        row.Hidden(item => item.Key);
                                        row.Hidden(item => item.Version);
                                        var label = MediaTypeLabel.Key(media.Key, mediaInfo[media.Key].IsSubtype);
                                        row.Switch(item => item.IsEnabled, label, control =>
                                        {
                                            var option = new OptionRow(texts["setup.type.name." + media.Key], texts["setup.type.help." + media.Key], control).Type().Data("media", media.Key);
                                            return Parents.TryGetValue(media.Key, out var parents) ? option.Data("media-parents", parents) : option;
                                        });
                                    }, media => media.Key == type);
                                });
                            }
                        });
                    }
                });

                // Every supplementary module is now below the primary modules
                // and the media-type switches, grouped by its functionality.
                fields.Wrap(groups => new Div(new Div(new Strong(new Text("setup.modules.extra"))).Class("setup-modules__extras-heading"), new Div([.. groups]).Class("option-groups option-groups--extras")).Class("setup-modules__extras"), all =>
                {
                    foreach (var (title, icon, groupKeys) in extraGroups)
                    {
                        if (groupKeys.Length == 0) continue;
                        all.Wrap(group => new OptionGroup(new Icon(icon, assets, 16), texts[title], Count(groupKeys, []), false, assets, [.. group])
                            .Attribute("data-has-enabled", groupKeys.Any(key => enabled.GetValueOrDefault(key)) ? "true" : "false"), inside =>
                        {
                            foreach (var key in groupKeys) ModuleOption(inside, key);
                        });
                    }
                });

                fields.Submit("setup.next");
            }, "/Setup/Instance", csrf, input, FormError);
            page.Content.Add(new Div(presets, new Div(form).Class("setup-modules__form")).Class("setup-modules")
                .Attribute("data-setup-needed", texts["settings.module.neededBy"]).Attribute("data-setup-count", texts["setup.group.active"])
                .Attribute("data-setup-names", JsonSerializer.Serialize(_details.ToDictionary(module => module.Key, module => texts["instance.module." + module.Key])))
                .Attribute("data-setup-presets", JsonSerializer.Serialize(new Dictionary<string, string[]>
                {
                    ["complete"] = [.. _modules.Where(module => module.Complete).Select(module => module.Key)],
                    ["mediaServer"] = [.. _modules.Where(module => module.MediaServer).Select(module => module.Key)],
                    ["requests"] = [.. _modules.Where(module => module.Requests).Select(module => module.Key)]
                })));
        }

        public async Task<IActionResult> OnGetAsync()
        {
            await LoadDataAsync();
            if (_progress?.IsCompleted is true) return LocalRedirect("/");
            PreparePage();
            return Page();
        }

        public async Task<IActionResult> OnPostAsync(string? name, long version, long setupVersion, List<ModuleRow> modules, List<MediaRow> media, int catalogDetailKeepDays,
            bool detailsDiscoverAhead)
        {
            // The page shows every row as posted; only the media that changed are saved, so a subtype whose parent was switched off is not asked to turn on again.
            _media = await readMedia.ExecuteAsync<BaseDataList<InstanceMediaDetailsV1>>(new ReadInstanceMediaParametersV1(), HttpContext.RequestAborted);
            var current = _media.ToDictionary(item => item.Key);
            var posted = (media ?? []).Select(item => new UpdateInstanceMediaDataV1(item.Key ?? "", item.IsEnabled, item.Version)).ToList();
            var moduleRows = new BaseDataList<InstanceModuleInputV1>(modules.Select(module => new InstanceModuleInputV1(module.Id, module.IsEnabled, module.Version)));
            _input = new SaveSetupModulesDataV1(name ?? "", version, setupVersion, moduleRows, new BaseDataList<UpdateInstanceMediaDataV1>(posted), catalogDetailKeepDays, detailsDiscoverAhead);
            var changed = new BaseDataList<UpdateInstanceMediaDataV1>(posted.Where(item => !current.TryGetValue(item.Key, out var now) || now.IsEnabled != item.IsEnabled));
            await save.ExecuteAsync<UpdateResult>(new SetupProgressParametersV1(), new SaveSetupModulesDataV1(name ?? "", version, setupVersion, moduleRows, changed,
                catalogDetailKeepDays, detailsDiscoverAhead), HttpContext.RequestAborted);
            return LocalRedirect("/Setup/Progress");
        }

        protected override async Task LoadDataAsync()
        {
            var ct = HttpContext.RequestAborted;
            _progress = await readProgress.ExecuteAsync<SetupProgressV1>(cancellationToken: ct);
            _settings = await readSettings.ExecuteAsync<InstanceSettingsDetailsV1>(new ReadInstanceSettingsParametersV1(), ct);
            _modules = await readModules.ExecuteAsync<BaseDataList<SetupModuleV1>>(cancellationToken: ct);
            _details = await readDetails.ExecuteAsync<BaseDataList<InstanceModuleDetailsV1>>(new ReadInstanceModulesParametersV1(), ct);
            _caching = await readCaching.ExecuteAsync<CachingSettingsV1>(new ReadInstanceModulesParametersV1(), ct);
            if (_media.Count == 0) _media = await readMedia.ExecuteAsync<BaseDataList<InstanceMediaDetailsV1>>(new ReadInstanceMediaParametersV1(), ct);
            if (_progress is { SetupStartTypeId: SetupStartType.Takeover } && _progress.SetupStepTypeId <= SetupStepType.Modules && _input is null)
            {
                var taken = new HashSet<string>(StringComparer.Ordinal);
                foreach (var type in Enum.GetValues<MediaType>())
                {
                    // The type with its subtypes, as the titles of that type are stored.
                    var subtypes = Enum.GetValues<MediaSubtype>().Where(subtype => MediaSubtypes.Fits(type, subtype)).ToArray();
                    if ((await readWorks.ExecuteAsync<PageResult<WorkListItemV1>>(new ReadWorksParametersV1(1, 1, [type], subtypes), ct)).Items.Count > 0) taken.Add(type.ToString());
                }

                _taken = taken.Count > 0 ? taken : null;
            }
        }

        public sealed record ModuleRow(long Id, bool IsEnabled, long Version);

        public sealed record MediaRow(string? Key, bool IsEnabled, long Version);
    }
}
