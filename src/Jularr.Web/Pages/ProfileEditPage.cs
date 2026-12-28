using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Admin.Instance.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Service.Admin.Instance.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// The quality profile form, for a new profile (<c>/admin/profiles/new?kind=Movie</c>, without a kind it asks for the media type first) and an existing one (<c>/admin/profiles/{id}</c>): one form, one save. A failed save shows every typed value again with the
/// error. Allowed qualities are a base SortableList: the order of the profile (best first, saved as its quality order) and a switch per quality for what is allowed and "upgrade until" is a choice among them. The score of every custom format is a number in a folded card.
/// What the form does not show (size limits, quality groups, the cut-off and upgrade scores, languages, the switches for sources, codec and size) stays as the profile has it. Called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
[Page(ProfileViews.Profiles + "/{id}", DownloadsPage.Permission, MaxBody = 32768), Budget(Trips = 8)]
public sealed class ProfileEditPage(BaseSessionBridge bridge, ReadAcquisitionProfilesV1 read, ReadInstanceMediaV1 readMedia, ReadCustomFormatsV1 readFormats, CreateAcquisitionProfileV1 create, UpdateAcquisitionProfileV1 update) : Page
{
    // the backend's points of a good and a bad release group for a new profile (its constants are internal)
    private const int GoodGroupScore = 50, BadGroupScore = -50;

    private bool _isNew;
    private AcquisitionMediaKind? _newKind;
    private AcquisitionProfileDetailsV1? _profile;
    private HashSet<string> _enabled = [];
    private List<CustomFormatDetailsV1> _formats = [];
    private SortableList.Result? _sort; // the order and ticks of the last post, shown again

    // "new" or a positive id
    private static bool TryKey(string? key, out bool isNew, out long id)
    {
        id = 0;
        isNew = key == "new";
        return isNew || (long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0);
    }

    internal static AcquisitionMediaKind? ParseKind(string? text) =>
        Enum.TryParse<AcquisitionMediaKind>(text, false, out var kind) && Enum.IsDefined(kind) && !byte.TryParse(text, out _) ? kind : null;

    internal static string KindKey(AcquisitionMediaKind kind) => "rules.media." + kind.ToString().ToLowerInvariant();

    // the media types of one quality list that the instance offers, and those the profile already has
    private static AcquisitionMediaKind[] KindsOf(QualityFamily family, HashSet<string> enabled, AcquisitionMediaKind[] own) =>
        [.. Enum.GetValues<AcquisitionMediaKind>().Where(kind => AcquisitionMediaKinds.Family(kind) == family && (enabled.Contains(kind.ToString()) || own.Contains(kind)))];

    // the qualities in the profile's order; a group takes the place of its qualities
    private static string[] QualityOrder(AcquisitionProfileDetailsV1? profile, QualityFamily family)
    {
        if (profile is null) return [.. ProfileQualities.For(family)];
        var groups = profile.QualityGroups.Where(group => !string.IsNullOrWhiteSpace(group.Name) && group.Qualities.Length > 0).ToArray();
        var grouped = groups.SelectMany(group => group.Qualities).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var available = ProfileQualities.For(family).Where(quality => !grouped.Contains(quality)).Concat(groups.Select(group => group.Key)).ToArray();
        return [.. profile.QualityOrder.Select(quality => groups.FirstOrDefault(group => group.Qualities.Contains(quality, StringComparer.OrdinalIgnoreCase))?.Key ?? quality)
            .Where(available.Contains).Concat(available).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static string QualityLabel(AcquisitionProfileDetailsV1? profile, string quality) => profile?.QualityGroups.FirstOrDefault(group => group.Key == quality)?.Name ?? quality;

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    private async Task<HashSet<string>> EnabledAsync(CancellationToken ct) =>
        [.. (await readMedia.ExecuteAsync<BaseDataList<InstanceMediaDetailsV1>>(new ReadInstanceMediaParametersV1(), ct)).Where(item => item.IsEnabled).Select(item => item.Key)];

    private async Task<List<CustomFormatDetailsV1>> FormatsAsync(CancellationToken ct)
    {
        var all = new List<CustomFormatDetailsV1>();
        for (var page = 1; page <= 50; page++)
        {
            var result = await readFormats.ExecuteAsync<PageResult<CustomFormatDetailsV1>>(new ReadCustomFormatsParametersV1(page, 100), ct);
            all.AddRange(result.Items);
            if (result.Items.Count < result.PageSize) break;
        }

        return all;
    }

    private async Task<AcquisitionProfileDetailsV1?> ProfileAsync(long id, CancellationToken ct)
    {
        try { return (await read.ExecuteAsync<BaseDataList<AcquisitionProfileDetailsV1>>(new ReadAcquisitionProfilesParametersV1(), ct)).FirstOrDefault(item => item.Id == id); }
        catch (SecurityException) { return null; }
    }

    public override async ValueTask Load(PageContext c)
    {
        if (!TryKey(c.Route("id"), out _isNew, out var id)) { c.Fail(Error.NotFound("profile_not_found", "No such profile.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            _enabled = await EnabledAsync(c.Ct);
            if (_isNew) _newKind = ParseKind(c.Query("kind"));
            else
            {
                _profile = await ProfileAsync(id, c.Ct);
                if (_profile is null) { c.Fail(Error.NotFound("profile_not_found", "No such profile.")); return; }
            }

            if (_isNew && _newKind is not null && !_enabled.Contains(_newKind.Value.ToString())) _newKind = null;
            if (_isNew && _newKind is null) return;
            _formats = await FormatsAsync(c.Ct);
        }
        catch (SecurityException) { c.Fail(Error.NotFound("profile_not_found", "No such profile.")); }
    }

    // what the form posts, checked here; the backend checks again (a taken name, a media type with titles, the default of a type)
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!TryKey(c.Route("id"), out var isNew, out var id)) return PageResult.Fail(Error.NotFound("profile_not_found", "No such profile."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        AcquisitionProfileDetailsV1? profile = null;
        AcquisitionMediaKind[] own = [];
        List<CustomFormatDetailsV1> formats;
        HashSet<string> enabled;
        QualityFamily family;
        try
        {
            enabled = await EnabledAsync(c.Ct);
            if (isNew)
            {
                if (ParseKind(c.Query("kind")) is not { } kind) return PageResult.Fail(Error.NotFound("profile_not_found", "No such media type."));
                family = AcquisitionMediaKinds.Family(kind);
            }
            else
            {
                profile = await ProfileAsync(id, c.Ct);
                if (profile is null) return PageResult.Fail(Error.NotFound("profile_not_found", "No such profile."));
                family = profile.QualityFamily;
                own = profile.MediaKinds;
            }

            formats = await FormatsAsync(c.Ct);
        }
        catch (SecurityException) { return PageResult.Fail(Error.NotFound("profile_not_found", "No such profile.")); }

        var wrong = new Dictionary<string, string>();
        var name = form.Get("name").Trim();
        if (name.Length == 0) wrong["name"] = "required"; else if (name.Length > 100) wrong["name"] = "too_long";

        var kindRows = KindsOf(family, enabled, own).Select(kind => new CheckRow(kind.ToString(), KindKey(kind))).ToArray();
        if (!CheckList.TryRead(form, "kinds", kindRows, out var kindValues)) wrong["kinds"] = "invalid";
        else if (kindValues.Count == 0) wrong["kinds"] = "required";
        if (!CheckList.TryRead(form, "default", kindRows, out var defaultValues) || defaultValues.Any(value => !kindValues.Contains(value))) wrong["default"] = "invalid";

        var order = QualityOrder(profile, family);
        var sort = SortableList.Read(form, "qorder", "qshown", "qmove", order);
        _sort = sort;
        var allowed = sort.Shown;
        if (sort.Moved) return PageResult.Again(new Error(ErrorKind.Invalid, "moved", "The order changed.", TextKey: "pedit.moved"));
        if (allowed.Count == 0) return PageResult.Again(new Error(ErrorKind.Invalid, "required", "No quality is allowed.", TextKey: "pedit.err.no_quality"));

        var upgrade = form.Get("upgrade") == "1";
        var cutoff = form.Get("cutoff");
        if (upgrade)
        {
            if (cutoff.Length == 0) wrong["cutoff"] = "required";
            else if (!allowed.Contains(cutoff)) wrong["cutoff"] = "invalid";
        }

        bool Score(string field, out int value)
        {
            var text = form.Get(field).Trim();
            value = 0;
            if (text.Length == 0) return true;
            if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value)) { wrong[field] = "invalid"; return false; }
            if (value is < -1000000 or > 1000000) { wrong[field] = "out_of_range"; return false; }
            return true;
        }

        Score("minscore", out var minimumScore);
        var scores = new List<CustomFormatScoreV1>();
        foreach (var format in formats)
        {
            if (Score("score" + Number(format.Id), out var points) && points != 0) scores.Add(new CustomFormatScoreV1(format.Id, points));
        }

        long? version = null;
        if (!isNew)
        {
            if (!long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var v) || v <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
            version = v;
        }

        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));

        AcquisitionMediaKind[] Kinds(IReadOnlyList<string> values) => [.. values.Select(value => Enum.Parse<AcquisitionMediaKind>(value))];
        var data = new SaveAcquisitionProfileDataV1(name, Kinds(kindValues), Kinds(defaultValues), [.. allowed], upgrade, upgrade ? cutoff : null, profile?.MinimumSizeMb, profile?.MaximumSizeMb, version,
            [.. sort.Order], profile?.QualityGroups, new BaseDataList<CustomFormatScoreV1>(scores), minimumScore, profile?.CutoffFormatScore ?? 0, profile?.MinimumUpgradeFormatScore ?? 1, profile?.LanguageOrder,
            profile?.LanguageFallback ?? LanguageFallbackType.Any, profile?.GoodGroupScore ?? GoodGroupScore,
            profile?.BadGroupScore ?? BadGroupScore, profile?.BlockBadSources ?? true,
            profile?.CodecPreference ?? CodecPreference.Any, profile?.SizePreference ?? SizePreference.Any);
        try
        {
            if (isNew) await create.ExecuteAsync<CreateAcquisitionProfileResultV1>(new CreateAcquisitionProfileParametersV1(), data, c.Ct);
            else await update.ExecuteAsync<UpdateResult>(new AcquisitionProfileParametersV1(id), data, c.Ct);
        }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The profile could not be saved.", TextKey: ProfileViews.ErrorKey(exception.Code)));
        }

        return PageResult.Redirect(ProfilesPage.Path, "pedit.hint.saved");
    }

    public override void Define(PageBody page)
    {
        page.Title(_isNew ? "pedit.new" : "pedit.edit").Back(ProfilesPage.Path).Layout("narrow stack");
        if (_isNew && _newKind is null)
        {
            // the media type first: it decides the list of qualities
            page.Add(new Muted(new Say("pedit.kind_info")));
            var rows = Enum.GetValues<AcquisitionMediaKind>().Where(kind => _enabled.Contains(kind.ToString()))
                .Select(kind => (IComponent)new ListRow(new Lead(Ic.List), new Say(KindKey(kind)), null, []) { Href = ProfileViews.NewFor(kind) }).ToArray();
            page.Add(new Card(null, new RowList(rows)) { Flush = true });
            return;
        }

        var profile = _profile;
        var family = profile?.QualityFamily ?? AcquisitionMediaKinds.Family(_newKind!.Value);
        var own = profile?.MediaKinds ?? [_newKind!.Value];
        var kindRows = KindsOf(family, _enabled, own).Select(kind => new CheckRow(kind.ToString(), KindKey(kind), own.Contains(kind))).ToArray();
        var defaultRows = kindRows.Select(row => row with { On = profile?.DefaultFor.Any(kind => kind.ToString() == row.Value) ?? false }).ToArray();
        var order = _sort?.Order.ToArray() ?? QualityOrder(profile, family);
        var allowed = _sort?.Shown ?? profile?.AllowedQualities ?? ProfileQualities.StartingQualities(family);
        var sortItems = order.Select(quality => new SortItem(quality, null, allowed.Contains(quality, StringComparer.OrdinalIgnoreCase), QualityLabel(profile, quality))).ToArray();
        var upgrade = profile?.UpgradeAllowed ?? ProfileQualities.StartingCutoff(family) is not null;
        var cutoff = profile is null ? ProfileQualities.StartingCutoff(family) : profile.UpgradeCutoffQuality;
        var cutoffChoices = new[] { new Choice("", "pedit.cutoff_none") }.Concat(order.Select(quality => new Choice(quality, "", Text: QualityLabel(profile, quality)))).ToArray();
        var scores = profile?.FormatScores.ToDictionary(score => score.FormatId, score => score.Score) ?? [];

        var children = new List<IComponent>();
        var action = _isNew ? ProfileViews.NewFor(_newKind!.Value) : ProfileViews.Edit(profile!.Id);
        if (profile is not null) children.Add(new HiddenField("version", Number(profile.Version)));
        children.Add(new FormControl("name", "pedit.name", Form, ControlKind.Text, 100, profile?.Name ?? "").Required());
        children.Add(new CheckList("kinds", "pedit.kinds", Form, kindRows));
        children.Add(new CheckList("default", "pedit.default", Form, defaultRows));
        children.Add(new Muted(new Say("pedit.order_info")));
        children.Add(new SortableList("qorder", "qshown", "qmove", "pedit.qualities", sortItems));
        children.Add(new FormSwitch("upgrade", "pedit.upgrade", Form, upgrade));
        children.Add(new FormSelect("cutoff", "pedit.cutoff", Form, cutoffChoices, cutoff ?? "") { Dropdown = true });
        children.Add(new FormControl("minscore", "pedit.min_score", Form, ControlKind.Number, 0, Number(profile?.MinimumFormatScore ?? 0)).Hint("pedit.min_score_hint").Range("-1000000", "1000000"));
        if (_formats.Count > 0)
        {
            var cards = new List<IComponent> { new Muted(new Say("pedit.scores_info")) };
            foreach (var format in _formats)
            {
                cards.Add(new Muted(new Text(format.Name)));
                cards.Add(new FormControl("score" + Number(format.Id), "pedit.score", Form, ControlKind.Number, 0, Number(scores.GetValueOrDefault(format.Id))).LabelHidden().Range("-1000000", "1000000"));
            }

            children.Add(new FoldCard("pedit.scores", [.. cards]) { Open = Form.Entered || Form.Problem is not null });
        }

        var bar = new List<IComponent> { new LinkButton(ProfilesPage.Path, "common.cancel", ButtonKind.Quiet), new Button("common.save", ButtonKind.Primary) };
        if (profile is not null) bar.Insert(0, new LinkButton(ProfileDeletePage.Address(profile.Id), "pedit.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash });
        children.Add(new ActionBar(null, null, [.. bar]));
        page.Add(new Form(action, [.. children]));
    }
}

/// <summary>The question before a profile is deleted (DIALOG-01). It says what uses the profile: titles or open requests keep it from being deleted (no button then), request rules lose it, a profile that is the default of a media type stays. The backend decides again.</summary>
[Page(ProfileViews.Profiles + "/{id}/delete", DownloadsPage.Permission, MaxBody = 1024), Budget(Trips = 5)]
public sealed class ProfileDeletePage(BaseSessionBridge bridge, ReadAcquisitionProfilesV1 read, DeleteAcquisitionProfileV1 delete) : Page
{
    internal static string Address(long id) => ProfileViews.Edit(id) + "/delete";

    private AcquisitionProfileDetailsV1? _profile;

    private async Task<AcquisitionProfileDetailsV1?> ProfileAsync(long id, CancellationToken ct)
    {
        try { return (await read.ExecuteAsync<BaseDataList<AcquisitionProfileDetailsV1>>(new ReadAcquisitionProfilesParametersV1(), ct)).FirstOrDefault(item => item.Id == id); }
        catch (SecurityException) { return null; }
    }

    public override async ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) { c.Fail(Error.NotFound("profile_not_found", "No such profile.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _profile = await ProfileAsync(id, c.Ct);
        if (_profile is null) c.Fail(Error.NotFound("profile_not_found", "No such profile."));
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("profile_not_found", "No such profile."));
        if (!long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await delete.ExecuteAsync<UpdateResult>(new DeleteAcquisitionProfileParametersV1(id, version), default(NoData), c.Ct); }
        catch (DataValidationException exception)
        {
            // titles or open requests use it, it is a default, or it changed since the question was shown
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The profile could not be deleted.", TextKey: ProfileViews.ErrorKey(exception.Code)));
        }

        return PageResult.Redirect(ProfilesPage.Path, "pedit.hint.deleted");
    }

    public override void Define(PageBody page)
    {
        var profile = _profile!;
        var back = ProfileViews.Edit(profile.Id);
        page.Title("pedit.delete").Back(back);
        var reason = profile.WantedCount > 0 ? "pedit.err.profile_has_titles" : profile.OpenRequestCount > 0 ? "pedit.err.profile_has_requests" : profile.DefaultFor.Length > 0 ? "pedit.err.default_required" : null;
        if (reason is not null) { page.Add(new Muted(new Say(reason))); return; }
        IComponent[] question = [new Muted(new Say(profile.RuleCount > 0 ? "pedit.delete_text_rules" : "pedit.delete_text", ("name", profile.Name), ("count", DownloadViews.Number(profile.RuleCount))))];
        page.Title("pedit.delete").AddDialog(new ConfirmDialog("pedit.delete_title", question, "pedit.delete", ProfileDeletePage.Address(profile.Id), back, icon: Ic.Trash, problem: Form.Problem)
        {
            Fields = [new HiddenField("version", profile.Version.ToString(CultureInfo.InvariantCulture))],
            TitleValues = [("name", profile.Name)],
        });
    }
}
