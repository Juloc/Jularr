using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Provider.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Service.Admin.Provider.V1;
using Jularr.Backend.Service.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Pages;

/// <summary>
/// Plex connected in three steps (the chief's choice of 2026-12-20, docs/plans/admin-pages.md, row "Media servers"). Every step is a form post to this address; the step shows from <c>?step=</c> (2 and 3 only for a connected server).
/// Step 1: the address and the token (<see cref="SavePlexServerV1"/>, which asks the server and stores it only when it answers), or "Sign in at plex.tv" (<see cref="StartPlexServerPinV1"/> shows the link; "Done, continue" posts the id of the attempt, which is not secret,
/// to <see cref="CompletePlexServerPinV1"/>; the browser's own nonce cookie, set as the service's door sets it, binds the attempt to this browser). Step 2: the libraries people may register for (check list, none checked: any library). Step 3: who may sign in with Plex
/// (<see cref="UpdatePlexSignInV1"/>), which also takes the libraries of step 2. The libraries travel from step 2 to step 3 in one hidden field and are matched with the server's libraries again on the last post.
/// A token and a plex.tv code never travel in an address, a hidden field or a log; the token field shows nothing back. The last step goes back to the media servers with a hint.
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 16384), Budget(Trips = 8)]
public sealed class PlexConnectPage(BaseSessionBridge bridge, ReadPlexServerV1 readPlex, SavePlexServerV1 savePlex, StartPlexServerPinV1 startPin, CompletePlexServerPinV1 completePin,
    ReadPlexSignInV1 readSignIn, UpdatePlexSignInV1 updateSignIn) : Page
{
    public const string Path = MediaServersPage.Path + "/plex";
    private const string PlexAuth = "https://app.plex.tv/auth#";

    private int _step = 1;
    private PlexServerDetailsV1? _plex;
    private PlexSignInV1? _signIn;
    private StartPlexResultV1? _pin;
    private string _typedUrl = "";
    private HashSet<string>? _chosen;

    private async Task ReadAsync(CancellationToken ct, int step)
    {
        _plex = await readPlex.ExecuteAsync<PlexServerDetailsV1>(new PlexServerParametersV1(), ct);
        var connected = _plex.ExternalId is not null;
        _step = connected && step is 2 or 3 ? step : 1;
        if (connected && _step > 1) _signIn = await readSignIn.ExecuteAsync<PlexSignInV1>(new PlexServerParametersV1(), ct);
    }

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        await ReadAsync(c.Ct, c.QueryInt("step") ?? 1);
    }

    private static PageResult Wrong(string field, string code) => PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", new Dictionary<string, string> { [field] = code }));

    private static PageResult Unavailable(ServiceUnavailableException exception) => PageResult.Again(new Error(ErrorKind.Unavailable, exception.Code, "Plex did not answer.", TextKey: "plexconnect.err." + exception.Code));

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var http = c.Request.HttpContext;
        var action = form.Get("do");
        try
        {
            if (action is "save" or "pin")
            {
                var url = form.Get("url").Trim();
                var token = form.Get("token").Trim();
                if (url.Length == 0) return Wrong("url", "required");
                if (url.Length > 500) return Wrong("url", "too_long");
                if (token.Length > 500) return Wrong("token", "too_long");
                if (action == "save")
                {
                    // the stored token is never sent to another server: a changed server needs the token typed again
                    var stored = await readPlex.ExecuteAsync<PlexServerDetailsV1>(new PlexServerParametersV1(), c.Ct);
                    if (token.Length == 0 && !string.IsNullOrEmpty(stored.BaseUrl) && !MediaServersPage.SameServer(url, stored.BaseUrl)) return Wrong("token", "required");
                    var test = await savePlex.ExecuteAsync<PlexServerTestV1>(new PlexServerParametersV1(), new SavePlexServerDataV1(url, token.Length == 0 ? null : token), c.Ct);
                    return PageResult.Redirect(Path + "?step=2", "plexconnect.hint.connected", [("libraries", test.Sections.Length)]);
                }

                // the person signs in at plex.tv: the service keeps the attempt and its key, the page keeps only the link
                var pin = await startPin.ExecuteAsync<StartPlexResultV1>(new PlexServerParametersV1(), new SavePlexServerDataV1(url, null), c.Ct);
                // the browser's nonce binds the attempt to this browser, as the old door sets it (that door also needs ASP.NET's antiforgery, which this host does not have)
                http.Response.Headers.CacheControl = "no-cache, no-store";
                http.Response.Cookies.Append(ServiceApi.AuthenticationNonceCookieName, pin.BrowserNonce, new CookieOptions { HttpOnly = true, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Strict, Path = "/", Expires = pin.ExpiresAt });
                await ReadAsync(c.Ct, 1);
                _step = 1;
                _pin = pin;
                _typedUrl = url;
                return PageResult.Render();
            }

            if (action == "complete")
            {
                if (!Guid.TryParse(form.Get("challenge"), out var challenge)) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
                UpdateResult result;
                try { result = await completePin.ExecuteAsync<UpdateResult>(new CompletePlexParametersV1(challenge), default(NoData), c.Ct); }
                catch (UnauthorizedAccessException) { return PageResult.Redirect(Path, "plexconnect.hint.pin_gone"); }
                if (!result.Success) return PageResult.Redirect(Path, "plexconnect.hint.pin_waiting");
                http.Response.Cookies.Delete(ServiceApi.AuthenticationNonceCookieName, new CookieOptions { Path = "/", Secure = http.Request.IsHttps, HttpOnly = true, SameSite = SameSiteMode.Strict });
                return PageResult.Redirect(Path + "?step=2", "plexconnect.hint.signed_in");
            }

            if (action is "libs" or "final")
            {
                var current = await readSignIn.ExecuteAsync<PlexSignInV1>(new PlexServerParametersV1(), c.Ct);
                if (action == "libs")
                {
                    // the boxes are numbered by the server's own list, which is read again now
                    _chosen = [.. current.SectionKeys.Where((_, i) => form.Get("lib-" + i.ToString(CultureInfo.InvariantCulture)) == "1")];
                    await ReadAsync(c.Ct, 3);
                    return PageResult.Render();
                }

                var wanted = form.Get("libs").Split(',', StringSplitOptions.RemoveEmptyEntries);
                var sections = current.SectionKeys.Where(wanted.Contains).ToArray();
                await updateSignIn.ExecuteAsync<UpdateResult>(new PlexServerParametersV1(), new SavePlexSignInDataV1(form.Get("signin") == "1", form.Get("registration") == "1", form.Get("approval") == "1", sections), c.Ct);
                return PageResult.Redirect(MediaServersPage.Path, "plexconnect.hint.done");
            }
        }
        catch (DataValidationException exception) when (exception.Field is nameof(SavePlexServerDataV1.BaseUrl) or nameof(SavePlexServerDataV1.Token))
        {
            return Wrong(exception.Field == nameof(SavePlexServerDataV1.BaseUrl) ? "url" : "token", exception.Code);
        }
        catch (ServiceUnavailableException exception)
        {
            return Unavailable(exception);
        }

        return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
    }

    private static string StepAddress(int step) => step == 1 ? Path : Path + "?step=" + step.ToString(CultureInfo.InvariantCulture);

    public override void Define(PageBody page)
    {
        page.Title("plexconnect.title").Layout("narrow stack");
        page.Add(new FlowSteps("plexconnect.steps", "s" + _step,
            new FlowStep("s1", "plexconnect.step1", StepAddress(1)), new FlowStep("s2", "plexconnect.step2", StepAddress(2)), new FlowStep("s3", "plexconnect.step3", StepAddress(3))));
        switch (_step)
        {
            case 2: DefineLibraries(page); break;
            case 3: DefineSignIn(page); break;
            default: DefineAddress(page); break;
        }
    }

    private void DefineAddress(PageBody page)
    {
        var plex = _plex!;
        var token = new FormControl("token", "plexconnect.token", Form, ControlKind.Password, 500).Raw().Hints("new-password").Hint(plex.HasSecret ? "plexconnect.token_stored" : "plexconnect.token_missing");
        if (plex.HasSecret) token = token.Placeholder("plexconnect.stored");
        page.Add(new Card("plexconnect.step1", new Muted("plexconnect.step1_hint"),
            new Form(Path,
                new FormControl("url", "plexconnect.url", Form, ControlKind.Text, 500, _typedUrl.Length > 0 ? _typedUrl : plex.BaseUrl ?? "").Raw().Required().Hint("plexconnect.url_hint"),
                token.NoEcho(),
                new Compose((ref Html h) =>
                {
                    new Button("plexconnect.connect", ButtonKind.Primary) { Name = "do", Value = "save" }.Write(ref h);
                    new Button("plexconnect.pin_start", ButtonKind.Quiet) { Name = "do", Value = "pin", NoValidate = true }.Write(ref h);
                    if (plex.ExternalId is not null) new LinkButton(StepAddress(2), "plexconnect.next", ButtonKind.Quiet).Write(ref h);
                }))));
        if (_pin is { } pin && pin.AuthorizationUrl.StartsWith(PlexAuth, StringComparison.Ordinal))
            page.Add(new Card("plexconnect.pin_title", new Muted("plexconnect.pin_hint"),
                new LinkButton(pin.AuthorizationUrl, "plexconnect.pin_open", ButtonKind.Tonal) { NewTab = true },
                new Form(Path, new HiddenField("challenge", pin.AuthChallengePublicId.ToString("D")), new Button("plexconnect.pin_done", ButtonKind.Primary) { Name = "do", Value = "complete" })));
    }

    // the libraries of the server; the ones stored for registration are ticked when nothing was chosen yet
    private void DefineLibraries(PageBody page)
    {
        var signIn = _signIn!;
        var chosen = _chosen ?? [.. signIn.RegistrationSections];
        var boxes = new List<IComponent>();
        for (var i = 0; i < signIn.SectionKeys.Length; i++)
            boxes.Add(new FormCheck("lib-" + i.ToString(CultureInfo.InvariantCulture), "plexconnect.library", Form, chosen.Contains(signIn.SectionKeys[i])) { PlainLabel = signIn.SectionTitles[i] });
        if (boxes.Count == 0) boxes.Add(new Muted("plexconnect.libraries_none"));
        boxes.Add(new Button("plexconnect.next", ButtonKind.Primary) { Name = "do", Value = "libs" });
        page.Add(new Card("plexconnect.step2", new Muted("plexconnect.step2_hint"), new Form(StepAddress(2), [.. boxes])));
    }

    private void DefineSignIn(PageBody page)
    {
        var signIn = _signIn!;
        var chosen = _chosen ?? [.. signIn.RegistrationSections];
        page.Add(new Card("plexconnect.step3", new Muted("plexconnect.step3_hint"),
            new Form(StepAddress(3),
                new FormSwitch("signin", "plexconnect.signin", Form, signIn.SignIn),
                new FormSwitch("registration", "plexconnect.registration", Form, signIn.Registration, "plexconnect.registration_hint"),
                new FormSwitch("approval", "plexconnect.approval", Form, signIn.RegistrationApproval),
                new Muted(chosen.Count == 0 ? "plexconnect.libs_any" : "plexconnect.libs_some"),
                new HiddenField("libs", string.Join(',', signIn.SectionKeys.Where(chosen.Contains))),
                new Compose((ref Html h) =>
                {
                    new Button("common.save", ButtonKind.Primary) { Name = "do", Value = "final" }.Write(ref h);
                    new LinkButton(StepAddress(2), "plexconnect.back", ButtonKind.Quiet).Write(ref h);
                }))));
    }
}
