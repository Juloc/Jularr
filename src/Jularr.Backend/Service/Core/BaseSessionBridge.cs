using System.Globalization;
using System.Security.Claims;
using Base.Accounts;
using Base.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Account;
using Jularr.Backend.Data.Logic.Session;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Session;
using Jularr.Shared;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Jularr.Backend.Service.Core
{
    // The one place that turns a base session into the old host's account session (step 1.3a): the old host's handler uses it, and so does a page of Jularr.Web that calls the
    // backend's services (stage 2). The person is the account that "AccountBaseUsers" maps the base person to, with that account's own role: a base admin mapped to the old owner has
    // the owner's rights, anyone else the rights of their account. Unmapped, disabled or ended: nobody, never another account.
    // Always used as `await using var scope = await bridge.EnterAsync(...)`: disposing restores HttpContext.User. This class goes away in stage 3, when the backend reads the caller
    // from an abstraction instead of HttpContext.User.
    public sealed class BaseSessionBridge
    {
        private readonly SessionReader? _reader;
        private readonly SessionAuthentication _authentication;
        private readonly SqlDatabase _database;
        private readonly AuthenticationOptions _options;
        private readonly TimeProvider _time;

        internal BaseSessionBridge(SessionReader? reader, SessionAuthentication authentication, SqlDatabase database, AuthenticationOptions options, TimeProvider time)
        {
            _reader = reader;
            _authentication = authentication;
            _database = database;
            _options = options;
            _time = time;
        }

        internal static async Task<ClaimsPrincipal?> ResolveAsync(SessionReader reader, SqlDatabase database, AuthenticationOptions options, TimeProvider time, HttpContext http, CancellationToken ct)
        {
            var who = await reader.ResolveAsync(http.Request, new AppId(BaseHostIdentity.AppId), ct);
            if (who is null)
            {
                return null;
            }

            var expiresAt = time.GetUtcNow().UtcDateTime.AddHours(options.SessionLifetimeHours);
            var parameters = new BaseSessionParameters(who.UserId, who.Id, expiresAt);
            BaseSessionData? row;
            await using (var read = new SqlContext(database))
            {
                await read.BeginAsync(SqlAccessMode.ReadOnly, cancellationToken: ct);
                row = await new LogicContext(read).ReadSettledBaseSessionAsync(parameters, ct);
            }

            // Only a new, renewed or cleaned up session writes; every other request reads one row.
            if (row is null)
            {
                await using var transaction = new SqlContext(database);
                await transaction.BeginAsync(SqlAccessMode.ReadWrite, cancellationToken: ct);
                row = await new LogicContext(transaction).EnsureBaseSessionAsync(parameters, ct);
                if (row is not null)
                {
                    await new LogicContext(transaction).RevokeStaleBaseSessionsAsync(new AccountParameters(row.AccountId), ct);
                }

                await transaction.CommitAsync(ct);
            }

            // An unmapped person (or a disabled account or revoked row): never another account.
            return row is null ? null : new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, row.AccountId.ToString(CultureInfo.InvariantCulture)),
                new Claim(ServiceGate.SessionClaimType, row.PublicId.ToString("D")),
                new Claim(ServiceGate.SessionRevisionClaimType, row.RotationRevision.ToString(CultureInfo.InvariantCulture))], ServiceApi.BaseSessionScheme));
        }

        /// <summary>
        /// Makes the request's caller the mapped account for the services called while the returned scope lives (it puts the old principal back when disposed, so base's own handling of the request is untouched).
        /// Null when the base session maps to no usable account: the page then answers that the person has no Jularr account, and no service is called.
        /// </summary>
        public async Task<IAsyncDisposable?> EnterAsync(HttpContext http, CancellationToken ct)
        {
            if (_reader is null || await ResolveAsync(_reader, _database, _options, _time, http, ct) is not { } principal)
            {
                return null;
            }

            var before = http.User;
            await _authentication.VerifyAsync(http, principal, ct);
            http.User = principal;
            return new Scope(http, before);
        }

        private sealed class Scope(HttpContext http, ClaimsPrincipal before) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                http.User = before;
                return ValueTask.CompletedTask;
            }
        }
    }
}
