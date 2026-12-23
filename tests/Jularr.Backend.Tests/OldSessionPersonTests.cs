using System.Net;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.Core;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    // Which base person belongs to a browser's old session. Everything that is not a live password session of an enabled, mapped account is nobody.
    [TestClass]
    public sealed class OldSessionPersonTests
    {
        private static readonly Guid Person = Guid.Parse("7d2f6a2e-5a57-4f3c-9d55-0c6f5b0c1a41");

        private static async Task<Guid?> FindAsync(Host host, string? cookies = null)
        {
            var http = new DefaultHttpContext { RequestServices = host.Services };
            http.Request.Headers.Cookie = cookies ?? string.Join("; ", host.Cookies.Select(cookie => cookie.Key + "=" + cookie.Value));
            var finder = new OldSessionPerson(host.Services.GetRequiredService<SqlDatabase>(), host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>(), TimeProvider.System);
            return await finder.FindAsync(http, CancellationToken.None);
        }

        private static async Task<Host> SignedInAsync()
        {
            var host = await Host.CreateAsync();
            await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
            return host;
        }

        private static Task MapAsync(Host host) => host.Fixture.RunSqlAsync($"INSERT INTO \"AccountBaseUsers\" (\"AccountId\", \"BaseUserId\") VALUES (41, '{Person}')");

        [TestMethod]
        public async Task TheSessionOfAMappedAccount_IsItsPerson_AndNothingIsWritten()
        {
            await using var host = await SignedInAsync();
            Assert.IsNull(await FindAsync(host), "not mapped");
            await MapAsync(host);
            var before = await host.ScalarAsync("SELECT \"LastSeenAt\"::text || \"ExpiresAt\"::text || \"RotationRevision\" FROM \"AccountSessions\"");

            Assert.AreEqual(Person, await FindAsync(host));

            Assert.AreEqual(before, await host.ScalarAsync("SELECT \"LastSeenAt\"::text || \"ExpiresAt\"::text || \"RotationRevision\" FROM \"AccountSessions\""));
            Assert.IsNull(await FindAsync(host, ""), "no cookie");
            Assert.IsNull(await FindAsync(host, ".AspNetCore.Cookies=made-up"), "not a cookie of this host");
        }

        [TestMethod]
        [DataRow("UPDATE \"AccountSessions\" SET \"RevokedAt\" = now()", DisplayName = "revoked")]
        [DataRow("UPDATE \"AccountSessions\" SET \"CreatedAt\" = now() - interval '2 days', \"ExpiresAt\" = now() - interval '1 minute'", DisplayName = "run out")]
        [DataRow("UPDATE \"Accounts\" SET \"IsEnabled\" = FALSE WHERE \"Id\" = 41", DisplayName = "account disabled")]
        [DataRow("UPDATE \"Accounts\" SET \"CredentialRevision\" = \"CredentialRevision\" + 1 WHERE \"Id\" = 41", DisplayName = "password or role changed")]
        [DataRow("UPDATE \"AccountSessions\" SET \"TokenHash\" = sha256(convert_to(\"PublicId\"::text, 'UTF8'))", DisplayName = "another token")]
        [DataRow("UPDATE \"AccountSessions\" SET \"DeviceName\" = 'TV', \"DevicePlatform\" = 'Web'", DisplayName = "a paired device")]
        [DataRow("DELETE FROM \"AccountBaseUsers\"", DisplayName = "mapping gone")]
        public async Task AnySessionThatIsNotGoodAnyMore_IsNobody(string change)
        {
            await using var host = await SignedInAsync();
            await MapAsync(host);
            Assert.AreEqual(Person, await FindAsync(host));

            await host.Fixture.RunSqlAsync(change);

            Assert.IsNull(await FindAsync(host));
        }
    }
}
