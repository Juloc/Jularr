using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Profile.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// Settings area "Languages and media" (<c>/settings/languages</c>): the first and second content language, whether the original language comes last, and the media types the person hides from their lists. It reads and saves the same data as the old Settings page
/// (<see cref="UpdateProfileV1"/>, <see cref="UpdateProfileMediaV1"/>) as the account the base admin maps to (<see cref="BaseSessionBridge"/>). A person without the right <c>profile.self.update</c> sees the values and cannot change them.
/// The profile's name and interface language are not here; the update posts back the current ones unchanged.
/// </summary>
[Page(Path, Permissions.Session, MaxBody = 4096), Budget(Trips = 6)]
public sealed class LanguageSettingsPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, UpdateProfileV1 updateProfile, ReadProfileMediaV1 readMedia, UpdateProfileMediaV1 updateMedia) : Page
{
    public const string Path = "/settings/languages";

    private ReadProfileResultV1? _profile;
    private IReadOnlyList<ProfileMediaV1> _media = [];
    private bool _canEdit;

    // the profile of the signed-in account and whether it may change it
    private async Task<(long ProfileId, bool CanEdit)?> WhoAsync(CancellationToken ct)
    {
        var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: ct);
        return who.ProfileId is { } id ? (id, who.Permissions.Contains("profile.self.update", StringComparer.Ordinal)) : null;
    }

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            if (await WhoAsync(c.Ct) is not { } who) { c.Fail(Error.Forbidden("no_account")); return; }
            _canEdit = who.CanEdit;
            _profile = await readProfile.ExecuteAsync<ReadProfileResultV1>(new ReadProfileParametersV1(who.ProfileId), c.Ct);
            try { _media = [.. await readMedia.ExecuteAsync<BaseDataList<ProfileMediaV1>>(new ReadProfileParametersV1(who.ProfileId), c.Ct)]; }
            catch (SecurityException) { _media = []; }
        }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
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
        var hidden = form.GetAll("hidden").Distinct().Take(50).ToArray();
        if (hidden.Any(x => x.Length is 0 or > 32)) wrong["hidden"] = "invalid";
        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));

        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            if (await WhoAsync(c.Ct) is not { } who) return PageResult.Fail(Error.Forbidden("no_account"));
            if (!who.CanEdit) return PageResult.Fail(Error.Forbidden("forbidden"));
            var current = await readProfile.ExecuteAsync<ReadProfileResultV1>(new ReadProfileParametersV1(who.ProfileId), c.Ct);
            var data = new UpdateProfileDataV1 { DisplayName = current.DisplayName, UiLocaleId = current.UiLocaleId, FirstContentLanguage = first, SecondContentLanguage = second, LanguageUsesOriginal = form.Get("original") == "1" };
            await updateProfile.ExecuteAsync<UpdateResult>(new UpdateProfileParametersV1(who.ProfileId), data, c.Ct);
            // the hidden media types are the ticked ones; without any media list there is nothing to save
            if (form.Get("has_media") == "1") await updateMedia.ExecuteAsync<UpdateResult>(new UpdateProfileParametersV1(who.ProfileId), new UpdateProfileMediaDataV1(hidden), c.Ct);
        }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The settings could not be saved.", TextKey: "languages.err.save"));
        }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }

        return PageResult.Redirect(Path, "languages.hint.saved");
    }

    public override void Define(PageBody page)
    {
        page.Title("languages.title").Layout("narrow stack");
        var p = _profile!;
        if (!_canEdit)
        {
            string Name(string? code) => code is null ? "" : LanguageLabel.Name(code) ?? code;
            var rows = new List<IComponent>
            {
                new ListRow(new Lead(Ic.Globe), new Say("languages.f.first"), new Text(Name(p.FirstContentLanguage))),
                new ListRow(new Lead(Ic.Globe), new Say("languages.f.second"), new Text(Name(p.SecondContentLanguage))),
                new ListRow(new Lead(Ic.Globe), new Say("languages.f.original"), new Say(p.LanguageUsesOriginal ? "languages.yes" : "languages.no")),
            };
            page.Add(new Card(null, new RowList([.. rows])) { Flush = true });
            page.Add(new Muted(new Say("languages.read_only")));
            return;
        }

        var children = new List<IComponent>
        {
            new FormSelect("first", "languages.f.first", Form, PlaybackSettingsPage.LanguageChoices(p.FirstContentLanguage, "languages.none"), p.FirstContentLanguage ?? "") { Dropdown = true },
            new FormSelect("second", "languages.f.second", Form, PlaybackSettingsPage.LanguageChoices(p.SecondContentLanguage, "languages.none"), p.SecondContentLanguage ?? "") { Dropdown = true },
            new FormSwitch("original", "languages.f.original", Form, p.LanguageUsesOriginal, "languages.f.original_hint"),
        };
        if (_media.Count > 0)
        {
            children.Add(new HiddenField("has_media", "1"));
            children.Add(new CheckList("hidden", "languages.f.hidden", Form, [.. _media.Select(item => new CheckRow(item.Key, RequestRuleEditPage.MediaKeys.Contains(item.Key) ? "rules.media." + item.Key.ToLowerInvariant() : null, item.IsHidden, RequestRuleEditPage.MediaKeys.Contains(item.Key) ? null : item.Key))]));
        }

        children.Add(new ActionBar(null, null, new Button("common.save", ButtonKind.Primary)));
        page.Add(new Card(null, new Form(Path, [.. children])));
    }
}
