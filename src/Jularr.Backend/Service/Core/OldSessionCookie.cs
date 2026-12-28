using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Jularr.Backend.Data.Logic.Session;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;

namespace Jularr.Backend.Service.Core
{
    // This host's own sign-in cookie of a request, read for what it names without signing anybody in: no renewal, no sign-out, no new row. Null when
    // there is none, when it was not made by this host or ran out. What the row behind it says is the caller's question.
    internal static class OldSessionCookie
    {
        public static SessionParameters? Read(HttpContext http, CookieAuthenticationOptions options, TimeProvider time)
        {
            var value = options.CookieManager.GetRequestCookie(http, options.Cookie.Name!);
            if (string.IsNullOrEmpty(value) || options.TicketDataFormat.Unprotect(value) is not { } ticket
                || ticket.Properties.ExpiresUtc is { } expires && expires <= time.GetUtcNow())
            {
                return null;
            }

            var id = ticket.Principal.FindFirst(ServiceGate.SessionClaimType)?.Value;
            var revision = ticket.Principal.FindFirst(ServiceGate.SessionRevisionClaimType)?.Value;
            var token = ticket.Principal.FindFirst(ServiceGate.SessionTokenClaimType)?.Value;
            return Guid.TryParseExact(id, "D", out var sessionId) && long.TryParse(revision, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && token is { Length: 43 }
                ? new SessionParameters(sessionId, number, SHA256.HashData(Encoding.UTF8.GetBytes(token)))
                : null;
        }
    }
}
