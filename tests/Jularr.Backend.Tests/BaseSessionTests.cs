using System.Net;
using System.Net.Http.Json;
using Base.Accounts;
using Base.Data;
using Base.Service;
using Jularr.Backend.Data.Public.Device.V1;
using Jularr.Backend.Data.User.Device.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Data.Public.Authentication.V1;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Npgsql;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    // Step 1.3a: with base as the sign-in, a browser signed in at base is signed in at the old host too. The sessions here are made with base's own SessionStore and UserStore in the schema "base" of the test database.
    [TestClass]
    public sealed class BaseSessionTests
    {
        private const string Schema = "base";

        internal sealed class BasePeople(NpgsqlDataSource db) : IAsyncDisposable
        {
            public UserStore Users { get; } = new(db, new SecretBox(Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray())));
            public SessionStore Sessions { get; } = new(db);

            public static async Task<BasePeople> CreateAsync(Host host)
            {
                var db = Database.Create(new NpgsqlConnectionStringBuilder(host.Fixture.ConnectionString) { SearchPath = null, Pooling = true }.ConnectionString, null, Schema);
                // Both sets, as the base host runs them: the accounts write columns that a migration of Base.Web adds.
                await new Migrator(db, [AccountsModule.Migrations, global::Base.Web.BaseApp.Migrations], schema: Schema).RunAsync();
                return new BasePeople(db);
            }

            // A person who can sign in (no second factor, as base's own tests make one), and a session of theirs: the cookie value.
            public async Task<(UserRow Person, string Token)> SignInAsync(string name)
            {
                var person = await Users.CreateAsync(name, "", "made-up-secret", true, [], ["member"], false, noTotp: true);
                return (person, await Sessions.CreateAsync(person.Id, "192.0.2.7", "test"));
            }

            public ValueTask DisposeAsync() => db.DisposeAsync();
        }

        // What the program with the new pages registers: base is the sign-in, so its session opens this host too.
        internal sealed class BaseSignsIn : HostSignIn
        {
            public bool On { get; set; } = true;
            public override bool IsBase => On;
        }

        private static Task<Host> CreateBaseHostAsync(bool razor = false, BaseSignsIn? signIn = null) =>
            Host.CreateAsync(razor: razor, services: services => services.AddSingleton<HostSignIn>(signIn ?? new BaseSignsIn()));

        private static void UseBaseCookie(Host host, string token, bool keepOld = false)
        {
            if (!keepOld) host.Cookies.Clear();
            host.Cookies[Cookies.SessionName(new AppId("jularr"), false)] = token;
        }

        private static Task MapAsync(Host host, long accountId, Guid person) =>
            host.Fixture.RunSqlAsync($"INSERT INTO \"AccountBaseUsers\" (\"AccountId\", \"BaseUserId\") VALUES ({accountId}, '{person}')");

        private static async Task<AuthenticationResultV1> StateAsync(Host host)
        {
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            return (await state.Content.ReadFromJsonAsync<AuthenticationResultV1>())!;
        }

        [TestMethod]
        public async Task WithoutABaseCookie_TheOldCookieWorksAsBefore_AndNoCookieIsRefused()
        {
            await using var host = await Host.CreateAsync();
            await using var people = await BasePeople.CreateAsync(host);
            Assert.IsFalse((await StateAsync(host)).IsAuthenticated);
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
            Assert.IsTrue((await StateAsync(host)).IsAuthenticated);
            using var profiles = await host.SendAsync(HttpMethod.Get, "/api/v1/profiles");
            Assert.AreEqual(HttpStatusCode.OK, profiles.StatusCode);
            host.Cookies.Clear();
            using var refused = await host.SendAsync(HttpMethod.Get, "/api/v1/profiles");
            Assert.AreEqual(HttpStatusCode.Unauthorized, refused.StatusCode);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"AccountSessions\" WHERE \"BaseSessionId\" IS NOT NULL"));
        }

        [TestMethod]
        public async Task AValidBaseSessionOfAMappedPerson_AnswersAsThatAccount_OnTheApiAndOnAPage_WithTheMainProfile()
        {
            await using var host = await CreateBaseHostAsync(razor: true);
            await using var people = await BasePeople.CreateAsync(host);
            var (person, token) = await people.SignInAsync("olivia");
            await MapAsync(host, 41, person.Id);
            UseBaseCookie(host, token);

            var state = await StateAsync(host);
            Assert.IsTrue(state.IsAuthenticated);
            Assert.AreEqual(101L, state.ProfileId);
            using var profiles = await host.SendAsync(HttpMethod.Get, "/api/v1/profiles");
            Assert.AreEqual(HttpStatusCode.OK, profiles.StatusCode);
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Localization?UiLocaleId=1");
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, await page.Content.ReadAsStringAsync());

            // One row for the base session, however many requests came: the account's main profile, no device, no token.
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"AccountSessions\" WHERE \"BaseSessionId\" IS NOT NULL"));
            Assert.AreEqual(41L, await host.ScalarAsync("SELECT \"AccountId\" FROM \"AccountSessions\" WHERE \"BaseSessionId\" IS NOT NULL"));
            Assert.AreEqual(101L, await host.ScalarAsync("SELECT \"ActiveProfileId\" FROM \"AccountSessions\" WHERE \"BaseSessionId\" IS NOT NULL"));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"TokenHash\" IS NULL AND \"DeviceId\" IS NULL AND \"DevicePlatform\" IS NULL FROM \"AccountSessions\" WHERE \"BaseSessionId\" IS NOT NULL"));
        }

        [TestMethod]
        public async Task WhileBaseIsNotTheSignIn_ItsSessionOpensNothingHere()
        {
            await using var host = await Host.CreateAsync(razor: true);
            await using var people = await BasePeople.CreateAsync(host);
            var (person, token) = await people.SignInAsync("olivia");
            await MapAsync(host, 41, person.Id);
            UseBaseCookie(host, token);

            Assert.IsFalse((await StateAsync(host)).IsAuthenticated);
            using var api = await host.SendAsync(HttpMethod.Get, "/api/v1/profiles");
            Assert.AreEqual(HttpStatusCode.Unauthorized, api.StatusCode);
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Localization?UiLocaleId=1");
            Assert.AreNotEqual(HttpStatusCode.OK, page.StatusCode);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"AccountSessions\" WHERE \"BaseSessionId\" IS NOT NULL"));

            // The host's own sign-in is untouched by the cookie beside it.
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
            Assert.IsTrue((await StateAsync(host)).IsAuthenticated);
        }

        [TestMethod]
        public async Task AfterThePersonChangedHook_ABlockedAccountsOldCookieIsRefused()
        {
            await using var host = await Host.CreateAsync();
            await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
            Assert.IsTrue((await StateAsync(host)).IsAuthenticated);

            // What Jularr.Web's hook does for a blocked person (PersonChangeAccounts.BlockAsync: disable, bump, revoke the rows); the old validation then refuses the cookie.
            await host.Fixture.RunSqlAsync("UPDATE \"Accounts\" SET \"IsEnabled\" = FALSE, \"CredentialRevision\" = \"CredentialRevision\" + 1 WHERE \"Id\" = 41; "
                + "UPDATE \"AccountSessions\" SET \"RevokedAt\" = statement_timestamp() WHERE \"AccountId\" = 41 AND \"RevokedAt\" IS NULL");
            Assert.IsFalse((await StateAsync(host)).IsAuthenticated);
            using var refused = await host.SendAsync(HttpMethod.Get, "/api/v1/profiles");
            Assert.AreEqual(HttpStatusCode.Unauthorized, refused.StatusCode);
        }

        [TestMethod]
        public async Task ABaseRowWhoseBaseSessionEnded_IsRevokedWhenTheAccountMeetsTheHandlerAgain()
        {
            await using var host = await CreateBaseHostAsync();
            await using var people = await BasePeople.CreateAsync(host);
            var (person, first) = await people.SignInAsync("olivia");
            var second = await people.Sessions.CreateAsync(person.Id, "192.0.2.7", "test");
            await MapAsync(host, 41, person.Id);
            UseBaseCookie(host, first);
            Assert.IsTrue((await StateAsync(host)).IsAuthenticated);
            UseBaseCookie(host, second);
            Assert.IsTrue((await StateAsync(host)).IsAuthenticated);
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"AccountSessions\" WHERE \"BaseSessionId\" IS NOT NULL AND \"RevokedAt\" IS NULL"));

            await people.Sessions.DeleteAsync(SessionTokens.Hash(first));
            Assert.IsTrue((await StateAsync(host)).IsAuthenticated);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"AccountSessions\" WHERE \"BaseSessionId\" IS NOT NULL AND \"RevokedAt\" IS NULL"));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"AccountSessions\" WHERE \"BaseSessionId\" IS NOT NULL AND \"RevokedAt\" IS NOT NULL"));
        }

        [TestMethod]
        public async Task AnUnmappedBasePerson_IsRefused_WithoutAnAccountOrARow()
        {
            await using var host = await CreateBaseHostAsync(razor: true);
            await using var people = await BasePeople.CreateAsync(host);
            var (_, token) = await people.SignInAsync("nobody");
            UseBaseCookie(host, token);
            Assert.IsFalse((await StateAsync(host)).IsAuthenticated);
            using var api = await host.SendAsync(HttpMethod.Get, "/api/v1/profiles");
            Assert.AreEqual(HttpStatusCode.Unauthorized, api.StatusCode);
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Localization?UiLocaleId=1");
            Assert.AreNotEqual(HttpStatusCode.OK, page.StatusCode);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"AccountSessions\" WHERE \"BaseSessionId\" IS NOT NULL"));
        }

        [TestMethod]
        public async Task ABlockedBasePerson_IsRefused()
        {
            await using var host = await CreateBaseHostAsync();
            await using var people = await BasePeople.CreateAsync(host);
            var (person, token) = await people.SignInAsync("olivia");
            await MapAsync(host, 41, person.Id);
            UseBaseCookie(host, token);
            Assert.IsTrue((await StateAsync(host)).IsAuthenticated);

            await people.Users.SetStateAsync(person.Id, PersonState.Blocked);
            Assert.IsFalse((await StateAsync(host)).IsAuthenticated);
            using var refused = await host.SendAsync(HttpMethod.Get, "/api/v1/profiles");
            Assert.AreEqual(HttpStatusCode.Unauthorized, refused.StatusCode);
        }

        [TestMethod]
        public async Task ASessionEndedInBase_IsRefusedOnTheVeryNextRequest()
        {
            await using var host = await CreateBaseHostAsync();
            await using var people = await BasePeople.CreateAsync(host);
            var (person, token) = await people.SignInAsync("olivia");
            await MapAsync(host, 41, person.Id);
            UseBaseCookie(host, token);
            using var before = await host.SendAsync(HttpMethod.Get, "/api/v1/profiles");
            Assert.AreEqual(HttpStatusCode.OK, before.StatusCode);

            await people.Sessions.DeleteAsync(SessionTokens.Hash(token));
            using var after = await host.SendAsync(HttpMethod.Get, "/api/v1/profiles");
            Assert.AreEqual(HttpStatusCode.Unauthorized, after.StatusCode);
        }

        [TestMethod]
        public async Task ADeviceToken_StillWorks_AndIsNeverAnsweredFromABaseCookie()
        {
            var signIn = new BaseSignsIn { On = false };       // the device is paired with the host's own sign-in, as before the switch
            await using var host = await CreateBaseHostAsync(signIn: signIn);
            await using var people = await BasePeople.CreateAsync(host);
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = TRUE WHERE \"Key\" = 'Devices'");
            await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
            using var started = await host.SendAsync(HttpMethod.Post, "/api/v1/devices/pairings", new StartDevicePairingDataV1("Living room", "AndroidTV"));
            var pairing = (await started.Content.ReadFromJsonAsync<DevicePairingStartedV1>())!;
            using var inspected = await host.SendAsync(HttpMethod.Post, "/api/v1/devices/approvals/inspection", new InspectDevicePairingDataV1(pairing.Code));
            var request = (await inspected.Content.ReadFromJsonAsync<DevicePairingRequestV1>())!;
            using var approved = await host.SendAsync(HttpMethod.Post, "/api/v1/devices/approvals", new ApproveDevicePairingDataV1(request.Id, pairing.Code));
            Assert.AreEqual(HttpStatusCode.OK, approved.StatusCode);
            using var paired = await host.SendAsync(HttpMethod.Post, "/api/v1/devices/pairings/" + pairing.PairingId + "/claim");
            var deviceToken = paired.Headers.GetValues(ServiceApi.DeviceTokenHeader).Single();

            // The device answers with its own session, with no cookie and with a base cookie of a person who has no account here.
            signIn.On = true;
            host.Cookies.Clear();
            using var plain = await host.SendAsAppAsync(HttpMethod.Get, "/api/v1/auth", deviceToken);
            Assert.IsTrue((await plain.Content.ReadFromJsonAsync<AuthenticationResultV1>())!.IsAuthenticated);
            var (_, token) = await people.SignInAsync("nobody");
            UseBaseCookie(host, token);
            using var request2 = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth");
            request2.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", deviceToken);
            request2.Headers.Add("Cookie", Cookies.SessionName(new AppId("jularr"), false) + "=" + token);
            using var withBase = await host.Client.SendAsync(request2);
            Assert.IsTrue((await withBase.Content.ReadFromJsonAsync<AuthenticationResultV1>())!.IsAuthenticated);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"AccountSessions\" WHERE \"BaseSessionId\" IS NOT NULL"));

            // A wrong token is refused even with a good base session of a mapped person.
            var (person, goodToken) = await people.SignInAsync("olivia");
            await MapAsync(host, 41, person.Id);
            using var wrong = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth");
            wrong.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", deviceToken[..^1] + (deviceToken[^1] == 'A' ? 'B' : 'A'));
            wrong.Headers.Add("Cookie", Cookies.SessionName(new AppId("jularr"), false) + "=" + goodToken);
            using var wrongAnswer = await host.Client.SendAsync(wrong);
            Assert.IsFalse((await wrongAnswer.Content.ReadFromJsonAsync<AuthenticationResultV1>())!.IsAuthenticated);
        }

        [TestMethod]
        public async Task TheRowOfABaseSession_IsNotUsableAfterItIsRevoked()
        {
            await using var host = await CreateBaseHostAsync();
            await using var people = await BasePeople.CreateAsync(host);
            var (person, token) = await people.SignInAsync("olivia");
            await MapAsync(host, 41, person.Id);
            UseBaseCookie(host, token);
            Assert.IsTrue((await StateAsync(host)).IsAuthenticated);
            await host.Fixture.RunSqlAsync("UPDATE \"AccountSessions\" SET \"RevokedAt\" = now() WHERE \"BaseSessionId\" IS NOT NULL");
            Assert.IsFalse((await StateAsync(host)).IsAuthenticated);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"AccountSessions\" WHERE \"BaseSessionId\" IS NOT NULL"));
        }
    }
}
