using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Base.Accounts;
using Base.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Session;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Session;
using Jularr.Shared;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Jularr.Backend.Service.Core
{
    // Step 1.3a: a browser signed in at the base host (Jularr.Web) is signed in here too. Base's own SessionReader answers whose session the cookie is on every
    // request (it never rotates and never writes a cookie, so the base host stays the only one that renews it); this handler maps that person to the account through
    // "AccountBaseUsers" and gives the same principal the old cookie gives. The old sign-in and its cookie stay (they go in step 1.8).
    internal sealed class BaseSessionHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
        SessionAuthentication authentication, SqlDatabase database, IOptions<AuthenticationOptions> authenticationOptions, TimeProvider time, SessionReader? reader = null)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        // Signing out of this browser leaves base as well, whichever sign-in is in charge: the session behind base's cookie ends and the cookie goes.
        public static async Task SignOutAsync(HttpContext http, CancellationToken ct)
        {
            var reader = http.RequestServices.GetService<SessionReader>();
            var data = http.RequestServices.GetKeyedService<NpgsqlDataSource>(ServiceApi.BaseDataSource);
            if (reader is not null && data is not null)
            {
                try
                {
                    if (await reader.ResolveAsync(http.Request, new AppId(BaseHostIdentity.AppId), ct) is { } who)
                    {
                        await new SessionStore(data).DeleteByIdAsync(who.UserId, who.Id, ct);
                    }
                }
                catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
                {
                    // Base never ran on this database: there is no session to end.
                }
            }

            DeleteCookies(http);
        }

        // Takes base's session cookies from the browser.
        public static void DeleteCookies(HttpContext http)
        {
            var app = new AppId(BaseHostIdentity.AppId);
            var https = http.Request.IsHttps;
            http.Response.Cookies.Delete(Cookies.SessionName(app, https), Cookies.Options(http.Request, TimeSpan.Zero));
            http.Response.Cookies.Delete(Cookies.FramedName(app, https), Cookies.FramedOptions(http.Request, TimeSpan.Zero));
        }

        // Whether the request carries the base host's session cookie (the name follows the app id and http or https).
        public static bool HasCookie(HttpRequest request) => Cookies.ReadSession(new AppId(BaseHostIdentity.AppId), request).Value is not null;

        protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            // Hosts that own their data source (tests) have no reader; the selector never picks this scheme there.
            if (reader is null)
            {
                return AuthenticateResult.Fail("Base sessions are not read by this host.");
            }

            try
            {
                // Unknown, ended or expired, unmapped or disabled (a blocked person looks the same to the reader): the old cookie scheme decides, so a stale base cookie locks nobody out.
                if (await BaseSessionBridge.ResolveAsync(reader, database, authenticationOptions.Value, time, Context, Context.RequestAborted) is not { } principal)
                {
                    return await Context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                }

                await authentication.VerifyAsync(Context, principal, Context.RequestAborted);
                return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
            }
            catch (UnauthorizedAccessException)
            {
                return AuthenticateResult.Fail("The session is unavailable.");
            }
            catch (NpgsqlException)
            {
                // Base's tables are missing or the database does not answer: no session, not a server error.
                return AuthenticateResult.Fail("Base sessions cannot be read.");
            }
        }

        // A page visit without a valid session goes to the old sign-in page, as the cookie scheme does; background requests learn they are signed out.
        protected override Task HandleChallengeAsync(AuthenticationProperties properties) => Context.ChallengeAsync(CookieAuthenticationDefaults.AuthenticationScheme, properties);
    }
}
