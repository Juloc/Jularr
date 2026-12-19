using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Base.Accounts;
using Base.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Account;
using Jularr.Backend.Data.Logic.Session;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Session;
using Jularr.Shared;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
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
                var who = await reader.ResolveAsync(Request, new AppId(BaseHostIdentity.AppId), Context.RequestAborted);
                if (who is null)
                {
                    // Unknown, ended or expired (a blocked person looks the same to the reader): the old cookie scheme decides, so a stale base cookie locks nobody out.
                    return await Context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                }

                var expiresAt = time.GetUtcNow().UtcDateTime.AddHours(authenticationOptions.Value.SessionLifetimeHours);
                BaseSessionData? row;
                await using (var transaction = new SqlContext(database))
                {
                    await transaction.BeginAsync(SqlAccessMode.ReadWrite, cancellationToken: Context.RequestAborted);
                    row = await new LogicContext(transaction).EnsureBaseSessionAsync(new BaseSessionParameters(who.UserId, who.Id, expiresAt), Context.RequestAborted);
                    if (row is not null)
                    {
                        await new LogicContext(transaction).RevokeStaleBaseSessionsAsync(new AccountParameters(row.AccountId), Context.RequestAborted);
                    }

                    await transaction.CommitAsync(Context.RequestAborted);
                }

                // An unmapped person (or a disabled account or revoked row): never another account; the old cookie scheme decides.
                if (row is null)
                {
                    return await Context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                }

                var principal = new ClaimsPrincipal(new ClaimsIdentity([
                    new Claim(ClaimTypes.NameIdentifier, row.AccountId.ToString(CultureInfo.InvariantCulture)),
                    new Claim(ServiceGate.SessionClaimType, row.PublicId.ToString("D")),
                    new Claim(ServiceGate.SessionRevisionClaimType, row.RotationRevision.ToString(CultureInfo.InvariantCulture))], ServiceApi.BaseSessionScheme));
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
