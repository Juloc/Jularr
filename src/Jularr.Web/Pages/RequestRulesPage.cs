using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Admin.Instance.V1;
using Jularr.Backend.Data.Admin.Request.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Service.Admin.Instance.V1;
using Jularr.Backend.Service.Admin.Request.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// Request rules: what a person may request and how (limit per period, approval, media, quality profiles). The list shows each rule with how many people use it; one rule is the default and is used by everybody who has none.
/// The editor is <see cref="RequestRuleEditPage"/>, the question before a delete <see cref="RequestRuleDeletePage"/>. The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// A per-person override is not here (it goes to the person's page).
/// </summary>
[Page(Path, DownloadsPage.Permission)]
public sealed class RequestRulesPage(BaseSessionBridge bridge, ReadRequestRulesV1 read) : JularrPage(bridge)
{
    public const string Path = "/admin/requests/rules";
    internal const string New = Path + "/new";

    internal static string Edit(long id) => Path + "/" + id.ToString(CultureInfo.InvariantCulture);

    private IReadOnlyList<RequestRuleDetailsV1> _rules = [];

    public override async ValueTask Load(PageContext c)
    {
        await Loading(c, async () => { _rules = [.. await read.ExecuteAsync<BaseDataList<RequestRuleDetailsV1>>(new ReadRequestRulesParametersV1(), c.Ct)]; });
    }

    public override void Define(PageBody page)
    {
        page.Title("rules.title");
        page.Action(new LinkButton(New, "rules.new", ButtonKind.Primary) { IconName = Ic.Plus });
        var rows = _rules.Select(rule => (IComponent)RuleRow(rule)).ToArray();
        page.Add(new Card(null, new RowList(rows)) { Flush = true });
    }

    private static ListRow RuleRow(RequestRuleDetailsV1 rule)
    {
        var line = new Compose((ref Html h) =>
        {
            if (rule.RequestLimit is { } limit) h.T("rules.limit_per", ("count", DownloadViews.Number(limit)), ("days", DownloadViews.Number(rule.PeriodDays)));
            else h.T("rules.unlimited");
            h.Text(" · ");
            h.T(rule.IsAutomaticApproval ? "rules.automatic" : "rules.manual");
            h.Text(" · ");
            if (rule.AllowedMediaKeys.Length == 0) h.T("rules.media_none");
            for (var i = 0; i < rule.AllowedMediaKeys.Length; i++)
            {
                if (i > 0) h.Text(", ");
                MediaName(ref h, rule.AllowedMediaKeys[i]);
            }

            h.Text(" · ");
            h.T(rule.AccountCount == 1 ? "rules.used_one" : "rules.used", ("count", DownloadViews.Number(rule.AccountCount)));
        });
        var end = rule.IsDefault ? new IComponent[] { new StateChip("rules.default", "ok") } : [];
        return new ListRow(new Lead(Ic.Shield, rule.IsDefault ? "accent" : null), new Text(rule.Name), line, end) { Href = Edit(rule.Id) };
    }

    internal static void MediaName(ref Html h, string key)
    {
        if (h.Texts.Has("rules.media." + key.ToLowerInvariant())) h.T("rules.media." + key.ToLowerInvariant()); else h.Text(key);
    }
}

/// <summary>
/// The rule form, for a new rule (<c>/admin/requests/rules/new</c>) and an existing one (<c>/admin/requests/rules/{id}</c>): one form, one save. A failed save shows what was typed again with the error. The limit left empty is unlimited. The media and the quality profiles are
/// lists of check boxes (base has no multi-select). The default rule stays the default (another rule takes its place by being made the default) and cannot be deleted.
/// </summary>
[Page(RequestRulesPage.Path + "/{id}", DownloadsPage.Permission, MaxBody = 8192), Budget(Trips = 4)]
public sealed class RequestRuleEditPage(BaseSessionBridge bridge, ReadRequestRulesV1 read, ReadInstanceMediaV1 readMedia, ReadAcquisitionProfilesV1 readProfiles, CreateRequestRuleV1 create, UpdateRequestRuleV1 update) : EditPage<RequestRuleDetailsV1>(bridge)
{
    private IReadOnlyList<InstanceMediaDetailsV1> _media = [];
    private IReadOnlyList<AcquisitionProfileDetailsV1> _profiles = [];

    protected override Error NotThere => Error.NotFound("rule_not_found", "No such rule.");

    protected override Refusals Reading => new();

    protected override async ValueTask Read(PageContext c)
    {
        if (!IsNew)
        {
            Item = (await read.ExecuteAsync<BaseDataList<RequestRuleDetailsV1>>(new ReadRequestRulesParametersV1(), c.Ct)).FirstOrDefault(x => x.Id == Key);
            if (Item is null) { c.Fail(Error.NotFound("rule_not_found", "No such rule.")); return; }
        }

        _media = [.. await readMedia.ExecuteAsync<BaseDataList<InstanceMediaDetailsV1>>(new ReadInstanceMediaParametersV1(), c.Ct)];
        // without the Acquisition module there are no quality profiles to choose
        try { _profiles = [.. await readProfiles.ExecuteAsync<BaseDataList<AcquisitionProfileDetailsV1>>(new ReadAcquisitionProfilesParametersV1(), c.Ct)]; }
        catch (System.Security.SecurityException) { _profiles = []; }
    }

    // What the form posts, checked here; the backend checks again (unknown media or profiles, a taken name).
    protected override async ValueTask<PageResult> Save(PageContext c, FormData form)
    {
        var (isNew, id) = (IsNew, Key);
        var wrong = new Dictionary<string, string>();
        var name = form.Get("name").Trim();
        if (name.Length == 0) wrong["name"] = "required"; else if (name.Length > 60) wrong["name"] = "too_long";
        var description = form.Get("description").Trim();
        if (description.Length > 500) wrong["description"] = "too_long";
        int? limit = null;
        if (form.Get("limit").Trim() is { Length: > 0 } limitText)
        {
            if (!int.TryParse(limitText, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) wrong["limit"] = "invalid";
            else if (n is < 1 or > 10000) wrong["limit"] = "out_of_range";
            else limit = n;
        }

        var periodText = form.Get("period").Trim();
        var period = 0;
        if (periodText.Length == 0) wrong["period"] = "required";
        else if (!int.TryParse(periodText, NumberStyles.None, CultureInfo.InvariantCulture, out period)) wrong["period"] = "invalid";
        else if (period is < 1 or > 365) wrong["period"] = "out_of_range";
        if (form.Get("approval") is not ("0" or "1")) wrong["approval"] = "invalid";
        var media = form.GetAll("media").Distinct().Take(50).ToArray();
        if (media.Any(x => x.Length is 0 or > 32)) wrong["media"] = "invalid";
        var profiles = new List<long>();
        foreach (var text in form.GetAll("profiles").Distinct().Take(200))
        {
            if (long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var profile) && profile > 0) profiles.Add(profile); else wrong["profiles"] = "invalid";
        }

        long? version = null;
        if (!isNew)
        {
            if (Version(form) is not { } v) return Unreadable();
            version = v;
        }

        if (wrong.Count > 0) return WrongFields(wrong);

        return await Posting(c, async () =>
        {
            if (isNew)
            {
                var data = new SaveRequestRuleDataV1(name, description.Length == 0 ? null : description, limit, period, form.Get("approval") == "1", media, [.. profiles], form.Get("default") == "1", null);
                await create.ExecuteAsync<CreateRequestRuleResultV1>(new ReadRequestRulesParametersV1(), data, c.Ct);
            }
            else
            {
                // the default stays the default; a rule becomes it by the switch
                var current = (await read.ExecuteAsync<BaseDataList<RequestRuleDetailsV1>>(new ReadRequestRulesParametersV1(), c.Ct)).FirstOrDefault(x => x.Id == id);
                if (current is null) return PageResult.Fail(Error.NotFound("rule_not_found", "No such rule."));
                var data = new SaveRequestRuleDataV1(name, description.Length == 0 ? null : description, limit, period, form.Get("approval") == "1", media, [.. profiles], current.IsDefault || form.Get("default") == "1", version);
                await update.ExecuteAsync<UpdateResult>(new RequestRuleParametersV1(id), data, c.Ct);
            }
            return PageResult.Redirect(RequestRulesPage.Path, "rules.hint.saved");
        }, new() { Invalid = exception => PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The rule could not be saved.", TextKey: "rules.err." + exception.Code)) });
    }

    public override void Define(PageBody page)
    {
        page.Title("rules.rule").Back(RequestRulesPage.Path).Layout("narrow stack");
        var rule = Item;
        var allowed = rule?.AllowedMediaKeys ?? [];
        var mediaRows = _media.Select(item => new CheckRow(item.Key, MediaKeys.Contains(item.Key) ? "rules.media." + item.Key.ToLowerInvariant() : null, rule is null || allowed.Contains(item.Key), MediaKeys.Contains(item.Key) ? null : item.Key)).ToArray();
        var profileRows = _profiles.Select(item => new CheckRow(item.Id.ToString(CultureInfo.InvariantCulture), null, rule?.AcquisitionProfileIds.Contains(item.Id) ?? false, item.Name)).ToArray();
        var children = new List<IComponent>();
        if (rule is not null) children.Add(new HiddenField("version", rule.Version.ToString(CultureInfo.InvariantCulture)));
        children.Add(new FormControl("name", "rules.f.name", Form, ControlKind.Text, 60, rule?.Name ?? "").Required());
        children.Add(new FormControl("description", "rules.f.description", Form, ControlKind.Multiline, 500, rule?.Description ?? ""));
        children.Add(new FormControl("limit", "rules.f.limit", Form, ControlKind.Number, 0, rule?.RequestLimit is { } l ? l.ToString(CultureInfo.InvariantCulture) : rule is null ? "10" : "").Hint("rules.f.limit_hint").Range("1", "10000"));
        children.Add(new FormControl("period", "rules.f.period", Form, ControlKind.Number, 0, (rule?.PeriodDays ?? 30).ToString(CultureInfo.InvariantCulture)).Required().Range("1", "365"));
        children.Add(new FormSelect("approval", "rules.f.approval", Form, [new Choice("0", "rules.manual"), new Choice("1", "rules.automatic")], rule is { IsAutomaticApproval: true } ? "1" : "0") { Dropdown = true });
        children.Add(new CheckList("media", "rules.f.media", Form, mediaRows));
        if (profileRows.Length > 0) children.Add(new CheckList("profiles", "rules.f.profiles", Form, profileRows));
        if (rule is not { IsDefault: true }) children.Add(new FormSwitch("default", "rules.f.default", Form, false, "rules.f.default_hint"));
        var bar = new List<IComponent> { new LinkButton(RequestRulesPage.Path, "common.cancel", ButtonKind.Quiet), new Button("common.save", ButtonKind.Primary) };
        if (rule is { IsDefault: false }) bar.Insert(0, new LinkButton(RequestRuleDeletePage.Address(rule.Id), "rules.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash });
        children.Add(new ActionBar(null, null, [.. bar]));
        page.Add(new Form(IsNew ? RequestRulesPage.New : RequestRulesPage.Edit(Key), [.. children]));
        if (rule is { IsDefault: true }) page.Add(new Muted("rules.default_no_delete"));
    }

    // the categories that have words in the texts; another one shows its key
    internal static readonly HashSet<string> MediaKeys = ["Movie", "Series", "Book", "Anime", "Manga", "LightNovel", "Music", "Game"];
}

/// <summary>The question before a rule is deleted (DIALOG-01): the people who use it fall back to the default rule. The default rule cannot be deleted and the page says so.</summary>
[Page(RequestRulesPage.Path + "/{id}/delete", DownloadsPage.Permission, MaxBody = 1024)]
public sealed class RequestRuleDeletePage(BaseSessionBridge bridge, ReadRequestRulesV1 read, DeleteRequestRuleV1 delete) : DeletePage<RequestRuleDetailsV1>(bridge)
{
    internal static string Address(long id) => RequestRulesPage.Edit(id) + "/delete";

    protected override Error NotThere => Error.NotFound("rule_not_found", "No such rule.");

    protected override Refusals Reading => new();

    // the default rule (the backend refuses it) or a rule that changed since the question was shown
    protected override Refusals Removing => new() { Invalid = exception => PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The rule could not be deleted.", TextKey: "rules.err." + exception.Code)) };

    protected override async ValueTask<RequestRuleDetailsV1?> Read(PageContext c, long id) =>
        (await read.ExecuteAsync<BaseDataList<RequestRuleDetailsV1>>(new ReadRequestRulesParametersV1(), c.Ct)).FirstOrDefault(x => x.Id == id);

    protected override async ValueTask<PageResult> Remove(PageContext c, long id, long version)
    {
        await delete.ExecuteAsync<UpdateResult>(new DeleteRequestRuleParametersV1(id, version), default(NoData), c.Ct);
        return PageResult.Redirect(RequestRulesPage.Path, "rules.hint.deleted");
    }

    public override void Define(PageBody page)
    {
        if (Item.IsDefault)
        {
            page.Title("rules.delete").Back(RequestRulesPage.Edit(Item.Id));
            page.Add(new Muted("rules.default_no_delete"));
            return;
        }

        Ask(page, "rules.delete", new Muted(new Say("rules.delete_text", ("name", Item.Name), ("count", DownloadViews.Number(Item.AccountCount)))), "rules.delete", Address(Item.Id), RequestRulesPage.Edit(Item.Id), Item.Version, Item.Name);
    }
}
