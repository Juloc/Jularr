using System.Net;
using System.Text.Json;
using Base.Accounts;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Service.Core;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

/// <summary>One sign-in, base's, for both sides of the program: every step here goes through the old side and base's side.</summary>
public sealed class OneSignInTests
{
    private const string Admins = "/api/v1/admin/accounts/";

    private static object Account(string name, AccountRoleType role, bool enabled) =>
        new { displayName = name, accountRoleTypeId = (int)role, isEnabled = enabled, mayConfirmSources = (bool?)null, transcodingPriority = (bool?)null };

    private static Task<string> LiveBaseSessionsAsync(Install install, long account) => install.ScalarAsync(
        $"select count(*)::text from base.sessions s join \"AccountBaseUsers\" m on m.\"BaseUserId\" = s.user_id where m.\"AccountId\" = {account}");

    private static Task<string> LiveRowsAsync(Install install, long account) =>
        install.ScalarAsync($"select count(*)::text from \"AccountSessions\" where \"AccountId\" = {account} and \"RevokedAt\" is null and \"BaseSessionId\" is not null");

    private static Task<string> PersonAsync(Install install, long account) => install.ScalarAsync(
        $"select u.state || ',' || u.roles[1] from base.users u join \"AccountBaseUsers\" m on m.\"BaseUserId\" = u.id where m.\"AccountId\" = {account}");

    [Fact]
    public async Task TheOldAddressesLeadToBasesSignInAndBackToALocalPageOnly()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync("admin");
        var browser = program.Browser();

        var (status, location, _) = await browser.GetAsync("/Admin/Localization?UiLocaleId=1");
        Assert.Equal(HttpStatusCode.Redirect, status);
        Assert.StartsWith("/Account/Login?ReturnUrl=", location);
        Assert.Equal("/sign-in?next=%2FAdmin%2FLocalization%3FUiLocaleId%3D1", (await browser.GetAsync(location!)).Location);
        foreach (var foreign in new[] { "https%3A%2F%2Fexample.com%2F", "%2F%2Fexample.com", "%2F%5Cexample.com" })
        {
            Assert.Equal("/sign-in", (await browser.GetAsync("/Account/Login?ReturnUrl=" + foreign)).Location);
        }

        Assert.Equal("/register", (await browser.GetAsync("/Account/Register")).Location);
        Assert.Equal("/sign-in", (await browser.GetAsync("/Account/ResetPassword?token=made-up")).Location);

        // base signs the person in with the old password and sends them on; a foreign address it does not follow
        using (var signIn = await browser.PostBaseAsync("/sign-in", ("user", "olivia"), ("password", Install.OwnerPassword), ("next", "/Admin/Localization?UiLocaleId=1")))
        {
            Assert.Equal("/Admin/Localization?UiLocaleId=1", signIn.Headers.Location?.OriginalString);
        }

        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Admin/Localization?UiLocaleId=1")).Status);
        Assert.Equal("/", (await browser.GetAsync("/Account/Login?ReturnUrl=https%3A%2F%2Fexample.com")).Location);
        var other = program.Browser();
        using var foreignNext = await other.PostBaseAsync("/sign-in", ("user", "olivia"), ("password", Install.OwnerPassword), ("next", "https://example.com/"));
        Assert.Equal("/", foreignNext.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task APasswordSessionFromBeforeOpensNothingIsKeptAndWorksAgainInTheVersionBefore()
    {
        await using var install = await Install.ExistingAsync();
        Browser before;
        await using (var old = await install.StartAsync(null, before: true))
        {
            before = old.Browser();
            using var login = await before.ApiAsync(HttpMethod.Post, "/api/v1/auth/login", new { username = "olivia", password = Install.OwnerPassword });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            Assert.True(await before.OldIsSignedInAsync());
        }

        var row = await install.ScalarAsync("select \"ExpiresAt\"::text || coalesce(\"RevokedAt\"::text, '-') from \"AccountSessions\"");
        await using (var program = await install.StartAsync("all"))
        {
            var browser = before.Copy(program.App);
            Assert.False(await browser.OldIsSignedInAsync());
            Assert.StartsWith("/Account/Login", (await browser.GetAsync("/Account/Sessions")).Location);
            using (var profiles = await browser.ApiAsync(HttpMethod.Get, "/api/v1/profiles")) Assert.Equal(HttpStatusCode.Unauthorized, profiles.StatusCode);
            // nothing was taken from it: it stays the browser's proof of its account
            Assert.NotNull(browser.OldCookie);
        }

        Assert.Equal(row, await install.ScalarAsync("select \"ExpiresAt\"::text || coalesce(\"RevokedAt\"::text, '-') from \"AccountSessions\""));
        await using var back = await install.StartAsync(null, before: true);
        Assert.True(await before.Copy(back.App).OldIsSignedInAsync());
    }

    [Fact]
    public async Task SigningOutOnAnOldPageEndsBasesSessionOfThisBrowser()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync("all");
        var browser = await program.SignedInAsync("olivia", Install.OwnerPassword);
        var elsewhere = await program.SignedInAsync("olivia", Install.OwnerPassword);
        Assert.True(await browser.OldIsSignedInAsync());
        var copy = browser.Copy();

        using (var logout = await browser.SubmitOldFormAsync("/Account/Sessions", "/Account/Logout")) Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);

        Assert.Null(browser.BaseCookie);
        Assert.False(await copy.BaseIsSignedInAsync());
        Assert.False(await copy.OldIsSignedInAsync());
        Assert.True(await elsewhere.BaseIsSignedInAsync());
        Assert.Equal("1", await LiveBaseSessionsAsync(install, install.Owner));
    }

    [Fact]
    public async Task SigningOutOnABasePageEndsTheOldSessionAndTheOldCookie()
    {
        await using var install = await Install.ExistingAsync();
        Browser before;
        await using (var old = await install.StartAsync(null, before: true))
        {
            before = old.Browser();
            using var login = await before.ApiAsync(HttpMethod.Post, "/api/v1/auth/login", new { username = "olivia", password = Install.OwnerPassword });
        }

        var oldCookie = before.OldCookie!;
        await using (var program = await install.StartAsync("all"))
        {
            var browser = await program.SignedInAsync("olivia", Install.OwnerPassword);
            browser.Cookies[Browser.OldCookieName] = oldCookie;
            Assert.True(await browser.OldIsSignedInAsync());
            var copy = browser.Copy();

            using (var signOut = await browser.PostBaseAsync("/sign-out")) Assert.Equal(HttpStatusCode.SeeOther, signOut.StatusCode);

            Assert.Null(browser.BaseCookie);
            Assert.Null(browser.OldCookie);
            Assert.False(await copy.OldIsSignedInAsync());
            Assert.Equal("0", await LiveRowsAsync(install, install.Owner));
        }

        // back on the version before, the old cookie of before the sign-out opens nothing either
        await using var back = await install.StartAsync(null, before: true);
        var returned = back.Browser();
        returned.Cookies[Browser.OldCookieName] = oldCookie;
        Assert.False(await returned.OldIsSignedInAsync());
    }

    [Fact]
    public async Task RevokingASessionEndsItOnBothSides()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync("all");
        var owner = await program.SignedInAsync("olivia", Install.OwnerPassword);
        var first = await program.SignedInAsync("ulrich", Install.MemberPassword);
        var second = await program.SignedInAsync("ulrich", Install.MemberPassword);
        var third = await program.SignedInAsync("ulrich", Install.MemberPassword);
        var fourth = await program.SignedInAsync("ulrich", Install.MemberPassword);
        foreach (var browser in new[] { owner, first, second, third, fourth }) Assert.True(await browser.OldIsSignedInAsync());

        async Task<string> RowOfAsync(Browser browser)
        {
            var id = await program.App.Services.GetRequiredService<SessionStore>().ResolveAsync(browser.BaseCookie!, false);
            return await install.ScalarAsync($"select \"PublicId\"::text from \"AccountSessions\" where \"BaseSessionId\" = '{id!.Id}'");
        }

        // the person's own list on the old side
        using (var own = await first.ApiAsync(HttpMethod.Delete, "/api/v1/sessions/" + await RowOfAsync(second))) Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.False(await second.BaseIsSignedInAsync());
        Assert.False(await second.OldIsSignedInAsync());
        // the administrator's list
        using (var admin = await owner.ApiAsync(HttpMethod.Delete, Admins + install.Member + "/sessions/" + await RowOfAsync(third))) Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
        Assert.False(await third.BaseIsSignedInAsync());
        Assert.Equal("2", await LiveBaseSessionsAsync(install, install.Member));

        // base's own list ends the row
        var ended = await program.App.Services.GetRequiredService<SessionStore>().ResolveAsync(fourth.BaseCookie!, false);
        using (var end = await first.PostBaseAsync($"/account/devices/{ended!.Id}/end")) Assert.True((int)end.StatusCode < 400, $"{(int)end.StatusCode}");
        Assert.Equal("1", await LiveRowsAsync(install, install.Member));
        Assert.False(await fourth.OldIsSignedInAsync());
    }

    [Fact]
    public async Task EndingAllOtherDevicesKeepsThisOneOnBothSides()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync("all");
        var here = await program.SignedInAsync("ulrich", Install.MemberPassword);
        var there = await program.SignedInAsync("ulrich", Install.MemberPassword);
        Assert.True(await here.OldIsSignedInAsync());
        Assert.True(await there.OldIsSignedInAsync());
        var device = await Browser.DeviceAsync(install.Db, install.Member);
        Assert.True(await Browser.DeviceWorksAsync(program, device));

        using (var end = await here.PostBaseAsync("/account/devices/end-others")) Assert.True((int)end.StatusCode < 400, $"{(int)end.StatusCode}");

        Assert.True(await here.BaseIsSignedInAsync());
        Assert.True(await here.OldIsSignedInAsync(), "the old pages keep the session it was done in");
        Assert.False(await there.BaseIsSignedInAsync());
        Assert.False(await there.OldIsSignedInAsync());
        Assert.False(await Browser.DeviceWorksAsync(program, device));
    }

    [Fact]
    public async Task DisablingAnAccountOrChangingItsRoleOnTheOldSideReachesBaseInTheSameStep()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync("all");
        var owner = await program.SignedInAsync("olivia", Install.OwnerPassword);
        var member = await program.SignedInAsync("ulrich", Install.MemberPassword);
        Assert.True(await member.OldIsSignedInAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/people")).Status);

        using (var raise = await owner.ApiAsync(HttpMethod.Put, Admins + install.Member, Account("ulrich", AccountRoleType.Owner, true))) Assert.Equal(HttpStatusCode.OK, raise.StatusCode);
        Assert.Equal("active,admin", await PersonAsync(install, install.Member));
        Assert.False(await member.BaseIsSignedInAsync(), "another role signs out");
        member = await program.SignedInAsync("ulrich", Install.MemberPassword);
        Assert.Equal(HttpStatusCode.OK, (await member.GetAsync("/people")).Status);

        // the wrong role: a demoted owner loses base's administration with the old one
        using (var lower = await owner.ApiAsync(HttpMethod.Put, Admins + install.Member, Account("ulrich", AccountRoleType.User, true))) Assert.Equal(HttpStatusCode.OK, lower.StatusCode);
        Assert.Equal("active,member", await PersonAsync(install, install.Member));
        member = await program.SignedInAsync("ulrich", Install.MemberPassword);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/people")).Status);
        Assert.True(await member.OldIsSignedInAsync());
        using (var admin = await member.ApiAsync(HttpMethod.Get, "/api/v1/admin/accounts")) Assert.True(admin.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, $"{(int)admin.StatusCode}");

        using (var disable = await owner.ApiAsync(HttpMethod.Put, Admins + install.Member, Account("ulrich", AccountRoleType.User, false))) Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
        Assert.Equal("blocked,member", await PersonAsync(install, install.Member));
        Assert.Equal("0", await LiveBaseSessionsAsync(install, install.Member));
        Assert.False(await member.BaseIsSignedInAsync());
        Assert.False(await member.OldIsSignedInAsync());
        var again = program.Browser();
        using (var refused = await again.PostBaseAsync("/sign-in", ("user", "ulrich"), ("password", Install.MemberPassword))) Assert.Null(again.BaseCookie);

        using (var enable = await owner.ApiAsync(HttpMethod.Put, Admins + install.Member, Account("ulrich", AccountRoleType.User, true))) Assert.Equal(HttpStatusCode.OK, enable.StatusCode);
        Assert.Equal("active,member", await PersonAsync(install, install.Member));

        // the last owner stays, on both sides
        using (var last = await owner.ApiAsync(HttpMethod.Put, Admins + install.Owner, Account("olivia", AccountRoleType.User, true))) Assert.Equal(HttpStatusCode.BadRequest, last.StatusCode);
        Assert.Equal("active,admin", await PersonAsync(install, install.Owner));
    }

    [Fact]
    public async Task ABasePageCannotTakeJularrsLastOwnerAway()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync("all");
        var people = program.App.Services.GetRequiredService<PeopleService>();
        var users = program.App.Services.GetRequiredService<UserStore>();
        // a second administrator of base who is nobody in Jularr
        var other = await users.CreateAsync("other", "", "made-up-secret", true, [], [Roles.Admin], false, noTotp: true);
        var sessions = program.App.Services.GetRequiredService<SessionStore>();
        var actor = (await program.App.Services.GetRequiredService<AccountService>().ResolveSessionAsync(await sessions.CreateAsync(other.Id, "192.0.2.7", "test"), false))!;
        var owner = await install.PersonAsync(install.Owner);
        var state = () => install.ScalarAsync($"select \"IsEnabled\"::text || ',' || \"AccountRoleTypeId\" from \"Accounts\" where \"Id\" = {install.Owner}");

        Assert.True((await people.SetRoleAsync(actor, owner, "member", "192.0.2.7")).Ok);
        Assert.Equal("true,1", await state());
        Assert.True((await people.SetBlockedAsync(actor, owner, true, "192.0.2.7")).Ok);
        Assert.Equal("true,1", await state());
        var admin = program.Browser();
        admin.Cookies[Browser.BaseCookieName] = await sessions.CreateAsync(other.Id, "192.0.2.7", "test");
        using (var delete = await admin.ConfirmBaseAsync($"/people/{owner}/delete", "people.delete")) { }
        Assert.NotNull(await users.FindByIdAsync(owner));
        Assert.Equal("true,1", await state());
    }

    [Fact]
    public async Task DeletingAPersonOnBasesPageEndsTheirAccountAndDevices()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync("all");
        var owner = await program.SignedInAsync("olivia", Install.OwnerPassword);
        var device = await Browser.DeviceAsync(install.Db, install.Member);
        Assert.True(await Browser.DeviceWorksAsync(program, device));
        var person = await install.PersonAsync(install.Member);

        using (var delete = await owner.ConfirmBaseAsync($"/people/{person}/delete", "people.delete"))
        {
            Assert.True((int)delete.StatusCode < 400, $"{(int)delete.StatusCode} {await delete.Content.ReadAsStringAsync()}");
        }

        Assert.Null(await program.App.Services.GetRequiredService<UserStore>().FindByIdAsync(person));
        Assert.Equal("false", await install.ScalarAsync($"select \"IsEnabled\"::text from \"Accounts\" where \"Id\" = {install.Member}"));
        Assert.False(await Browser.DeviceWorksAsync(program, device));
    }

    [Fact]
    public async Task TheOldPasswordDoorsWriteAndAcceptNothing()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync("all");
        var owner = await program.SignedInAsync("olivia", Install.OwnerPassword);
        var hashes = () => install.ScalarAsync("select string_agg(\"PasswordHash\", ',' order by \"AccountId\") || (select count(*) from \"Accounts\") from \"AccountPasswords\"");
        var before = await hashes();
        var visitor = program.Browser();

        foreach (var (who, method, path, body) in new (Browser, HttpMethod, string, object)[]
        {
            (visitor, HttpMethod.Post, "/api/v1/auth/login", new { username = "olivia", password = Install.OwnerPassword }),
            (visitor, HttpMethod.Post, "/api/v1/auth/password-reset", new { token = new string('a', 43), newPassword = "made-up-new-password-3", newPasswordConfirmation = "made-up-new-password-3" }),
            (visitor, HttpMethod.Post, "/api/v1/auth/plex", new { }),
            (visitor, HttpMethod.Post, "/api/v1/setup/owner", new { username = "made-up", profileName = "made-up", password = "made-up-new-password-3", passwordConfirmation = "made-up-new-password-3", uiLocaleId = 1 }),
            (owner, HttpMethod.Put, "/api/v1/account/password", new { currentPassword = Install.OwnerPassword, newPassword = "made-up-new-password-3", newPasswordConfirmation = "made-up-new-password-3" }),
            (owner, HttpMethod.Post, "/api/v1/admin/accounts/" + install.Member + "/password-link", new { }),
        })
        {
            using var response = await who.ApiAsync(method, path, body);
            var answer = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest && answer.Contains("sign_in_elsewhere", StringComparison.Ordinal), $"{path}: {(int)response.StatusCode} {answer}");
        }

        using (var page = await owner.SubmitOldFormAsync("/Account/Sessions", "/Settings?handler=Password", ("currentPassword", Install.OwnerPassword), ("newPassword", "made-up-new-password-3"), ("newPasswordConfirmation", "made-up-new-password-3")))
        {
            Assert.Equal("/account/password", page.Headers.Location?.OriginalString);
        }

        Assert.Equal(before, await hashes());
        Assert.Equal("0", await install.ScalarAsync("select count(*)::text from \"AccountAuthChallenges\""));
    }

    [Fact]
    public async Task APasswordChangedOnBaseEndsTheOtherSessionsOnTheOldSide()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync("all");
        var here = await program.SignedInAsync("ulrich", Install.MemberPassword);
        var there = await program.SignedInAsync("ulrich", Install.MemberPassword);
        Assert.True(await here.OldIsSignedInAsync());
        Assert.True(await there.OldIsSignedInAsync());
        var accounts = program.App.Services.GetRequiredService<AccountService>();
        var who = (await accounts.ResolveSessionAsync(here.BaseCookie!, false))!;

        Assert.True((await accounts.ChangePasswordAsync(who, Install.MemberPassword, "made-up-brand-new-password-7", "192.0.2.7")).Ok);

        Assert.True(await here.OldIsSignedInAsync());
        Assert.False(await there.OldIsSignedInAsync());
    }

    [Theory]
    [InlineData("off")]
    [InlineData("all")]
    public async Task APairedDeviceAndItsTokenWorkWithTheSwitchOnAndOff(string areas)
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync(areas);
        var token = await Browser.DeviceAsync(install.Db, install.Member);
        Assert.True(await Browser.DeviceWorksAsync(program, token));
        Assert.False(await Browser.DeviceWorksAsync(program, token[..^2] + "xx"));
    }

    [Fact]
    public async Task ABrowserPairedByTheCodeKeepsItsSignInWithTheSwitchOn()
    {
        await using var install = await Install.ExistingAsync();
        await install.Db.ExecAsync("update \"InstanceModules\" set \"IsEnabled\" = true where \"Key\" = 'Devices'");
        await using var program = await install.StartAsync("all");
        var television = program.Browser();
        using (var start = await television.SubmitOldFormAsync("/Devices/Link", "/Devices/Link")) Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var code = Uri.UnescapeDataString(television.Cookies[ServiceApi.DevicePairingCookieName]).Split('.')[1];
        var phone = await program.SignedInAsync("ulrich", Install.MemberPassword);
        long id;
        using (var inspect = await phone.ApiAsync(HttpMethod.Post, "/api/v1/devices/approvals/inspection", new { code }))
        {
            Assert.Equal(HttpStatusCode.OK, inspect.StatusCode);
            using var request = JsonDocument.Parse(await inspect.Content.ReadAsStringAsync());
            id = request.RootElement.GetProperty("id").GetInt64();
        }

        using (var approve = await phone.ApiAsync(HttpMethod.Post, "/api/v1/devices/approvals", new { id, code })) Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        await television.GetAsync("/Devices/Link");

        Assert.NotNull(television.OldCookie);
        Assert.True(await television.OldIsSignedInAsync());
    }

    [Fact]
    public async Task WhatChangedWhileTheSwitchWasOffReachesBaseAtTheNextStart()
    {
        await using var install = await Install.ExistingAsync();
        await using (var first = await install.StartAsync("all")) { }
        await install.Db.ExecAsync($"update \"Accounts\" set \"IsEnabled\" = false where \"Id\" = {install.Member}");

        await using var program = await install.StartAsync("all");

        Assert.Equal("blocked,member", await PersonAsync(install, install.Member));
    }
}
