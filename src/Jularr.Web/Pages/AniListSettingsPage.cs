using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.User.AniList.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.AniList.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The person's own AniList account (a settings area, "Medien"): not connected, a link that opens AniList and a form for the code its PIN page shows; connected, who it is, the problem of an expired or failed sign-in, the switch that sends progress out,
/// and a way to disconnect that asks first (<see cref="AniListDisconnectPage"/>). Everything goes through the backend's services as the account the base person maps to (<see cref="BaseSessionBridge"/>); a person with no account gets "no account", and a module or right that is off
/// shows an empty state. The code and the token are never put into an address or a log: the code is a password field that is not written back.
/// </summary>
// four trips: the mapped account, then the connection
[Page(Path, Permissions.Session, MaxBody = 8192), Budget(Trips = 4)]
public sealed class AniListSettingsPage(BaseSessionBridge bridge, ReadAniListConnectionV1 read, ConnectAniListV1 connect, UpdateAniListPushV1 push) : Page
{
    public const string Path = "/settings/anilist";

    private AniListConnectionV1? _account;

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _account = await read.ExecuteAsync<AniListConnectionV1>(new AniListParametersV1(), c.Ct); }
        catch (SecurityException) { /* the module or the right is off: the empty state says so */ }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var what = form.Get("do");
        if (what is not ("connect" or "push")) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        var code = form.Get("code").Trim();
        if (what == "connect" && code.Length == 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", new Dictionary<string, string> { ["code"] = "required" }));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            if (what == "connect") await connect.ExecuteAsync<UpdateResult>(new AniListParametersV1(), new ConnectAniListDataV1(code), c.Ct);
            else await push.ExecuteAsync<UpdateResult>(new AniListParametersV1(), new UpdateAniListPushDataV1(form.Get("push") == "1"), c.Ct);
        }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden()); }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }
        catch (ServiceUnavailableException exception) { return PageResult.Again(Problem(exception.Code, ErrorKind.Unavailable)); }
        catch (DataValidationException exception) { return PageResult.Again(Problem(exception.Code, ErrorKind.Invalid)); }
        return PageResult.Redirect(Path, what == "connect" ? "anilist.hint.connected" : "anilist.hint.saved");
    }

    // the words of AniList's own failures; a code without words shows "went wrong"
    internal static Error Problem(string code, ErrorKind kind) => new(kind, code, "AniList could not be used.", TextKey: "anilist.err." + code);

    /// <summary>The address that opens AniList's page for a person to sign in, only when it is an https address; anything else is not offered.</summary>
    internal static bool IsSafe(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    public override void Define(PageBody page)
    {
        page.Title("anilist.title").Back("/settings").Layout("narrow stack");
        if (_account is not { } account) { page.Add(new EmptyState(Ic.Link, "anilist.off", "anilist.off_text")); return; }
        if (!account.IsConnected)
        {
            if (!account.IsConfigured) { page.Add(new EmptyState(Ic.Link, "anilist.not_set_up", "anilist.not_set_up_text")); return; }
            var children = new List<IComponent>();
            if (IsSafe(account.AuthorizationUrl)) children.Add(new LinkButton(account.AuthorizationUrl!, "anilist.open", ButtonKind.Quiet) { IconName = Ic.External, NewTab = true });
            children.Add(new Muted("anilist.code_help"));
            children.Add(new Form(Path,
                new HiddenField("do", "connect"),
                new FormControl("code", "anilist.code", Form, ControlKind.Password, 4096).Required().Hints("off").NoEcho(),
                new ActionBar(null, null, new Button("anilist.connect", ButtonKind.Primary))));
            page.Add(new Card(null, [.. children]));
            return;
        }

        var problem = account.IsExpired ? "anilist_token_expired" : account.FailureCode;
        var items = new List<IComponent> { new Say("anilist.connected", ("name", account.ViewerName ?? "")) };
        if (problem is not null) items.Add(Notice.Warn(new Compose((ref Html h) => h.T(h.Texts.Has("anilist.err." + problem) ? "anilist.err." + problem : "err.failed"))));
        items.Add(new Form(Path,
            new HiddenField("do", "push"),
            new FormSwitch("push", "anilist.push", Form, account.IsPushEnabled),
            new ActionBar(null, null, new LinkButton(AniListDisconnectPage.Path, "anilist.disconnect", ButtonKind.QuietDanger) { IconName = Ic.X }, new Button("common.save", ButtonKind.Primary))));
        page.Add(new Card(null, [.. items]));
    }
}

/// <summary>The question before AniList is disconnected: progress stops going out, progress in Jularr stays. A get only asks; the post runs <see cref="DisconnectAniListV1"/>.</summary>
[Page(Path, Permissions.Session, MaxBody = 1024), Budget(Trips = 4)]
public sealed class AniListDisconnectPage(BaseSessionBridge bridge, DisconnectAniListV1 disconnect) : Page
{
    public const string Path = AniListSettingsPage.Path + "/disconnect";

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) c.Fail(Error.Forbidden("no_account"));
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await disconnect.ExecuteAsync<UpdateResult>(new AniListParametersV1(), default(NoData), c.Ct); }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden()); }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }
        return PageResult.Redirect(AniListSettingsPage.Path, "anilist.hint.disconnected");
    }

    public override void Define(PageBody page) =>
        page.Title("anilist.disconnect").AddDialog(new ConfirmDialog("anilist.disconnect_title", [new Muted("anilist.disconnect_text")], "anilist.disconnect", Path, AniListSettingsPage.Path, icon: Ic.X, problem: Form.Problem));
}
