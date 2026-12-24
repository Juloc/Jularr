using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Session;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Jularr.Backend.Service.Core
{
    // Which base person belongs to the old session of this request: the browser holds this host's own password session, its row is valid and not revoked, the
    // account is enabled and "AccountBaseUsers" maps it. Anything else is nobody. It only reads. Not wired yet: joining a person who comes from JulOS to an
    // existing account asks it, once base offers the interface for that.
    public sealed class OldSessionPerson
    {
        private readonly SqlDatabase _database;
        private readonly IOptionsMonitor<CookieAuthenticationOptions> _cookies;
        private readonly TimeProvider _time;

        internal OldSessionPerson(SqlDatabase database, IOptionsMonitor<CookieAuthenticationOptions> cookies, TimeProvider time)
        {
            _database = database;
            _cookies = cookies;
            _time = time;
        }

        public async Task<Guid?> FindAsync(HttpContext http, CancellationToken ct)
        {
            if (OldSessionCookie.Read(http, _cookies.Get(CookieAuthenticationDefaults.AuthenticationScheme), _time) is not { } proof)
            {
                return null;
            }

            await using var context = new SqlContext(_database);
            await context.BeginAsync(SqlAccessMode.ReadOnly, cancellationToken: ct);
            return await new LogicContext(context).FindPersonOfSessionAsync(proof, ct);
        }
    }
}
