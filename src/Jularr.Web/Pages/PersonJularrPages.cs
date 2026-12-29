using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Account.V1;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Admin.Request.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Service.Admin.Account.V1;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Service.Admin.Request.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// What Jularr keeps about one person, read for base's person page and for the form (<see cref="PersonJularrPage"/>): the account the person maps to, its flags, the blocked media of its profile and its request rule.
/// Read as the account the base admin maps to (<see cref="BaseSessionBridge"/>); the rule is null when the Requests module is off.
/// </summary>
internal sealed record PersonJularr(AccountDetailsV1 Account, IReadOnlyList<ProfileMediaAccessV1> Media, AccountRequestRuleV1? Rule)
{
    public static async Task<PersonJularr> ReadAsync(long accountId, ReadAccountV1 account, ReadProfileMediaAccessV1 media, ReadAccountRequestRuleV1 rule, CancellationToken ct)
    {
        var details = await account.ExecuteAsync<AccountDetailsV1>(new AccountParametersV1(accountId), ct);
        var access = (await media.ExecuteAsync<BaseDataList<ProfileMediaAccessV1>>(new AccountProfileMediaParametersV1(accountId), ct)).ToArray();
        AccountRequestRuleV1? own = null;
        try { own = await rule.ExecuteAsync<AccountRequestRuleV1>(new AccountRequestRuleParametersV1(accountId), ct); }
        catch (System.Security.SecurityException) { /* the Requests module is off */ }
        return new PersonJularr(details, access, own);
    }

    // a media key with words in the texts, else the key itself
    public static CheckRow Row(string key, bool on) =>
        RequestRuleEditPage.MediaKeys.Contains(key) ? new CheckRow(key, "rules.media." + key.ToLowerInvariant(), on) : new CheckRow(key, null, on, key);
}

/// <summary>
/// Jularr's card on base's person page <c>/people/{id}</c> (<see cref="IPersonCard"/>; the owner's decision of 2026-12-20: people come from base, the old Accounts and Request users pages go): the request rule (or the person's own limits),
/// the blocked media types, the transcoding priority and whether the person may confirm source checks or download to devices, with "Edit" to <see cref="PersonJularrPage"/>. A person with no Jularr account gets one line that says so.
/// </summary>
public sealed class PersonJularrCard(BaseSessionBridge bridge, PersonChangeAccounts accounts, ReadAccountV1 account, ReadProfileMediaAccessV1 media, ReadAccountRequestRuleV1 rule) : IPersonCard
{
    public async ValueTask<IComponent?> LoadAsync(PageContext c, Guid personId)
    {
        if (await accounts.FindAccountAsync(personId, c.Ct) is not { } accountId) return new Card("person.card", new Muted("person.no_account"));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return null;
        PersonJularr data;
        // someone who may see base's people but whose Jularr account may not read accounts sees no card, never an error
        try { data = await PersonJularr.ReadAsync(accountId, account, media, rule, c.Ct); }
        catch (System.Security.SecurityException) { return null; }
        var facts = new List<(string, IComponent)>();
        if (data.Rule is { } own) facts.Add(("person.rule", new Compose((ref Html h) => RuleText(ref h, own))));
        facts.Add(("person.blocked", new Compose((ref Html h) =>
        {
            var blocked = data.Media.Where(x => x.IsBlocked).ToArray();
            if (blocked.Length == 0) { h.T("person.blocked_none"); return; }
            for (var i = 0; i < blocked.Length; i++) { if (i > 0) h.Text(", "); RequestRulesPage.MediaName(ref h, blocked[i].Key); }
        })));
        facts.Add(("person.priority", new T(data.Account.TranscodingPriority ? "person.yes" : "person.no")));
        facts.Add(("person.confirm", new T(data.Account.MayConfirmSources ? "person.yes" : "person.no")));
        facts.Add(("person.download", new T(data.Account.MayDownload ? "person.yes" : "person.no")));
        return new Card("person.card", new Facts([.. facts]), new LinkButton(PersonJularrPage.Address(personId), "person.edit", ButtonKind.Outline) { IconName = Ic.Edit });
    }

    private static void RuleText(ref Html h, AccountRequestRuleV1 rule)
    {
        if (rule.IsOverridden)
        {
            h.T("person.rule_own"); h.Text(": ");
            if (rule.RequestLimit is { } limit) h.T("rules.limit_per", ("count", DownloadViews.Number(limit)), ("days", DownloadViews.Number(rule.PeriodDays)));
            else h.T("rules.unlimited");
            return;
        }

        h.Text(rule.RequestRuleName);
        if (rule.IsInherited) { h.Text(" · "); h.T("person.rule_default"); }
    }
}

/// <summary>
/// The form of Jularr's card, <c>/admin/people/{id}/jularr</c>: one form, one save. The rule (the default, or one chosen), "own limits" with limit, period, approval, media and quality profiles shown only while it is on (<see cref="ShownWhen"/>),
/// the blocked media types, the transcoding priority, source checks and downloads. The account's name, role and state are base's and are not written (UpdateAccountFlagsV1 sets only these switches). A failed save shows what was typed.
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 8192), Budget(Trips = 10)]
public sealed class PersonJularrPage(BaseSessionBridge bridge, PersonChangeAccounts accounts, ReadAccountV1 account, ReadProfileMediaAccessV1 media, ReadAccountRequestRuleV1 rule, ReadRequestRulesV1 rules,
    ReadAcquisitionProfilesV1 profiles, UpdateAccountFlagsV1 updateFlags, UpdateProfileMediaAccessV1 updateMedia, SaveAccountRequestRuleV1 saveRule) : Page
{
    public const string Path = "/admin/people/{id:guid}/jularr";

    public static string Address(Guid person) => "/admin/people/" + person.ToString("D", CultureInfo.InvariantCulture) + "/jularr";

    private Guid _person;
    private PersonJularr? _data;
    private IReadOnlyList<RequestRuleDetailsV1> _rules = [];
    private IReadOnlyList<AcquisitionProfileDetailsV1> _profiles = [];

    private static Error NoAccount => Error.NotFound("no_account", "This person has no Jularr account.");

    private async Task<bool> ReadAsync(PageContext c)
    {
        _person = c.RouteGuid("id") ?? Guid.Empty;
        if (await accounts.FindAccountAsync(_person, c.Ct) is not { } accountId) return false;
        _data = await PersonJularr.ReadAsync(accountId, account, media, rule, c.Ct);
        if (_data.Rule is not null)
        {
            _rules = [.. await rules.ExecuteAsync<BaseDataList<RequestRuleDetailsV1>>(new ReadRequestRulesParametersV1(), c.Ct)];
            try { _profiles = [.. await profiles.ExecuteAsync<BaseDataList<AcquisitionProfileDetailsV1>>(new ReadAcquisitionProfilesParametersV1(), c.Ct)]; }
            catch (System.Security.SecurityException) { _profiles = []; }
        }

        return true;
    }

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        if (!await ReadAsync(c)) c.Fail(NoAccount);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        if (!await ReadAsync(c)) return PageResult.Fail(NoAccount);
        var data = _data!;
        var wrong = new Dictionary<string, string>();
        var blocked = form.GetAll("blocked").Distinct().ToArray();
        if (blocked.Any(key => data.Media.All(x => x.Key != key))) wrong["blocked"] = "invalid";

        SaveAccountRequestRuleDataV1? ruleData = null;
        if (data.Rule is { } current)
        {
            long? ruleId = null;
            if (form.Get("rule") is { Length: > 0 } ruleText && ruleText != "default")
            {
                if (long.TryParse(ruleText, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && _rules.Any(x => x.Id == id)) ruleId = id; else wrong["rule"] = "invalid";
            }

            var own = form.Get("override") == "1";
            // the own limits are read only while they are on; a hidden block's fields are posted too and are ignored then
            int? limit = current.RequestLimit;
            var period = current.PeriodDays;
            var approval = current.IsAutomaticApproval;
            string[] mediaKeys = current.AllowedMediaKeys;
            long[] profileIds = current.AcquisitionProfileIds;
            if (own)
            {
                limit = null;
                if (form.Get("limit").Trim() is { Length: > 0 } limitText)
                {
                    if (!int.TryParse(limitText, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n is < 1 or > 10000) wrong["limit"] = "out_of_range"; else limit = n;
                }

                if (!int.TryParse(form.Get("period").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out period) || period is < 1 or > 365) wrong["period"] = "out_of_range";
                approval = form.Get("approval") == "1";
                mediaKeys = [.. form.GetAll("media").Distinct().Take(50)];
                if (mediaKeys.Any(x => x.Length is 0 or > 32)) wrong["media"] = "invalid";
                var chosen = new List<long>();
                foreach (var text in form.GetAll("profiles").Distinct().Take(200))
                {
                    if (long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var p) && p > 0) chosen.Add(p); else wrong["profiles"] = "invalid";
                }

                profileIds = [.. chosen];
            }

            ruleData = new SaveAccountRequestRuleDataV1(ruleId, own, limit, period, approval, mediaKeys, profileIds);
        }

        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));
        var a = data.Account;
        try
        {
            // only the switches: name, role and state are base's and are not written, so a block or role change by another admin in between stays
            await updateFlags.ExecuteAsync<UpdateResult>(new AccountParametersV1(a.Id), new UpdateAccountFlagsDataV1(form.Get("confirm") == "1", form.Get("priority") == "1", form.Get("download") == "1"), c.Ct);
            if (data.Media.Count > 0)
                await updateMedia.ExecuteAsync<UpdateResult>(new ProfileMediaAccessParametersV1(data.Media[0].ProfileId), new UpdateProfileMediaAccessDataV1(blocked), c.Ct);
            if (ruleData is not null) await saveRule.ExecuteAsync<UpdateResult>(new AccountRequestRuleParametersV1(a.Id), ruleData, c.Ct);
        }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The settings could not be saved.", TextKey: "rules.err." + exception.Code));
        }

        return PageResult.Redirect("/people/" + _person.ToString("D", CultureInfo.InvariantCulture), "person.hint.saved");
    }

    public override void Define(PageBody page)
    {
        var data = _data!;
        var back = "/people/" + _person.ToString("D", CultureInfo.InvariantCulture);
        page.Title("person.card").Back(back).Layout("narrow stack");
        var children = new List<IComponent> { new ProblemNotice(Form.Problem) };
        if (data.Rule is { } own)
        {
            var choices = new List<Choice> { new("default", "person.rule_default") };
            choices.AddRange(_rules.Where(x => !x.IsDefault).Select(x => new Choice(x.Id.ToString(CultureInfo.InvariantCulture), "", Text: x.Name)));
            children.Add(new FormSelect("rule", "person.rule", Form, [.. choices], own.IsInherited ? "default" : own.RequestRuleId.ToString(CultureInfo.InvariantCulture)) { Dropdown = true });
            children.Add(new FormSwitch("override", "person.rule_own", Form, own.IsOverridden, "person.rule_own_hint"));
            var ownFields = new List<IComponent>
            {
                new FormControl("limit", "rules.f.limit", Form, ControlKind.Number, 0, own.RequestLimit is { } l ? l.ToString(CultureInfo.InvariantCulture) : "").Hint("rules.f.limit_hint").Range("1", "10000"),
                new FormControl("period", "rules.f.period", Form, ControlKind.Number, 0, own.PeriodDays.ToString(CultureInfo.InvariantCulture)).Range("1", "365"),
                new FormSelect("approval", "rules.f.approval", Form, [new Choice("0", "rules.manual"), new Choice("1", "rules.automatic")], own.IsAutomaticApproval ? "1" : "0") { Dropdown = true },
                new CheckList("media", "rules.f.media", Form, [.. data.Media.Select(x => PersonJularr.Row(x.Key, own.AllowedMediaKeys.Contains(x.Key)))]),
            };
            if (_profiles.Count > 0)
                ownFields.Add(new CheckList("profiles", "rules.f.profiles", Form, [.. _profiles.Select(x => new CheckRow(x.Id.ToString(CultureInfo.InvariantCulture), null, own.AcquisitionProfileIds.Contains(x.Id), x.Name))]));
            children.Add(new ShownWhen(Form, "override", ["1"], [.. ownFields]));
        }

        if (data.Media.Count > 0) children.Add(new CheckList("blocked", "person.blocked", Form, [.. data.Media.Select(x => PersonJularr.Row(x.Key, x.IsBlocked))]));
        children.Add(new FormSwitch("priority", "person.priority", Form, data.Account.TranscodingPriority, "person.priority_hint"));
        children.Add(new FormSwitch("confirm", "person.confirm", Form, data.Account.MayConfirmSources, "person.confirm_hint"));
        children.Add(new FormSwitch("download", "person.download", Form, data.Account.MayDownload, "person.download_hint"));
        children.Add(new ActionBar(null, null, new LinkButton(back, "common.cancel", ButtonKind.Quiet), new Button("common.save", ButtonKind.Primary)));
        page.Add(new Form(Address(_person), [.. children]));
    }
}
