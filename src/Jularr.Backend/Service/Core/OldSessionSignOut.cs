using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Session;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Jularr.Backend.Service.Core
{
    // With base as the one sign-in: signing out on either side ends this host's own session of the browser too, when it still holds one from before.
    public sealed class OldSessionSignOut
    {
        private readonly SqlDatabase _database;
        private readonly IOptionsMonitor<CookieAuthenticationOptions> _cookies;
        private readonly TimeProvider _time;

        internal OldSessionSignOut(SqlDatabase database, IOptionsMonitor<CookieAuthenticationOptions> cookies, TimeProvider time)
        {
            _database = database;
            _cookies = cookies;
            _time = time;
        }

        /// <summary>Revokes the row the request's old cookie names and takes the cookie from the browser. Without such a cookie nothing happens.</summary>
        public async Task EndAsync(HttpContext http, CancellationToken ct)
        {
            var options = _cookies.Get(CookieAuthenticationDefaults.AuthenticationScheme);
            if (string.IsNullOrEmpty(options.CookieManager.GetRequestCookie(http, options.Cookie.Name!)))
            {
                return;
            }

            if (OldSessionCookie.Read(http, options, _time) is { } proof)
            {
                await using var context = new SqlContext(_database);
                await context.BeginAsync(SqlAccessMode.ReadWrite, cancellationToken: ct);
                await new LogicContext(context).RevokeProvenSessionAsync(proof, ct);
                await context.CommitAsync(ct);
            }

            options.CookieManager.DeleteCookie(http, options.Cookie.Name!, options.Cookie.Build(http));
        }
    }
}
