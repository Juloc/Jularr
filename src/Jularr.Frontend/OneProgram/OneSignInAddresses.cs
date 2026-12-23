using Base.Accounts;
using Base.Service;
using Jularr.Backend.Data.Public.Setup.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Setup.V1;
using Jularr.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Jularr.Frontend.OneProgram;

// With one sign-in, base's, the old host's sign-in addresses lead there, and back to the page that was asked for (a path of this server only). Runs
// behind the old sign-in, for the old pages.
public static class OneSignInAddresses
{
    private const string SignInPath = "/sign-in";

    public static void UseOneSignInAddresses(this WebApplication app) => app.Use(async (context, next) =>
    {
        if (await TargetAsync(context) is { } target)
        {
            context.Response.Redirect(target);
            if (!HttpMethods.IsGet(context.Request.Method)) context.Response.StatusCode = StatusCodes.Status303SeeOther;
            return;
        }

        await next(context);
    });

    private static async Task<string?> TargetAsync(HttpContext context)
    {
        var path = context.Request.Path;
        var authenticated = context.User.Identity?.IsAuthenticated is true;
        var ct = context.RequestAborted;

        // Signed in at base and yet nobody here: no account. Jularr's first owner gets one now; anyone else is shown base's account page, as the old
        // sign-in could only send them back here again.
        var person = !authenticated && Cookies.ReadSession(new AppId(JularrWebHost.AppIdValue), context.Request).Value is not null
            ? await context.RequestServices.GetRequiredService<SessionReader>().ResolveAsync(context.Request, new AppId(JularrWebHost.AppIdValue), ct)
            : null;
        var endpoint = context.GetEndpoint();
        var isPage = endpoint?.Metadata.GetMetadata<PageActionDescriptor>() is not null;
        if (person is not null && isPage && await RequiresOwnerAsync(context)
            && await FirstAdmin.IsAsync(context.RequestServices.GetRequiredService<UserStore>(), person.UserId, ct)
            && await context.RequestServices.GetRequiredService<JularrSetupState>().CreateFirstOwnerAsync(person.UserId, person.UserName, ct) is not null)
        {
            return context.Request.PathBase + path + context.Request.QueryString;
        }

        if (path.Equals("/Account/Login", StringComparison.OrdinalIgnoreCase))
        {
            var back = RequestChecks.LocalOrNull(context.Request.Query["ReturnUrl"]);
            if (back is not null && back.StartsWith("/Account/Login", StringComparison.OrdinalIgnoreCase)) back = null;
            return authenticated ? back ?? "/" : person is not null ? "/account" : back is null ? SignInPath : SignInPath + "?next=" + Uri.EscapeDataString(back);
        }

        if (path.Equals("/Account/Register", StringComparison.OrdinalIgnoreCase)) return "/register";
        if (path.Equals("/Account/ResetPassword", StringComparison.OrdinalIgnoreCase)) return SignInPath;
        if (path.Equals("/Setup", StringComparison.OrdinalIgnoreCase) && await RequiresOwnerAsync(context)) return "/setup";
        return person is not null && isPage && endpoint!.Metadata.GetMetadata<IAllowAnonymous>() is null ? "/account" : null;
    }

    private static async Task<bool> RequiresOwnerAsync(HttpContext context) =>
        (await context.RequestServices.GetRequiredService<ReadSetupV1>().ExecuteAsync<ReadSetupResultV1>(cancellationToken: context.RequestAborted)).RequiresOwner;
}
