using System.Net;
using Jularr.Backend.Data.Enums.Account;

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
}
