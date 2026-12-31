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
/// Settings area "Name and app sign" (<c>/settings/name</c>): the name the person has in Jularr (requests and lists show it) and the colour of the sign of the installed app, which the manifest and the icon of a phone take
/// (<c>PwaEndpoint</c>). A person without the right <c>profile.self.update</c> sees the name and cannot change it.
/// </summary>
[Page(Path, Permissions.Session, MaxBody = 4096), Budget(Trips = 8)]
public sealed class NameSettingsPage(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, UpdateProfileV1 updateProfile, SavePwaAccentV1 saveSign) : JularrPage(bridge)
{
    public const string Path = "/settings/name";
    private const int MaxName = 100;
    private const string OwnColour = "#8040f7";     // Jularr's own, as the backend has it for a profile without a choice

    private ReadProfileResultV1? _profile;
    private bool _canEdit;

    private async Task<(long ProfileId, bool CanEdit)?> WhoAsync(CancellationToken ct)
    {
        var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: ct);
        return who.ProfileId is { } id ? (id, who.Permissions.Contains("profile.self.update", StringComparer.Ordinal)) : null;
    }

    private Task<ReadProfileResultV1> ProfileAsync(long id, CancellationToken ct) => readProfile.ExecuteAsync<ReadProfileResultV1>(new ReadProfileParametersV1(id), ct);

    public override async ValueTask Load(PageContext c)
    {
        await Loading(c, async () =>
        {
            if (await WhoAsync(c.Ct) is not { } who) { c.Fail(Error.Forbidden("no_account")); return; }
            _canEdit = who.CanEdit;
            _profile = await ProfileAsync(who.ProfileId, c.Ct);
        }, new() { SignedOut = true });
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var wrong = new Dictionary<string, string>();
        var name = form.Get("name").Trim();
        if (name.Length == 0) wrong["name"] = "required";
        else if (name.Length > MaxName) wrong["name"] = "too_long";
        var colour = ColorChoice.Read(form);
        if (colour is null) wrong[ColorChoice.Name] = "invalid";
        if (wrong.Count > 0) return WrongFields(wrong);

        return await Posting(c, async () =>
        {
            if (await WhoAsync(c.Ct) is not { } who) return PageResult.Fail(Error.Forbidden("no_account"));
            if (!who.CanEdit) return PageResult.Fail(Error.Forbidden("forbidden"));
            var current = await ProfileAsync(who.ProfileId, c.Ct);
            var chosen = colour!.Length == 0 ? OwnColour : colour;
            if (name != current.DisplayName)
            {
                // the service takes the whole profile: the languages go back as they are
                var data = new UpdateProfileDataV1
                {
                    DisplayName = name, UiLocaleId = current.UiLocaleId, FirstContentLanguage = current.FirstContentLanguage, SecondContentLanguage = current.SecondContentLanguage,
                    LanguageUsesOriginal = current.LanguageUsesOriginal,
                };
                await updateProfile.ExecuteAsync<UpdateResult>(new UpdateProfileParametersV1(who.ProfileId), data, c.Ct);
            }

            if (!string.Equals(chosen, current.AccentHex ?? OwnColour, StringComparison.OrdinalIgnoreCase))
                await saveSign.ExecuteAsync<UpdateResult>(new SelectProfileParametersV1(who.ProfileId), new SavePwaAccentDataV1(chosen), c.Ct);
            return PageResult.Redirect(Path, "namesign.saved");
        }, new() { SignedOut = true, Invalid = exception => PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The settings could not be saved.", TextKey: "namesign.err.save")) });
    }

    public override void Define(PageBody page)
    {
        page.Title("namesign.title").Back("/settings").Layout("narrow stack");
        var p = _profile!;
        if (!_canEdit)
        {
            page.Add(new Card(null, new RowList(new ListRow(new Lead(Ic.User), new Say("namesign.f.name"), new Text(p.DisplayName)))) { Flush = true });
            page.Add(new Muted(new Say("languages.read_only")));
            return;
        }

        var colour = p.AccentHex is { } own && !string.Equals(own, OwnColour, StringComparison.OrdinalIgnoreCase) ? own.ToLowerInvariant() : "";
        page.Add(new Card(null, new Form(Path,
            new FormControl("name", "namesign.f.name", Form, ControlKind.Text, MaxName, p.DisplayName).Required().Hint("namesign.f.name_hint"),
            new ColorChoice("namesign.f.colour", "namesign.f.colour_hint", Form, colour) { Apart = true },
            new ActionBar(null, null, new Button("common.save", ButtonKind.Primary)))));
    }
}
