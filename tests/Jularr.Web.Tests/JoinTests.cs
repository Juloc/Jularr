using System.Net;
using Base.Accounts;
using Base.Web.Settings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

/// <summary>Stages 1.4 and 1.5 in the new host: the old sign-in addresses lead to base's pages, the registration mode is the owner's choice, and a person who joins through base gets a Jularr account.</summary>
public sealed class JoinTests
{
    private const string Password = "made-up-join-password-4";

    private static async Task<(HttpStatusCode Status, string? Location)> GetAsync(WebApplication app, string path)
    {
        using var client = app.GetTestClient();
        using var response = await client.GetAsync(path);
        return (response.StatusCode, response.Headers.Location?.ToString());
    }

    // the account a person was given, as "username,role,enabled,profiles"; nothing when the person has none
    private static Task<List<string>> AccountOfAsync(TestDatabase db, Guid person) => db.ColumnAsync($"""
        select a."Username" || ',' || t."Key" || ',' || a."IsEnabled"::text || ',' || (select count(*) from "AccountProfiles" p where p."AccountId" = a."Id")
        from "AccountBaseUsers" m join "Accounts" a on a."Id" = m."AccountId" join "AccountRoleTypes" t on t."Id" = a."AccountRoleTypeId"
        where m."BaseUserId" = '{person}'
        """);

    private static async Task<SessionIdentity> AdminAsync(WebApplication app)
    {
        var admin = await app.Services.GetRequiredService<UserStore>().CreateAsync("owner", "", "made-up-secret", true, [], [Roles.Admin], false, noTotp: true);
        var token = await app.Services.GetRequiredService<SessionStore>().CreateAsync(admin.Id, "192.0.2.7", "test");
        return (await app.Services.GetRequiredService<AccountService>().ResolveSessionAsync(token, false))!;
    }

    [Fact]
    public async Task OldSignInAddressesLeadToBasesPages()
    {
        await using var db = await TestDatabase.CreateAsync();
        await using var app = await DownloadsPageTests.StartAsync(db);

        Assert.Equal((HttpStatusCode.SeeOther, "/sign-in?next=%2Fcalendar%3Fday%3D2"), await GetAsync(app, "/Account/Login?ReturnUrl=%2Fcalendar%3Fday%3D2"));
        // a way back that leaves this server is dropped
        Assert.Equal((HttpStatusCode.SeeOther, "/sign-in"), await GetAsync(app, "/Account/Login?ReturnUrl=https%3A%2F%2Fexample.com%2F"));
        Assert.Equal((HttpStatusCode.SeeOther, "/sign-in"), await GetAsync(app, "/Account/Login?ReturnUrl=%2F%2Fexample.com"));
        Assert.Equal((HttpStatusCode.SeeOther, "/register"), await GetAsync(app, "/Account/Register"));
        Assert.Equal((HttpStatusCode.SeeOther, "/sign-in"), await GetAsync(app, "/Account/ResetPassword?token=made-up"));
        Assert.Equal((HttpStatusCode.SeeOther, "/account"), await GetAsync(app, "/Account/Logout"));
        Assert.Equal((HttpStatusCode.SeeOther, "/account"), await GetAsync(app, "/Account/Sessions"));
        Assert.Equal((HttpStatusCode.SeeOther, "/"), await GetAsync(app, "/Account/AccessDenied"));
        Assert.Equal((HttpStatusCode.SeeOther, "/"), await GetAsync(app, "/Error/404"));
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(app, "/Account/Nothing")).Status);
        // base's own account pages keep their place
        Assert.NotEqual("/account", (await GetAsync(app, "/account/password")).Location);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheRegistrationModeIsApprovalUntilTheOwnerChoosesAnother()
    {
        await using var db = await TestDatabase.CreateAsync();
        await using (var app = await DownloadsPageTests.StartAsync(db))
        {
            Assert.Equal(RegistrationMode.Approval, app.Services.GetRequiredService<RegistrationPolicy>().Mode);
            Assert.Equal("\"approval\"", (await app.Services.GetRequiredService<SettingsStore>().GetInstanceAsync())[RegistrationPolicy.SettingKey]);
            await app.Services.GetRequiredService<SettingsStore>().SetInstanceAsync(RegistrationPolicy.SettingKey, "\"invite\"");
            await app.StopAsync();
        }

        await using var again = await DownloadsPageTests.StartAsync(db);
        Assert.Equal(RegistrationMode.Invite, again.Services.GetRequiredService<RegistrationPolicy>().Mode);
        await again.StopAsync();
    }

    [Fact]
    public async Task AnInvitedPersonGetsAnAccountWithItsProfileOnceAndNeverAnOldOne()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await OldAccounts.AddAsync(db, "olivia", "owner", true, null);
        // an old account that was never imported holds the name the new person picks
        await OldAccounts.AddAsync(db, "nina", "user", true, null);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var admin = await AdminAsync(app);
        var people = app.Services.GetRequiredService<PeopleService>();

        var made = await people.CreateAsync(admin, "nina", "member", "192.0.2.7");
        Assert.True(made.Ok);
        var person = made.Value.Person.Id;
        Assert.Empty(await AccountOfAsync(db, person));
        Assert.True((await people.BeginInviteAsync(made.Value.Invite.Token, Password, "192.0.2.7")).Ok);
        Assert.True((await people.FinishInviteAsync(made.Value.Invite.Token, null, "192.0.2.7", "test", later: true)).Ok);

        // a new account under a free name (the old "nina" stays the old one's), with its one profile
        Assert.Equal(["nina2,user,true,1"], await AccountOfAsync(db, person));
        Assert.Equal(["1"], await db.ColumnAsync("""select count(*)::text from "Accounts" where "Username" = 'nina'"""));
        // a repeat makes nothing
        Assert.NotNull(await app.Services.GetRequiredService<Jularr.Backend.Service.Core.PersonChangeAccounts>().JoinAsync(person, "nina", Jularr.Backend.Data.Enums.Account.AccountRoleType.User, default));
        Assert.Equal(["3"], await db.ColumnAsync("""select count(*)::text from "Accounts" """));
        await app.StopAsync();
    }

    [Fact]
    public async Task ARegistrationGetsItsAccountOnlyWhenTheOwnerApproves()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await OldAccounts.AddAsync(db, "olivia", "owner", true, null);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var admin = await AdminAsync(app);
        var registration = app.Services.GetRequiredService<RegistrationService>();

        var begun = await registration.BeginAsync("mara", Password, null, "192.0.2.9");
        Assert.True(begun.Ok);
        var code = Totp.Hotp(Base32.Decode(begun.Value.Secret), DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        var finished = await registration.FinishAsync("mara", code, null, "192.0.2.9", "test");
        Assert.True(finished.Ok);
        Assert.True(finished.Value.Pending);
        var person = Guid.Parse((await db.ColumnAsync("select id::text from base.users where name = 'mara'")).Single());
        Assert.Empty(await AccountOfAsync(db, person));

        Assert.True((await registration.ApproveAsync(admin, person, "192.0.2.7")).Ok);
        Assert.Equal(["mara,user,true,1"], await AccountOfAsync(db, person));
        await app.StopAsync();
    }

    [Fact]
    public async Task NoOwnerYetRefusesTheJoinAndKeepsNothingOfThePerson()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var admin = await AdminAsync(app);
        var people = app.Services.GetRequiredService<PeopleService>();

        var made = await people.CreateAsync(admin, "early", "member", "192.0.2.7");
        Assert.True((await people.BeginInviteAsync(made.Value.Invite.Token, Password, "192.0.2.7")).Ok);
        var finished = await people.FinishInviteAsync(made.Value.Invite.Token, null, "192.0.2.7", "test", later: true);
        Assert.False(finished.Ok);
        Assert.Equal(JoinHook.NotReady, finished.Error!.Code);
        // the invitation was not used up: the person is still invited and has no account
        Assert.Equal(["invited"], await db.ColumnAsync($"select state from base.users where id = '{made.Value.Person.Id}'"));
        Assert.Empty(await db.ColumnAsync("""select "Id"::text from "Accounts" """));
        await app.StopAsync();
    }
}
