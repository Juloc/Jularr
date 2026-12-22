using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using System.Data;
using System.Text.Json;
using Jularr.Backend.Data.Admin.Account.V1;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Account;
using Jularr.Backend.Data;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Account;
using Jularr.Backend.Service.Core;
using Npgsql;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class AdminAccountTests
    {
        [TestMethod]
        public async Task Accounts_FullAndEmptyPages_ReturnOnlyRequestedRows()
        {
            await using var host = await Host.CreateAsync();
            await SignInAsync(host);
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/accounts?pageSize=2");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            using var page = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.AreEqual(2, page.RootElement.GetProperty("items").GetArrayLength());
            Assert.IsFalse(page.RootElement.TryGetProperty("hasMore", out _));
            Assert.IsFalse(page.RootElement.TryGetProperty("totalCount", out _));

            using var next = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/accounts?page=2&pageSize=2");
            using var empty = JsonDocument.Parse(await next.Content.ReadAsStringAsync());
            Assert.AreEqual(0, empty.RootElement.GetProperty("items").GetArrayLength());
        }

        [TestMethod]
        public async Task Owners_ConcurrentDemotion_AlwaysRetainsAnEnabledOwner()
        {
            await using var host = await Host.CreateAsync();
            await host.Fixture.RunSqlAsync("UPDATE \"Accounts\" SET \"AccountRoleTypeId\" = 1 WHERE \"Id\" = 42");
            await using var first = new SqlContext(host.Fixture.Database);
            await using var second = new SqlContext(host.Fixture.Database);
            await first.BeginAsync(SqlAccessMode.ReadWrite, IsolationLevel.Serializable);
            await second.BeginAsync(SqlAccessMode.ReadWrite, IsolationLevel.Serializable);
            var firstContext = new LogicContext(first);
            var secondContext = new LogicContext(second);
            // Establish competing transaction snapshots.
            var sql = new SqlStatement();
            sql.Statement = """SELECT count(*) FROM "Accounts" WHERE "AccountRoleTypeId" = 1;""";
            await firstContext.ReadSql.ExecuteScalarAsync(sql);
            await secondContext.ReadSql.ExecuteScalarAsync(sql);
            var firstAccount = new AccountUpdateData(41, "First", AccountRoleType.User, true);
            var secondAccount = new AccountUpdateData(42, "Second", AccountRoleType.User, true);

            var results = await Task.WhenAll(DemoteAsync(firstContext, first, firstAccount), DemoteAsync(secondContext, second, secondAccount));
            Assert.AreEqual(1, results.Count(committed => committed));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Accounts\" WHERE \"AccountRoleTypeId\" = 1 AND \"IsEnabled\""));
        }

        private static async Task<bool> DemoteAsync(LogicContext context, SqlContext sql, AccountUpdateData account)
        {
            try
            {
                await context.UpdateAccountAsync(account, default);
                await sql.CommitAsync();
                return true;
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.SerializationFailure)
            {
                Assert.AreEqual(409, ServiceError.FromException(exception).StatusCode);
                return false;
            }
        }

        [TestMethod]
        public async Task Sessions_OwnerRevokesOnlySelectedAccount_AndMediaManagerIsDenied()
        {
            await using var host = await Host.CreateAsync();
            await SignInAsync(host);
            var sessionId = Guid.NewGuid();
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "AccountSessions" ("PublicId", "AccountId", "TokenHash", "CredentialRevision", "ExpiresAt")
                VALUES ('{sessionId}', 42, decode(repeat('ab', 32), 'hex'), 1, now() + interval '1 hour');
                """);

            // No sequential IDs or secrets.
            using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/accounts/42/sessions");
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            using var page = JsonDocument.Parse(await read.Content.ReadAsStringAsync());
            var item = page.RootElement.GetProperty("items")[0];
            Assert.AreEqual(sessionId, item.GetProperty("id").GetGuid());
            Assert.IsFalse(item.TryGetProperty("tokenHash", out _));
            Assert.IsFalse(page.RootElement.TryGetProperty("hasMore", out _));

            // Account scope is enforced.
            using var foreign = await host.SendAsync(HttpMethod.Delete, $"/api/v1/admin/accounts/41/sessions/{sessionId}");
            Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode, await foreign.Content.ReadAsStringAsync());
            using var revoked = await host.SendAsync(HttpMethod.Delete, $"/api/v1/admin/accounts/42/sessions/{sessionId}");
            Assert.AreEqual(HttpStatusCode.OK, revoked.StatusCode, await revoked.Content.ReadAsStringAsync());
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"AccountSessions\" WHERE \"AccountId\" = 42 AND \"RevokedAt\" IS NOT NULL"));

            await host.Fixture.RunSqlAsync("UPDATE \"Accounts\" SET \"AccountRoleTypeId\" = 3 WHERE \"Id\" = 41");
            using var deniedRead = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/accounts/42/sessions");
            Assert.AreEqual(HttpStatusCode.Forbidden, deniedRead.StatusCode);
            using var deniedWrite = await host.SendAsync(HttpMethod.Delete, $"/api/v1/admin/accounts/42/sessions/{sessionId}");
            Assert.AreEqual(HttpStatusCode.Forbidden, deniedWrite.StatusCode);
        }

        [TestMethod]
        public async Task Razor_OwnerRevokesCurrentSession_ClearsAuthentication()
        {
            await using var host = await Host.CreateAsync(razor: true);
            await SignInAsync(host);
            using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/accounts/41/sessions");
            using var sessions = JsonDocument.Parse(await read.Content.ReadAsStringAsync());
            var sessionId = sessions.RootElement.GetProperty("items").EnumerateArray().Single(item => item.GetProperty("isCurrent").GetBoolean()).GetProperty("id").GetGuid();
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Accounts?AccountId=41");
            var csrf = Regex.Match(await page.Content.ReadAsStringAsync(), "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
            using var revoke = await host.SendAsync(HttpMethod.Post, "/Admin/Accounts?AccountId=41&handler=RevokeSession", new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = WebUtility.HtmlDecode(csrf), ["SessionPublicId"] = sessionId.ToString()
            });
            Assert.AreEqual(HttpStatusCode.Redirect, revoke.StatusCode, await revoke.Content.ReadAsStringAsync());
            StringAssert.Contains(revoke.Headers.Location!.OriginalString, "/Account/Login");
            using var protectedRead = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/accounts");
            Assert.AreEqual(HttpStatusCode.Unauthorized, protectedRead.StatusCode);
        }

        [TestMethod]
        public async Task Account_OwnerEdits_LastWriteWinsAndLastOwnerIsRetained()
        {
            await using var host = await Host.CreateAsync();
            await SignInAsync(host);
            using var update = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/accounts/42",
                new UpdateAccountDataV1("Managed account", AccountRoleType.MediaManager, true));
            Assert.AreEqual(HttpStatusCode.OK, update.StatusCode, await update.Content.ReadAsStringAsync());
            Assert.AreEqual((short)3, await host.ScalarAsync("SELECT \"AccountRoleTypeId\" FROM \"Accounts\" WHERE \"Id\" = 42"));
            using var latest = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/accounts/42",
                new UpdateAccountDataV1("Latest", AccountRoleType.User, true));
            Assert.AreEqual(HttpStatusCode.OK, latest.StatusCode, await latest.Content.ReadAsStringAsync());
            Assert.AreEqual("Latest", await host.ScalarAsync("SELECT \"DisplayName\" FROM \"Accounts\" WHERE \"Id\" = 42"));

            using var ownerRead = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/accounts/41");
            var owner = (await ownerRead.Content.ReadFromJsonAsync<AccountDetailsV1>())!;
            foreach (var data in new[] { new UpdateAccountDataV1(owner.DisplayName, AccountRoleType.User, true),
                new UpdateAccountDataV1(owner.DisplayName, AccountRoleType.Owner, false) })
            {
                using var denied = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/accounts/41", data);
                Assert.AreEqual(HttpStatusCode.BadRequest, denied.StatusCode, await denied.Content.ReadAsStringAsync());
                StringAssert.Contains(await denied.Content.ReadAsStringAsync(), "invalid_transition");
            }

            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Accounts\" WHERE \"AccountRoleTypeId\" = 1 AND \"IsEnabled\""));
        }

        [TestMethod]
        public async Task Approval_DisableAndReenable_DoesNotVerifyEmailOrRestoreSessions()
        {
            await using var host = await Host.CreateAsync();
            await SignInAsync(host);
            await host.Fixture.RunSqlAsync("UPDATE \"Accounts\" SET \"IsEnabled\" = FALSE WHERE \"Id\" = 42");
            using var initial = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/accounts/42");
            var account = (await initial.Content.ReadFromJsonAsync<AccountDetailsV1>())!;
            using var approval = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/accounts/42",
                new UpdateAccountDataV1(account.DisplayName, AccountRoleType.User, true));
            Assert.AreEqual(HttpStatusCode.OK, approval.StatusCode, await approval.Content.ReadAsStringAsync());
            Assert.AreEqual(DBNull.Value, await host.ScalarAsync("SELECT \"EmailVerifiedAt\" FROM \"Accounts\" WHERE \"Id\" = 42"));
            await host.Fixture.RunSqlAsync(
                """
                INSERT INTO "AccountSessions" ("PublicId", "AccountId", "TokenHash", "CredentialRevision", "ExpiresAt")
                SELECT gen_random_uuid(), "Id", decode(repeat('33', 32), 'hex'), "CredentialRevision", now() + interval '1 hour'
                FROM "Accounts" WHERE "Id" = 42;
                """);
            foreach (var enabled in new[] { false, true })
            {
                using var current = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/accounts/42");
                account = (await current.Content.ReadFromJsonAsync<AccountDetailsV1>())!;
                using var mutation = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/accounts/42",
                    new UpdateAccountDataV1(account.DisplayName, AccountRoleType.User, enabled));
                Assert.AreEqual(HttpStatusCode.OK, mutation.StatusCode, await mutation.Content.ReadAsStringAsync());
            }

            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"AccountSessions\" WHERE \"AccountId\" = 42 AND \"RevokedAt\" IS NOT NULL"));
        }

        [TestMethod]
        public async Task Razor_AccountEditor_UsesRoundTripFieldValuesAndOwnerPolicies()
        {
            await using var host = await Host.CreateAsync(razor: true);
            await SignInAsync(host);
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Accounts?AccountId=42");
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, await page.Content.ReadAsStringAsync());
            var html = await page.Content.ReadAsStringAsync();
            StringAssert.Contains(html, "value=\"2\" checked=\"checked\"");

            // The list names each account by its username and still shows the email where one is stored.
            StringAssert.Contains(html, ">account_b<");
            StringAssert.Contains(html, ">b@example.test<");
            var csrf = Regex.Match(html, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
            Assert.IsFalse(html.Contains("name=\"UpdatedAt\"", StringComparison.Ordinal));
            using var update = await host.SendAsync(HttpMethod.Post, "/Admin/Accounts?AccountId=42", new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = WebUtility.HtmlDecode(csrf),
                ["DisplayName"] = "Edited in Razor", ["AccountRoleTypeId"] = "3", ["IsEnabled"] = "True"
            });
            Assert.AreEqual(HttpStatusCode.Redirect, update.StatusCode, await update.Content.ReadAsStringAsync());
            Assert.AreEqual("Edited in Razor", await host.ScalarAsync("SELECT \"DisplayName\" FROM \"Accounts\" WHERE \"Id\" = 42"));

            // Failed binding must not become false.
            using var invalid = await host.SendAsync(HttpMethod.Post, "/Admin/Accounts?AccountId=42", new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = WebUtility.HtmlDecode(csrf),
                ["DisplayName"] = "Unexpected mutation", ["AccountRoleTypeId"] = "3", ["IsEnabled"] = "not-a-boolean"
            });
            Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"IsEnabled\" FROM \"Accounts\" WHERE \"Id\" = 42"));
            Assert.AreEqual("Edited in Razor", await host.ScalarAsync("SELECT \"DisplayName\" FROM \"Accounts\" WHERE \"Id\" = 42"));

            await host.Fixture.RunSqlAsync("UPDATE \"Accounts\" SET \"AccountRoleTypeId\" = 3 WHERE \"Id\" = 41");
            using var forbidden = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/accounts");
            Assert.AreEqual(HttpStatusCode.Forbidden, forbidden.StatusCode);
            using var deniedPage = await host.SendAsync(HttpMethod.Get, "/Admin/Accounts");
            Assert.AreEqual(HttpStatusCode.Redirect, deniedPage.StatusCode);
        }

        [TestMethod]
        public async Task PasswordLink_SetsANewPasswordOnce_AndEndsTheOpenSessions()
        {
            await using var host = await Host.CreateAsync();
            await SignInAsync(host);
            var accountId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Accounts\" WHERE \"Email\" = 'a@example.test'"))!;

            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/accounts/" + accountId + "/password-link");
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var token = (await created.Content.ReadFromJsonAsync<AccountPasswordLinkResultV1>())!.Token;
            Assert.AreEqual(43, token.Length);

            const string next = "Brand-New-Password-99";
            using var weak = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/password-reset", new ResetPasswordDataV1(token, "short-1", "short-1"));
            Assert.AreEqual(HttpStatusCode.BadRequest, weak.StatusCode);
            using var unknown = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/password-reset", new ResetPasswordDataV1(new string('A', 43), next, next));
            Assert.AreEqual(HttpStatusCode.BadRequest, unknown.StatusCode);

            using var reset = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/password-reset", new ResetPasswordDataV1(token, next, next));
            Assert.AreEqual(HttpStatusCode.OK, reset.StatusCode, await reset.Content.ReadAsStringAsync());
            using var again = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/password-reset", new ResetPasswordDataV1(token, next + "x", next + "x"));
            Assert.AreEqual(HttpStatusCode.BadRequest, again.StatusCode);

            // The new password ends the sessions that were open.
            using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/accounts/" + accountId);
            Assert.AreEqual(HttpStatusCode.Unauthorized, read.StatusCode);
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var oldLogin = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.Unauthorized, oldLogin.StatusCode);
            using var newLogin = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", next));
            Assert.AreEqual(HttpStatusCode.OK, newLogin.StatusCode);
        }

        [TestMethod]
        public async Task ResetPasswordPage_RendersForAVisitor_WithTheTokenAndPasswordFields()
        {
            await using var host = await Host.CreateAsync(razor: true);
            var token = new string('A', 43);
            using var page = await host.SendAsync(HttpMethod.Get, "/Account/ResetPassword?token=" + token);
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode);
            var html = await page.Content.ReadAsStringAsync();
            StringAssert.Contains(html, token);
            StringAssert.Contains(html, "type=\"password\"");
        }

        [TestMethod]
        public async Task Razor_PasswordLink_UsesThePublicAddress_WhenSet_AndTheRequestAddressOtherwise()
        {
            await using var host = await Host.CreateAsync(razor: true);
            await SignInAsync(host);
            async Task<string> CreateLinkAsync()
            {
                using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Accounts?AccountId=42");
                var csrf = Regex.Match(await page.Content.ReadAsStringAsync(), "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
                using var created = await host.SendAsync(HttpMethod.Post, "/Admin/Accounts?AccountId=42&handler=PasswordLink", new Dictionary<string, string> { ["__RequestVerificationToken"] = WebUtility.HtmlDecode(csrf) });
                Assert.AreEqual(HttpStatusCode.OK, created.StatusCode);
                return WebUtility.HtmlDecode(await created.Content.ReadAsStringAsync());
            }

            StringAssert.Contains(await CreateLinkAsync(), "://localhost/Account/ResetPassword?token=");
            var version = (long)(await host.ScalarAsync("SELECT \"Version\" FROM \"InstanceSettings\""))!;
            using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/instance/settings",
                new Jularr.Backend.Data.Admin.Instance.V1.UpdateInstanceSettingsDataV1("Jularr", 1, version, publicUrl: "https://jularr.example.test/home"));
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            StringAssert.Contains(await CreateLinkAsync(), "https://jularr.example.test/home/Account/ResetPassword?token=");
        }

        private static async Task SignInAsync(Host host)
        {
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
        }

        [TestMethod]
        public async Task OneProfilePerAccount_EveryAccountUsesItsMainProfile_WithoutPickerPinOrManagement()
        {
            // Even a second linked profile changes nothing: the main profile is its own first, then the oldest.
            await using var host = await Host.CreateAsync(razor: true);
            await host.Fixture.RunSqlAsync("INSERT INTO \"AccountProfiles\" (\"AccountId\", \"ProfileId\") VALUES (41, 202);");
            await SignInAsync(host);
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            Assert.AreEqual(101L, (await state.Content.ReadFromJsonAsync<AuthenticationResultV1>())!.ProfileId);
            Assert.AreEqual(101L, await host.ScalarAsync("SELECT \"ActiveProfileId\" FROM \"AccountSessions\" WHERE \"AccountId\" = 41 ORDER BY \"Id\" DESC LIMIT 1"));

            // The apps still read the list and select what they find: exactly one profile, never locked.
            using var profiles = await host.SendAsync(HttpMethod.Get, "/api/v1/profiles");
            var json = await profiles.Content.ReadAsStringAsync();
            StringAssert.Contains(json, "\"isLocked\":false");
            var listed = System.Text.Json.JsonSerializer.Deserialize<PageResult<ProfileSelectionDetailsV1>>(json, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!.Items.Single();
            Assert.AreEqual(101L, listed.Id);
            Assert.IsFalse(listed.IsLocked);
            Assert.IsNull(listed.PinLength);
            using var own = await host.SendAsync(HttpMethod.Put, "/api/v1/auth/profile/101");
            Assert.AreEqual(HttpStatusCode.OK, own.StatusCode, await own.Content.ReadAsStringAsync());
            Assert.AreEqual(101L, (await own.Content.ReadFromJsonAsync<SelectProfileResultV1>())!.ProfileId);
            using var foreign = await host.SendAsync(HttpMethod.Put, "/api/v1/auth/profile/202");
            Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode);

            // No other profile, no new ones, no PIN, no sharing, no deleting; the services are gone.
            foreach (var (method, address) in new[]
            {
                (HttpMethod.Post, "/api/v1/auth/profiles"), (HttpMethod.Post, "/api/v1/auth/profile/101/pin"), (HttpMethod.Put, "/api/v1/profiles/101/pin"),
                (HttpMethod.Delete, "/api/v1/profiles/101/pin"), (HttpMethod.Delete, "/api/v1/profiles/101"), (HttpMethod.Put, "/api/v1/profile/pwa/main/101"),
                (HttpMethod.Get, "/api/v1/admin/accounts/41/profiles"), (HttpMethod.Post, "/api/v1/admin/accounts/41/profiles/202"),
                (HttpMethod.Delete, "/api/v1/admin/accounts/41/profiles/202"), (HttpMethod.Delete, "/api/v1/admin/profiles/101/pin")
            })
            {
                using var gone = await host.SendAsync(method, address);
                Assert.IsFalse(gone.IsSuccessStatusCode, method + " " + address);
            }

            // The pages are gone too, and Settings offers none of it.
            foreach (var address in new[] { "/Account/Profiles", "/Account/Profiles/Pin?profileId=101", "/Account/Profiles/New" })
            {
                using var page = await host.SendAsync(HttpMethod.Get, address);
                Assert.AreEqual(HttpStatusCode.NotFound, page.StatusCode, address);
            }

            using var settings = await host.SendAsync(HttpMethod.Get, "/Settings");
            var html = await settings.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, settings.StatusCode, html);
            Assert.IsFalse(html.Contains("PIN", StringComparison.Ordinal));
            Assert.IsFalse(html.Contains("/Account/Profiles", StringComparison.Ordinal));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"InstanceModules\" WHERE \"Key\" = 'Profiles'"));
        }

        [TestMethod]
        public async Task Razor_AdminAccounts_OffersNoProfileAssignmentOrPinReset()
        {
            await using var host = await Host.CreateAsync(razor: true);
            await SignInAsync(host);
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Accounts?AccountId=42");
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            Assert.IsFalse(html.Contains("handler=AddProfile", StringComparison.Ordinal));
            Assert.IsFalse(html.Contains("handler=RemoveProfile", StringComparison.Ordinal));
            Assert.IsFalse(html.Contains("handler=ResetPin", StringComparison.Ordinal));
        }
    }
}
