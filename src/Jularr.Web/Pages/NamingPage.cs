using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Library.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// Naming (System, Settings tab "Naming"): how folders and files are named, per media type, on ONE form with ONE save (owner's decision of 2026-12-20 in docs/plans/admin-pages.md). One fold card per media type (and one per subtype with its own pattern)
/// holds the folder and file pattern fields, each with its placeholders as small read-only chips and, under the file field, the example the backend computes for the saved pattern; the type's settings (how values become names) stand in the same card.
/// A save writes only what changed: every pattern and every setting is first checked through the backend's preview (the same rules as the save), so a wrong pattern refuses the whole save before anything is written. After a save the hint links to the Rename page.
/// The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>). Tapping a chip does not insert it: that needs a script base does not have yet.
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 65536)]
public sealed class NamingPage(BaseSessionBridge bridge, ReadNamingPatternsV1 readPatterns, ReadNamingSettingsV1 readSettings, ReadNamingPreviewV1 preview, UpdateNamingPatternV1 updatePattern,
    UpdateNamingSubtypePatternV1 updateSubtypePattern, UpdateNamingSettingsV1 updateSettings) : Page
{
    public const string Path = SystemViews.Naming;

    /// <summary>The Rename page of the old host: what the saved patterns would rename.</summary>
    internal const string RenamePath = "/Admin/Library/Rename";

    private IReadOnlyList<NamingPatternV1> _patterns = [];
    private IReadOnlyList<NamingSettingsV1> _settings = [];

    // the placeholders that make sense per media type (all are names of NamingTokens)
    public static readonly IReadOnlyDictionary<MediaType, string[]> Tokens = new Dictionary<MediaType, string[]>
    {
        [MediaType.Movie] = ["Title", "Year", "Quality", "Release Group", "Edition", "Proper", "Language", "ImdbId", "TmdbId"],
        [MediaType.Series] = ["Title", "Year", "Season", "Episode", "Episode Title", "Air Date", "Absolute", "Quality", "Release Group", "Edition", "Proper", "Language", "ImdbId", "TvdbId", "TmdbId"],
        [MediaType.Book] = ["Title", "Year", "Author", "Author Name", "Author SortName", "Book Title", "Book Series", "Book SeriesPosition", "Book Year", "Book Language", "Volume", "Volume Label", "Quality", "Format", "Release Group", "IsbnId"],
        [MediaType.Music] = ["Artist", "Artist Name", "Album Artist", "Album", "Album Title", "Album ReleaseYear", "Track", "Track Title", "Disc", "Disc Prefix", "Disc Count", "Quality", "Format", "Release Group", "MusicBrainzId"],
        [MediaType.Game] = ["Game Title", "Game Year", "Game Platform", "Platform", "Region", "Version", "Language", "Quality", "Release Group", "IgdbId"],
    };

    private static readonly Choice[] Colons = [.. Enum.GetValues<ColonReplacement>().Select(x => new Choice(Num((byte)x), "naming.colon." + x.ToString().ToLowerInvariant()))];
    private static readonly Choice[] Styles = [.. Enum.GetValues<MultiEpisodeStyle>().Select(x => new Choice(Num((byte)x), "naming.multi." + x.ToString().ToLowerInvariant()))];

    private static string Num(long n) => n.ToString(CultureInfo.InvariantCulture);

    // the field name prefix of one pattern: p<type> or p<type>s<subtype>; of the settings of a type: s<type>
    private static string Prefix(MediaType type, MediaSubtype? subtype) => "p" + Num((byte)type) + (subtype is { } s ? "s" + Num((byte)s) : "");
    private static string SettingsPrefix(MediaType type) => "s" + Num((byte)type);

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        (_patterns, _settings) = await ReadAsync(c.Ct);
    }

    private async Task<(IReadOnlyList<NamingPatternV1>, IReadOnlyList<NamingSettingsV1>)> ReadAsync(CancellationToken ct) =>
        ([.. await readPatterns.ExecuteAsync<BaseDataList<NamingPatternV1>>(new ReadNamingPatternsParametersV1(), ct)],
         [.. await readSettings.ExecuteAsync<BaseDataList<NamingSettingsV1>>(new ReadNamingSettingsParametersV1(), ct)]);

    // folder and season folder of a stored pattern (a series keeps its season folder as the last part of the folder)
    private static (string Folder, string Season) Parts(NamingPatternV1 p)
    {
        var folder = p.Folder ?? "";
        if (p.MediaTypeId != MediaType.Series || folder.LastIndexOf('/') is not (>= 0 and var slash)) return (folder, "");
        return (folder[..slash], folder[(slash + 1)..]);
    }

    private static string? Blank(string text) => text.Trim() is { Length: > 0 } t ? t : null;

    // What the form posted for one pattern, as the backend takes it.
    private sealed record Typed(NamingPatternV1 Pattern, string? Folder, string File, string? Daily, string? Season, long Version);

    private static bool Changed(Typed t)
    {
        var (folder, season) = Parts(t.Pattern);
        return t.Folder != Blank(folder) || t.Season != Blank(season) || t.File != t.Pattern.File || t.Daily != t.Pattern.DailyFile;
    }

    private sealed record TypedSettings(NamingSettingsV1 Settings, bool Renames, bool Illegal, ColonReplacement Colon, string? Custom, string? Specials, MultiEpisodeStyle Multi, long Version);

    private static bool Changed(TypedSettings t) =>
        t.Renames != t.Settings.RenamesFiles || t.Illegal != t.Settings.ReplacesIllegalCharacters || t.Colon != t.Settings.ColonReplacementId
        || t.Custom != Blank(t.Settings.CustomColonReplacement ?? "") || t.Specials != Blank(t.Settings.SpecialsFolder ?? "") || t.Multi != t.Settings.MultiEpisodeStyleId;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var (patterns, settings) = await ReadAsync(c.Ct);
        var wrong = new Dictionary<string, string>();

        var typedSettings = new List<TypedSettings>();
        foreach (var s in settings)
        {
            var p = SettingsPrefix(s.MediaTypeId);
            if (form.GetAll(p + "-version").Count == 0) continue;
            if (!long.TryParse(form.Get(p + "-version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0
                || !Enum.TryParse<ColonReplacement>(form.Get(p + "-colon"), out var colon) || !Enum.IsDefined(colon)
                || !Enum.TryParse<MultiEpisodeStyle>(s.MediaTypeId == MediaType.Series ? form.Get(p + "-multi") : Num((byte)s.MultiEpisodeStyleId), out var multi) || !Enum.IsDefined(multi))
                return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
            var custom = Blank(form.Get(p + "-custom"));
            if (custom is { Length: > 40 }) wrong[p + "-custom"] = "too_long";
            var specials = s.MediaTypeId == MediaType.Series ? Blank(form.Get(p + "-specials")) : null;
            if (specials is { Length: > 100 }) wrong[p + "-specials"] = "too_long";
            typedSettings.Add(new TypedSettings(s, form.Get(p + "-renames") == "1", form.Get(p + "-illegal") == "1", colon, custom, specials, multi, version));
        }

        var typedPatterns = new List<Typed>();
        foreach (var pattern in patterns)
        {
            var p = Prefix(pattern.MediaTypeId, pattern.MediaSubtypeId);
            if (form.GetAll(p + "-version").Count == 0) continue;
            if (!long.TryParse(form.Get(p + "-version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
            var series = pattern.MediaTypeId == MediaType.Series;
            var t = new Typed(pattern, Blank(form.Get(p + "-folder")), form.Get(p + "-file").Trim(), series && pattern.MediaSubtypeId is null ? Blank(form.Get(p + "-daily")) : null, series ? Blank(form.Get(p + "-season")) : null, version);
            if (t.File.Length == 0) wrong[p + "-file"] = "required";
            foreach (var (name, text) in new[] { ("-folder", t.Folder), ("-season", t.Season), ("-file", t.File), ("-daily", t.Daily) })
            {
                if (text is { Length: > 300 }) wrong[p + name] = "too_long";
            }

            if (!wrong.ContainsKey(p + "-file") && Join(t).Length > 500) wrong[p + "-file"] = "too_long";
            typedPatterns.Add(t);
        }

        // Check everything that changed with the backend's own rules before anything is written: a wrong value refuses the whole save.
        var changedSettings = typedSettings.Where(Changed).ToList();
        foreach (var t in changedSettings)
        {
            var type = t.Settings.MediaTypeId;
            var stored = patterns.First(x => x.MediaTypeId == type && x.MediaSubtypeId is null);
            var (folder, season) = Parts(stored);
            var problem = await PreviewAsync(new NamingPreviewParametersV1(type, Blank(folder), stored.File, stored.DailyFile, Blank(season), null, t.Illegal, t.Colon, t.Custom, t.Specials, t.Renames, t.Multi), c.Ct);
            if (problem is null) continue;
            var p = SettingsPrefix(type);
            wrong[p + (problem is "naming_invalid_folder" or "naming_unknown_token" or "too_long" ? "-specials" : "-custom")] = problem;
        }

        var changedPatterns = typedPatterns.Where(Changed).ToList();
        foreach (var t in changedPatterns)
        {
            var p = Prefix(t.Pattern.MediaTypeId, t.Pattern.MediaSubtypeId);
            if (wrong.Keys.Any(k => k.StartsWith(p + "-", StringComparison.Ordinal))) continue;
            var own = settings.First(x => x.MediaTypeId == t.Pattern.MediaTypeId);
            NamingPreviewParametersV1 Ask(string? daily) => new(t.Pattern.MediaTypeId, t.Folder, t.File, daily, t.Season, t.Pattern.MediaSubtypeId, own.ReplacesIllegalCharacters, own.ColonReplacementId, own.CustomColonReplacement, own.SpecialsFolder, own.RenamesFiles, own.MultiEpisodeStyleId);
            var problem = await PreviewAsync(Ask(t.Daily), c.Ct);
            if (problem is null) continue;
            // a problem that stays without the daily file is the pattern's, else the daily file's
            wrong[p + (t.Daily is not null && await PreviewAsync(Ask(null), c.Ct) is null ? "-daily" : "-file")] = problem;
        }

        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));

        try
        {
            foreach (var t in changedPatterns)
            {
                var data = new UpdateNamingPatternDataV1(t.Folder, t.File, t.Version, t.Daily, t.Season);
                if (t.Pattern.MediaSubtypeId is { } subtype) await updateSubtypePattern.ExecuteAsync<UpdateResult>(new NamingSubtypePatternParametersV1(t.Pattern.MediaTypeId, subtype), data, c.Ct);
                else await updatePattern.ExecuteAsync<UpdateResult>(new NamingPatternParametersV1(t.Pattern.MediaTypeId), data, c.Ct);
            }

            foreach (var t in changedSettings)
            {
                await updateSettings.ExecuteAsync<UpdateResult>(new NamingSettingsParametersV1(t.Settings.MediaTypeId),
                    new UpdateNamingSettingsDataV1(t.Illegal, t.Colon, t.Custom, t.Specials, t.Version, t.Renames, t.Multi), c.Ct);
            }
        }
        catch (DataValidationException exception)
        {
            // a page that changed since it was shown (version), or a rule only the save knows (a name that no longer tells releases apart)
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The naming could not be saved.", TextKey: "naming.err." + exception.Code));
        }

        return PageResult.Redirect(Path, "naming.hint.saved", null, new HintAction(RenamePath, "naming.rename_link"));
    }

    private static string Join(Typed t) => string.Join('/', new[] { t.Folder, t.Season, t.File }.Where(x => !string.IsNullOrEmpty(x)));

    private async Task<string?> PreviewAsync(NamingPreviewParametersV1 parameters, CancellationToken ct) =>
        (await preview.ExecuteAsync<NamingPreviewV1>(parameters, ct)).Problem;

    public override void Define(PageBody page)
    {
        page.Title("naming.title").Layout("narrow stack");
        page.Add(SystemViews.SettingsTabs(Path));
        var cards = new List<IComponent>();
        var first = true;
        foreach (var type in _patterns.Select(x => x.MediaTypeId).Distinct())
        {
            // a failed save opens every card, so no error stays hidden
            foreach (var pattern in _patterns.Where(x => x.MediaTypeId == type).OrderBy(x => x.MediaSubtypeId))
            {
                var body = new List<IComponent>();
                PatternFields(body, pattern);
                if (pattern.MediaSubtypeId is null && _settings.FirstOrDefault(x => x.MediaTypeId == type) is { } settings) SettingsFields(body, settings);
                var key = pattern.MediaSubtypeId is { } sub ? "rules.media." + sub.ToString().ToLowerInvariant() : "rules.media." + type.ToString().ToLowerInvariant();
                cards.Add(new FoldCard(key, [.. body]) { Open = first || Form.Entered });
                first = false;
            }
        }

        var children = new List<IComponent>(cards) { new ActionBar(null, null, new Button("common.save", ButtonKind.Primary)) };
        page.Add(new Form(Path, [.. children]));
    }

    private void PatternFields(List<IComponent> body, NamingPatternV1 pattern)
    {
        var type = pattern.MediaTypeId;
        var p = Prefix(type, pattern.MediaSubtypeId);
        var series = type == MediaType.Series;
        var (folder, season) = Parts(pattern);
        body.Add(new HiddenField(p + "-version", Num(pattern.Version)));
        Field(body, p + "-folder", "naming.f.folder", folder, type, pattern.MediaSubtypeId);
        if (series) Field(body, p + "-season", "naming.f.season", season, type, pattern.MediaSubtypeId);
        Field(body, p + "-file", "naming.f.file", pattern.File, type, pattern.MediaSubtypeId, required: true);
        body.Add(new Muted(new Say("naming.example", ("value", pattern.Example))));
        if (series && pattern.MediaSubtypeId is null) Field(body, p + "-daily", "naming.f.daily", pattern.DailyFile ?? "", type, null, air: true);
    }

    private void Field(List<IComponent> body, string name, string labelKey, string value, MediaType type, MediaSubtype? subtype, bool required = false, bool air = false)
    {
        var control = new FormControl(name, labelKey, Form, ControlKind.Text, 300, value).Id("f-" + name).Raw();
        body.Add(required ? control.Required() : control);
        var tokens = air ? new[] { "Title", "Year", "Air Date", "Episode Title", "Quality", "Release Group" } : Tokens[type];
        body.Add(Chips(tokens));
    }

    // the placeholders of a field as small read-only tags
    private static IComponent Chips(string[] tokens) => new Compose((ref Html h) =>
    {
        h.Open(Tag.P); h.Class("muted"u8);
        foreach (var token in tokens) { Badge.OfText(NamingTokens.Display(token)).Write(ref h); h.Gap(); }
        h.Close(Tag.P);
    });

    private void SettingsFields(List<IComponent> body, NamingSettingsV1 s)
    {
        var p = SettingsPrefix(s.MediaTypeId);
        body.Add(new HiddenField(p + "-version", Num(s.Version)));
        body.Add(new FormSwitch(p + "-renames", "naming.f.renames", Form, s.RenamesFiles, "naming.f.renames_hint"));
        body.Add(new FormSwitch(p + "-illegal", "naming.f.illegal", Form, s.ReplacesIllegalCharacters));
        body.Add(new FormSelect(p + "-colon", "naming.f.colon", Form, Colons, Num((byte)s.ColonReplacementId)) { Dropdown = true });
        body.Add(new FormControl(p + "-custom", "naming.f.custom", Form, ControlKind.Text, 40, s.CustomColonReplacement ?? "").Hint("naming.f.custom_hint").Raw());
        if (s.MediaTypeId != MediaType.Series) return;
        body.Add(new FormControl(p + "-specials", "naming.f.specials", Form, ControlKind.Text, 100, s.SpecialsFolder ?? "").Raw());
        body.Add(new FormSelect(p + "-multi", "naming.f.multi", Form, Styles, Num((byte)s.MultiEpisodeStyleId)) { Dropdown = true });
    }
}
