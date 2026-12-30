using Base.Ui;
using Base.Web;
using Jularr.Backend.Service.Core;
using Microsoft.AspNetCore.Http.Features;

namespace Jularr.Frontend.OneProgram;

// Base's requests (its pages, doors and Jularr's doors beside them) leave the old host's pipeline right after routing: they get base's middleware and
// none of the old one's. What they still share was done before this point, or is done again here, and why:
// - exception handler: stays in front of everything; base answers its own failures, this is the last resort.
// - trusted proxies: the old host has read the forwarded headers by its own list, so they are taken away here. One list, and base can never believe
//   more than it (base on its own also believes this machine and its own setting).
// - HTTPS redirect: in front, the same for both.
// - HSTS: base sets its own.
// - compression, static files, error pages: base has its own; no page with a form token is compressed over HTTPS.
// - rate limiter, cookie sign-in, authorization: base's pages have their own session, rights, form tokens and limits.
// - setup gate, page timings, texts of the old pages: for Razor pages only.
// An old address that only differs in letter case from a new one stays here, so it is led on (OldPageAddresses) before base's page would answer.
public static class BaseRequests
{
    public static void UseBaseRequests(this WebApplication app)
    {
        app.UseRouting();
        app.MapWhen(context => BaseApp.IsBaseRequest(context) && !OldPageAddresses.Leads(context.Request), branch =>
        {
            branch.Use((context, next) =>
            {
                context.Request.Headers.Remove("X-Forwarded-For");
                context.Request.Headers.Remove("X-Forwarded-Proto");
                context.Request.Headers.Remove("X-Forwarded-Host");
                return next(context);
            });
            branch.UseBase();
            branch.Use((context, next) =>
            {
                if (context.Features.Get<IHttpsCompressionFeature>() is { } compression)
                {
                    compression.Mode = HttpsCompressionMode.DoNotCompress;
                }

                if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
                {
                    context.Response.OnStarting(() => AfterWriteAsync(context));
                }

                return next(context);
            });
            branch.UseEndpoints(_ => { });
        });
    }

    // What base's pages ended or removed reaches the old side before the answer leaves: the rows of ended sessions, this browser's old session when it
    // signed out, and the account of a deleted person.
    private static async Task AfterWriteAsync(HttpContext context)
    {
        if (context.Response.StatusCode >= StatusCodes.Status400BadRequest)
        {
            return;
        }

        var accounts = context.RequestServices.GetRequiredService<PersonChangeAccounts>();
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        if (route == "/sign-out")
        {
            await context.RequestServices.GetRequiredService<OldSessionSignOut>().EndAsync(context, CancellationToken.None);
        }
        else if (route == "/people/{id:guid}/delete" && Guid.TryParse(context.Request.RouteValues["id"] as string, out var person)
                 && await context.RequestServices.GetRequiredService<Base.Accounts.UserStore>().FindByIdAsync(person, CancellationToken.None) is null
                 && await accounts.FindAccountAsync(person, CancellationToken.None) is { } account)
        {
            await accounts.BlockAsync(account, CancellationToken.None);
        }

        await accounts.RevokeEndedBaseSessionsAsync(CancellationToken.None);
    }
}
