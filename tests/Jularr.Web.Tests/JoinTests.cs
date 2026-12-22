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

    private static async Task<RegistrationMode> ModeAfterStartAsync(TestDatabase db)
    {
        await using var app = await DownloadsPageTests.StartAsync(db);
        var mode = app.Services.GetRequiredService<RegistrationPolicy>().Mode;
        await app.StopAsync();
        return mode;
    }

    [Fact]
    public async Task AFreshInstallationGetsApprovalAndAChosenModeStays()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using (var app = await DownloadsPageTests.StartAsync(db))
        {
            Assert.Equal(RegistrationMode.Approval, app.Services.GetRequiredService<RegistrationPolicy>().Mode);
            Assert.Equal("\"approval\"", (await app.Services.GetRequiredService<SettingsStore>().GetInstanceAsync())[RegistrationPolicy.SettingKey]);
            await app.Services.GetRequiredService<SettingsStore>().SetInstanceAsync(RegistrationPolicy.SettingKey, "\"invite\"");
            await app.StopAsync();
        }

        Assert.Equal(RegistrationMode.Invite, await ModeAfterStartAsync(db));
    }

    [Fact]
    public async Task AnUpgradeKeepsTheOldRegistrationAndNeverOpensItByItself()
    {
        // an installation that ran before (its first owner exists) with the old module Registration off: nobody comes in alone, and that is stored
        await using var closed = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(closed);
        await closed.ExecAsync("""UPDATE "InstanceSetupState" SET "OwnerCreatedAt" = now()""");
        Assert.Equal(RegistrationMode.Invite, await ModeAfterStartAsync(closed));
        Assert.Equal(["\"invite\""], await closed.ColumnAsync("select value::text from base.instance_settings where key = 'people.registration'"));

        // with the old module on, strangers kept asking for the owner's approval
        await using var open = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(open);
        await open.ExecAsync("""UPDATE "InstanceSetupState" SET "OwnerCreatedAt" = now(); UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Registration'""");
        Assert.Equal(RegistrationMode.Approval, await ModeAfterStartAsync(open));

        // without Jularr's tables nothing is stored
        await using var empty = await TestDatabase.CreateAsync();
        Assert.Equal(RegistrationMode.Invite, await ModeAfterStartAsync(empty));
        Assert.Empty(await empty.ColumnAsync("select value::text from base.instance_settings where key = 'people.registration'"));
    }

    [Fact]
    public async Task AnInvitedPersonGetsAnAccountWithItsProfileOnceAndNeverAnOldOne()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await OldAccounts.AddAsync(db, "olivia", "owner", true, null);
        await db.ExecAsync("""UPDATE "InstanceSetupState" SET "OwnerCreatedAt" = now()""");
        // an old account that was never imported (spelled with a capital: names are compared without case) holds the name the new person picks
        await OldAccounts.AddAsync(db, "Nina", "user", true, null);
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
        Assert.Equal(["3"], await db.ColumnAsync("""select count(*)::text from "Accounts" """));
        // the profile is the account's main profile, in the instance's language
        Assert.Equal(["1"], await db.ColumnAsync($"""select count(*)::text from "Accounts" a join "AccountBaseUsers" m on m."AccountId" = a."Id" join "Profiles" p on p."Id" = a."PwaMainProfileId" where m."BaseUserId" = '{person}'"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task ARegistrationGetsItsAccountOnlyWhenTheOwnerApproves()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await OldAccounts.AddAsync(db, "olivia", "owner", true, null);
        await db.ExecAsync("""UPDATE "InstanceSetupState" SET "OwnerCreatedAt" = now(); UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Registration'""");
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
    public async Task BeforeTheFirstOwnerNoJoinMakesAnAccountNotEvenAnInvitedAdministrator()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var admin = await AdminAsync(app);
        var people = app.Services.GetRequiredService<PeopleService>();

        foreach (var (name, role) in new[] { ("early", "member"), ("boss", Roles.Admin) })
        {
            var made = await people.CreateAsync(admin, name, role, "192.0.2.7");
            Assert.True((await people.BeginInviteAsync(made.Value.Invite.Token, Password, "192.0.2.7")).Ok);
            var finished = await people.FinishInviteAsync(made.Value.Invite.Token, null, "192.0.2.7", "test", later: true);
            Assert.False(finished.Ok);
            Assert.Equal(JoinHook.NotReady, finished.Error!.Code);
            // the invitation was not used up: the person is still invited and has no account
            Assert.Equal(["invited"], await db.ColumnAsync($"select state from base.users where id = '{made.Value.Person.Id}'"));
        }

        Assert.Empty(await db.ColumnAsync("""select "Id"::text from "Accounts" """));
        Assert.Equal(["false"], await db.ColumnAsync("""select ("OwnerCreatedAt" is not null)::text from "InstanceSetupState" """));
        await app.StopAsync();
    }

    [Fact]
    public async Task TheJoinCommitsAndRollsBackWithTheTransactionItIsHandedAndPutsItsPathBack()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await OldAccounts.AddAsync(db, "olivia", "owner", true, null);
        await db.ExecAsync("""UPDATE "InstanceSetupState" SET "OwnerCreatedAt" = now()""");
        await using var app = await DownloadsPageTests.StartAsync(db);
        var accounts = app.Services.GetRequiredService<Jularr.Backend.Service.Core.PersonChangeAccounts>();
        var (rolledBack, committed) = (Guid.NewGuid(), Guid.NewGuid());

        foreach (var (person, commit) in new[] { (rolledBack, false), (committed, true) })
        {
            // a connection that lives in base's schema, as base's own transaction does
            await using var conn = new Npgsql.NpgsqlConnection(new Npgsql.NpgsqlConnectionStringBuilder(db.Connection) { SearchPath = "base", Pooling = false }.ConnectionString);
            await conn.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            Assert.NotNull(await accounts.JoinAsync(Base.Data.SqlTx.Over(conn, tx), person, commit ? "kept" : "undone", Jularr.Backend.Data.Enums.Account.AccountRoleType.User, default));
            await using (var path = new Npgsql.NpgsqlCommand("select current_setting('search_path')", conn, tx))
                Assert.Equal("base", await path.ExecuteScalarAsync());
            if (commit) await tx.CommitAsync(); else await tx.RollbackAsync();
        }

        Assert.Empty(await AccountOfAsync(db, rolledBack));
        Assert.Empty(await db.ColumnAsync("""select "Id"::text from "Accounts" where "Username" = 'undone'"""));
        Assert.Equal(["kept,user,true,1"], await AccountOfAsync(db, committed));
        await app.StopAsync();
    }
}
