using System.Net;
using Base.Accounts;
using Jularr.Backend.Data.Enums.Account;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

/// <summary>
/// Switching the new pages on again after a time without them, or after a restore: what changed meanwhile reaches base, an enabled Owner administers it
/// in the end, and nobody keeps more there than the account allows.
/// </summary>
public sealed class OneProgramReturnTests
{
    private const string Admins = "/api/v1/admin/accounts/";
    private const string NewPassword = "made-up-changed-password-3";

    private static Task<string> PersonAsync(Install install, long account) => install.ScalarAsync(
        $"select u.state || ',' || u.roles[1] from base.users u join \"AccountBaseUsers\" m on m.\"BaseUserId\" = u.id where m.\"AccountId\" = {account}");

    private static Task<string> SessionsAsync(Install install, long account) => install.ScalarAsync(
        $"select count(*)::text from base.sessions s join \"AccountBaseUsers\" m on m.\"BaseUserId\" = s.user_id where m.\"AccountId\" = {account}");

    private static Task RoleAsync(Install install, long account, string role) =>
        install.Db.ExecAsync($"update \"Accounts\" set \"AccountRoleTypeId\" = (select \"Id\" from \"AccountRoleTypes\" where \"Key\" = '{role}') where \"Id\" = {account}");

    private static Task DisableAsync(Install install, long account) => install.Db.ExecAsync($"update \"Accounts\" set \"IsEnabled\" = false where \"Id\" = {account}");

    private static async Task<bool> SignsInAsync(Running program, string name, string password)
    {
        var browser = program.Browser();
        using var response = await browser.PostBaseAsync("/sign-in", ("user", name), ("password", password));
        return browser.BaseCookie is not null;
    }

    [Theory]
    [InlineData("olivia")]
    [InlineData("oskar")]
    public async Task OfTwoOwnersTheOneDisabledMeanwhileIsBlockedWhoeverHadSignedIn(string signedIn)
    {
        await using var install = await Install.ExistingAsync();
        var second = await OldAccounts.AddAsync(install.Db, "oskar", "owner", true, Install.OwnerPassword);
        await JularrSchema.ProfilesAsync(install.Db);
        await using (var program = await install.StartAsync("all"))
        {
            await program.SignedInAsync(signedIn, Install.OwnerPassword);
        }

        await DisableAsync(install, second);
        await using var again = await install.StartAsync("all");

        Assert.Null(again.Failure);
        Assert.Equal("blocked,admin", await PersonAsync(install, second));      // the role follows the account, which is still an Owner
        Assert.Equal("active,admin", await PersonAsync(install, install.Owner));
        Assert.False(await SignsInAsync(again, "oskar", Install.OwnerPassword));
    }

    [Fact]
    public async Task AnOwnershipHandedOverMeanwhileMovesTheAdministrationOnBase()
    {
        await using var install = await Install.ExistingAsync();
        await using (var program = await install.StartAsync("all"))
        {
            await program.SignedInAsync("olivia", Install.OwnerPassword);     // the new owner never signed in on base
        }

        await RoleAsync(install, install.Member, "owner");
        await RoleAsync(install, install.Owner, "user");
        await using var again = await install.StartAsync("all");

        Assert.Null(again.Failure);
        Assert.Equal("active,admin", await PersonAsync(install, install.Member));
        Assert.Equal("active,member", await PersonAsync(install, install.Owner));
        var former = await again.SignedInAsync("olivia", Install.OwnerPassword);
        Assert.Equal(HttpStatusCode.Forbidden, (await former.GetAsync("/people")).Status);
    }

    [Fact]
    public async Task SessionsEndedAndPasswordsChangedMeanwhileCountOnBaseToo()
    {
        await using var install = await Install.ExistingAsync();
        Browser owner, member;
        await using (var program = await install.StartAsync("all"))
        {
            owner = await program.SignedInAsync("olivia", Install.OwnerPassword);
            member = await program.SignedInAsync("ulrich", Install.MemberPassword);
            Assert.True(await owner.OldIsSignedInAsync());
        }

        await using (var off = await install.StartAsync(null))
        {
            Assert.False(await owner.Copy(off.App).OldIsSignedInAsync(), "a base session opens nothing while base is not the sign-in");
        }

        await install.Db.ExecAsync($"update \"AccountSessions\" set \"RevokedAt\" = now() where \"AccountId\" = {install.Owner}");
        await install.Db.ExecAsync($"update \"AccountPasswords\" set \"PasswordHash\" = '{OldAccounts.Hash(NewPassword)}', \"ChangedAt\" = now() where \"AccountId\" = {install.Member}");

        await using (var again = await install.StartAsync("all"))
        {
            Assert.False(await owner.Copy(again.App).BaseIsSignedInAsync());
            Assert.False(await member.Copy(again.App).BaseIsSignedInAsync());
            Assert.False(await SignsInAsync(again, "ulrich", Install.MemberPassword));
            Assert.True(await SignsInAsync(again, "ulrich", NewPassword));
        }

        // taken over once: the next start ends nothing
        var sessions = await SessionsAsync(install, install.Member);
        await using var later = await install.StartAsync("all");
        Assert.Equal(sessions, await SessionsAsync(install, install.Member));
        Assert.True(await SignsInAsync(later, "ulrich", NewPassword));
    }

    [Fact]
    public async Task AfterARestoreFromBeforeTheSwitchThePeopleOfTheImportAreTheirAccountsAgain()
    {
        await using var install = await Install.ExistingAsync();
        await using (var program = await install.StartAsync("all"))
        {
            await program.SignedInAsync("ulrich", Install.MemberPassword);     // the person's hash is base's own now
        }

        var member = await install.PersonAsync(install.Member);
        await install.Db.ExecAsync("delete from \"AccountBaseUsers\"");

        await using var again = await install.StartAsync("all");

        Assert.Null(again.Failure);
        Assert.Equal(member, await install.PersonAsync(install.Member));
        Assert.Equal("2", await install.ScalarAsync("select count(*)::text from base.users"));
    }

    [Fact]
    public async Task APersonAndTheMappingAreStoredTogether()
    {
        await using var install = await Install.ExistingAsync();
        await install.Db.ExecAsync("""
            create function refuse_mapping() returns trigger language plpgsql as $$ begin raise exception 'made-up failure'; end $$;
            create trigger refuse_mapping before insert on "AccountBaseUsers" for each row execute function refuse_mapping();
            """);

        await using var program = await install.StartAsync("all");

        Assert.NotNull(program.Failure);
        Assert.Equal("0", await install.ScalarAsync("select count(*)::text from base.users"));
    }

    [Fact]
    public async Task WithoutAnOwnerWhoCanAdministerBaseTheProgramDoesNotStart()
    {
        await using var install = await Install.ExistingAsync();
        await install.Db.ExecAsync($"delete from \"AccountPasswords\" where \"AccountId\" = {install.Owner}");     // no password: not imported

        await using var program = await install.StartAsync("all");

        Assert.Equal("new_pages_failed", program.Failure?.Code);
    }

    [Fact]
    public async Task AnAccountWhosePersonIsBlockedOnBaseIsDisabledAtTheStart()
    {
        await using var install = await Install.ExistingAsync();
        await using (var program = await install.StartAsync("all")) { }
        await install.Db.ExecAsync($"update base.users set state = 'blocked' where id = '{await install.PersonAsync(install.Member)}'");

        var logs = new Logged();
        await using var again = await install.StartAsync("all", logs: logs);

        Assert.Equal("false", await install.ScalarAsync($"select \"IsEnabled\"::text from \"Accounts\" where \"Id\" = {install.Member}"));
        Assert.Contains($"The account {install.Member} is disabled", logs.All, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABackupHoldsBasesSecretKey()
    {
        await using var install = await Install.ExistingAsync();
        Directory.CreateDirectory(Path.Combine(install.Data, "base"));
        await File.WriteAllTextAsync(Path.Combine(install.Data, "base", "secret.key"), "made-up-key");

        await using var program = await install.StartAsync("all");

        var backup = Assert.Single(Directory.GetDirectories(install.Backups));
        Assert.Equal("made-up-key", await File.ReadAllTextAsync(Path.Combine(backup, "base-secret.key")));
    }

    [Fact]
    public async Task AnInstallationWithPeopleIsNotOfferedTheFirstSetup()
    {
        await using var install = await Install.ExistingAsync();
        var logs = new Logged();
        await using var program = await install.StartAsync("all", logs: logs);

        Assert.DoesNotContain("FIRST SETUP", logs.All, StringComparison.Ordinal);
        Assert.DoesNotContain("TEST-CODE-0000", logs.All, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARoleIsRaisedOnBaseOnlyWhenTheAccountIsCommitted()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync("all");
        var owner = await program.SignedInAsync("olivia", Install.OwnerPassword);
        await install.Db.ExecAsync("""
            create function refuse_commit() returns trigger language plpgsql as $$ begin raise exception 'made-up failure'; end $$;
            create constraint trigger refuse_commit after update on "Accounts" deferrable initially deferred for each row execute function refuse_commit();
            """);

        using (var raise = await owner.ApiAsync(HttpMethod.Put, Admins + install.Member,
            new { displayName = "ulrich", accountRoleTypeId = (int)AccountRoleType.Owner, isEnabled = true, mayConfirmSources = (bool?)null, transcodingPriority = (bool?)null }))
        {
            Assert.False(raise.IsSuccessStatusCode);
        }

        Assert.Equal("active,member", await PersonAsync(install, install.Member));
    }

    [Fact]
    public async Task SwitchedOffAgainTheStartSaysWhoseReplacedPasswordCountsNoLonger()
    {
        await using var install = await Install.ExistingAsync();
        await using (var program = await install.StartAsync("all")) { }
        await install.Db.ExecAsync($"""
            insert into base.account_audit (at, user_name, event, user_id)
            select now() + interval '1 second', u.name, 'password.changed', u.id from base.users u where u.id = '{await install.PersonAsync(install.Member)}'
            """);
        var logs = new Logged();

        await using var off = await install.StartAsync(null, logs: logs);

        Assert.Null(off.Failure);
        Assert.Contains($"the account(s) {install.Member} replaced their password", logs.All, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SigningOutWithTheSwitchOffEndsBasesSessionOfThisBrowserToo()
    {
        await using var install = await Install.ExistingAsync();
        Browser browser;
        await using (var program = await install.StartAsync("all"))
        {
            browser = await program.SignedInAsync("ulrich", Install.MemberPassword);
        }

        await using (var off = await install.StartAsync(null))
        {
            var here = browser.Copy(off.App);
            using (var login = await here.ApiAsync(HttpMethod.Post, "/api/v1/auth/login", new { username = "ulrich", password = Install.MemberPassword })) Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            using (var logout = await here.SubmitOldFormAsync("/Account/Logout", "/Account/Logout")) Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
            Assert.Null(here.BaseCookie);
        }

        Assert.Equal("0", await SessionsAsync(install, install.Member));
        await using var again = await install.StartAsync("all");
        Assert.False(await browser.Copy(again.App).BaseIsSignedInAsync());
    }

    [Fact]
    public async Task APersonOfTheImportWhoComesAfterMonthsStillSignsIn()
    {
        await using var install = await Install.ExistingAsync();
        await using (var program = await install.StartAsync("all")) { }
        await install.Db.ExecAsync("update base.users set imported_at = now() - interval '40 days' where imported");

        await using var again = await install.StartAsync("all");

        Assert.True(await SignsInAsync(again, "ulrich", Install.MemberPassword));
    }

    [Fact]
    public async Task AFurtherOwnerIsNotRaisedOnBaseWhileAnOwnerAdministersIt()
    {
        await using var install = await Install.ExistingAsync();
        await using (var program = await install.StartAsync("all"))
        {
            await program.SignedInAsync("olivia", Install.OwnerPassword);
        }

        await RoleAsync(install, install.Member, "owner");
        var logs = new Logged();
        await using var again = await install.StartAsync("all", logs: logs);

        Assert.Null(again.Failure);
        Assert.Equal("active,member", await PersonAsync(install, install.Member));
        Assert.Contains("another Owner is one", logs.All, StringComparison.Ordinal);
    }

    private static Task OldPasswordAsync(Install install, long account, string password, string changedAt) =>
        install.Db.ExecAsync($"update \"AccountPasswords\" set \"PasswordHash\" = '{OldAccounts.Hash(password)}', \"ChangedAt\" = {changedAt} where \"AccountId\" = {account}");

    [Fact]
    public async Task AnOlderPasswordThanTheOneSeenBeforeReplacesNothing()
    {
        await using var install = await Install.ExistingAsync();
        await using (var program = await install.StartAsync("all")) { }
        await OldPasswordAsync(install, install.Member, NewPassword, "now()");
        await using (var program = await install.StartAsync("all")) { }
        // as a restored database brings it back
        await OldPasswordAsync(install, install.Member, Install.MemberPassword, "now() - interval '1 day'");

        await using var again = await install.StartAsync("all");

        Assert.True(await SignsInAsync(again, "ulrich", NewPassword));
        Assert.False(await SignsInAsync(again, "ulrich", Install.MemberPassword));
    }

    [Fact]
    public async Task APasswordSetOnBaseMeanwhileStaysAndOnlyTheSessionsEnd()
    {
        await using var install = await Install.ExistingAsync();
        const string OnBase = "made-up-password-set-on-base-4";
        Browser member;
        await using (var program = await install.StartAsync("all"))
        {
            member = await program.SignedInAsync("ulrich", Install.MemberPassword);
            var users = program.App.Services.GetRequiredService<UserStore>();
            var person = (await users.FindByNameAsync("ulrich"))!;
            await users.SetPasswordAsync(person.Id, await program.App.Services.GetRequiredService<PasswordHasher>().HashAsync(OnBase), endSessions: false);
            await program.App.Services.GetRequiredService<AuditStore>().AddAsync(person.Name, "password.changed");
        }

        await OldPasswordAsync(install, install.Member, NewPassword, "now()");
        var logs = new Logged();
        await using var again = await install.StartAsync("all", logs: logs);

        Assert.False(await member.Copy(again.App).BaseIsSignedInAsync());
        Assert.True(await SignsInAsync(again, "ulrich", OnBase));
        Assert.False(await SignsInAsync(again, "ulrich", NewPassword));
        Assert.Contains("it stays, their sessions ended", logs.All, StringComparison.Ordinal);
    }

    private static async Task SetOnBaseAsync(Running program, string name, string password)
    {
        var users = program.App.Services.GetRequiredService<UserStore>();
        var person = (await users.FindByNameAsync(name))!;
        await users.SetPasswordAsync(person.Id, await program.App.Services.GetRequiredService<PasswordHasher>().HashAsync(password), endSessions: false);
        await program.App.Services.GetRequiredService<AuditStore>().AddAsync(person.Name, "password.changed");
    }

    [Fact]
    public async Task APasswordSetOnBaseStaysThroughALaterSwitchOffToo()
    {
        await using var install = await Install.ExistingAsync();
        const string OnBase = "made-up-password-set-on-base-4";
        await using (var program = await install.StartAsync("all"))
        {
            await SetOnBaseAsync(program, "ulrich", OnBase);
        }

        await OldPasswordAsync(install, install.Member, NewPassword, "now()");
        await using (var program = await install.StartAsync("all")) { }
        await OldPasswordAsync(install, install.Member, Install.MemberPassword, "now()");

        await using var again = await install.StartAsync("all");

        Assert.True(await SignsInAsync(again, "ulrich", OnBase));
    }

    [Fact]
    public async Task APasswordBaseMayNotReplaceEndsTheSessionsAllTheSame()
    {
        await using var install = await Install.ExistingAsync();
        Browser member;
        await using (var program = await install.StartAsync("all"))
        {
            member = await program.SignedInAsync("ulrich", Install.MemberPassword);
        }

        // a passkey alone: no password of an import goes to such a person
        await install.Db.ExecAsync($"update base.users set password_hash = '' where id = '{await install.PersonAsync(install.Member)}'");
        await OldPasswordAsync(install, install.Member, NewPassword, "now()");
        await using var again = await install.StartAsync("all");

        Assert.False(await member.Copy(again.App).BaseIsSignedInAsync());
        Assert.False(await SignsInAsync(again, "ulrich", NewPassword));
    }

    [Fact]
    public async Task ASessionThatNeverOpenedAnOldPageEndsWhenTheAccountSignedOutMeanwhile()
    {
        await using var install = await Install.ExistingAsync();
        Browser used, unused, owner;
        await using (var program = await install.StartAsync("all"))
        {
            used = await program.SignedInAsync("ulrich", Install.MemberPassword);
            unused = await program.SignedInAsync("ulrich", Install.MemberPassword);
            owner = await program.SignedInAsync("olivia", Install.OwnerPassword);
            Assert.True(await used.OldIsSignedInAsync());
        }

        await install.Db.ExecAsync($"update \"AccountSessions\" set \"RevokedAt\" = now() where \"AccountId\" = {install.Member}");
        await using var again = await install.StartAsync("all");

        Assert.False(await unused.Copy(again.App).BaseIsSignedInAsync());
        Assert.True(await owner.Copy(again.App).BaseIsSignedInAsync());
    }
}
