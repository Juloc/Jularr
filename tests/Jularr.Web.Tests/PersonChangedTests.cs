using System.Net;
using Base.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

/// <summary>Stage 1.3b: changes made through base's own services reach Jularr's account (the hook is called by base, never by hand).</summary>
public sealed class PersonChangedTests
{
    // made-up values for tests only
    private static readonly string Key = Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray());
    private const string Password = "made-up-old-password-1";
    private const string NewPassword = "made-up-brand-new-password-7";

    private sealed class ClientFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, n) => { ctx.Connection.RemoteIpAddress ??= IPAddress.Parse("192.0.2.7"); return n(ctx); });
            next(app);
        };
    }

    // An admin (the actor), a member (the person who is changed) and a person without an account; the member's account has one row of each kind.
    private sealed record Setup(TestDatabase Db, WebApplication App, SessionIdentity Admin, long Account, Guid Person)
    {
        public PeopleService People => App.Services.GetRequiredService<PeopleService>();
        public Task<List<string>> State() => Db.ColumnAsync($"select \"IsEnabled\"::text || ',' || \"CredentialRevision\" || ',' || t.\"Key\" || ',' || (select count(*) from \"AccountSessions\" s where s.\"AccountId\" = a.\"Id\" and s.\"RevokedAt\" is null) from \"Accounts\" a join \"AccountRoleTypes\" t on t.\"Id\" = a.\"AccountRoleTypeId\" where a.\"Id\" = {Account}");
    }

    private static async Task<Setup> StartAsync()
    {
        var db = await TestDatabase.CreateAsync();
        await OldAccounts.InstallAsync(db);
        await OldAccounts.AddAsync(db, "olivia", "owner", true, Password);
        var account = await OldAccounts.AddAsync(db, "ulrich", "user", true, Password);
        var app = JularrWebHost.Build([], b =>
        {
            b.Configuration["BASE_DB"] = db.Connection;
            b.Configuration["BASE_SECRET_KEY"] = Key;
            b.Configuration["BASE_SETUP_CODE"] = "TEST-CODE-0000";
            b.Configuration[AccountImport.SwitchName] = "true";
            b.WebHost.UseTestServer();
            b.Services.AddTransient<IStartupFilter, ClientFilter>();
        });
        await JularrWebHost.StartAsync(app);
        var admin = await SignInAsync(app, "olivia");
        var person = Guid.Parse((await db.ColumnAsync($"select \"BaseUserId\"::text from \"AccountBaseUsers\" where \"AccountId\" = {account}")).Single());
        // one browser row (base session), one old cookie row and one device row, all live
        await db.ExecAsync($"""
            insert into "AccountSessions" ("AccountId", "BaseSessionId", "ExpiresAt", "CredentialRevision") values ({account}, gen_random_uuid(), now() + interval '1 day', 1);
            insert into "AccountSessions" ("AccountId", "TokenHash", "ExpiresAt", "CredentialRevision") values ({account}, decode(repeat('ab', 32), 'hex'), now() + interval '1 day', 1);
            insert into "AccountSessions" ("AccountId", "TokenHash", "ExpiresAt", "CredentialRevision", "DeviceName", "DevicePlatform") values ({account}, decode(repeat('cd', 32), 'hex'), now() + interval '1 day', 1, 'TV', 'tv');
            """);
        return new Setup(db, app, admin, account, person);
    }

    private static async Task<SessionIdentity> SignInAsync(WebApplication app, string name, string password = Password)
    {
        var begun = await app.Services.GetRequiredService<AccountService>().BeginLoginAsync(name, password, "192.0.2.7");
        return (await app.Services.GetRequiredService<AccountService>().ResolveSessionAsync(begun.Value.Done!.Token, false))!;
    }

    private static async Task DisposeAsync(Setup s) { await s.App.StopAsync(); await s.App.DisposeAsync(); await s.Db.DisposeAsync(); }

    [Fact]
    public async Task BlockedDisablesBumpsAndEndsEverySession()
    {
        var s = await StartAsync();
        try
        {
            Assert.Equal(["true,1,user,3"], await s.State());
            Assert.True((await s.People.SetBlockedAsync(s.Admin, s.Person, true, "192.0.2.7")).Ok);
            Assert.Equal(["false,2,user,0"], await s.State());
            // the stored rows still exist but none is live; an old cookie row of a disabled account is refused by the old validation (SessionLogic checks IsEnabled)
            Assert.Equal(["3"], await s.Db.ColumnAsync($"select count(*)::text from \"AccountSessions\" where \"AccountId\" = {s.Account} and \"RevokedAt\" is not null"));
        }
        finally { await DisposeAsync(s); }
    }

    [Fact]
    public async Task UnblockedEnablesAndChangesNothingElse()
    {
        var s = await StartAsync();
        try
        {
            await s.People.SetBlockedAsync(s.Admin, s.Person, true, "192.0.2.7");
            Assert.True((await s.People.SetBlockedAsync(s.Admin, s.Person, false, "192.0.2.7")).Ok);
            Assert.Equal(["true,2,user,0"], await s.State());
        }
        finally { await DisposeAsync(s); }
    }

    [Theory]
    [InlineData("admin", "owner")]
    [InlineData("media_manager", "media_manager")]
    [InlineData("member", "user")]
    public async Task RoleChangeSetsTheMappedRole(string role, string expected)
    {
        var s = await StartAsync();
        try
        {
            if (role == "member") await s.People.SetRoleAsync(s.Admin, s.Person, "admin", "192.0.2.7");
            Assert.True((await s.People.SetRoleAsync(s.Admin, s.Person, role, "192.0.2.7")).Ok);
            Assert.Equal([$"true,1,{expected},3"], await s.State());
        }
        finally { await DisposeAsync(s); }
    }

    [Fact]
    public async Task APasswordChangeBumpsAndEndsTheSessions()
    {
        var s = await StartAsync();
        try
        {
            var who = await SignInAsync(s.App, "ulrich");
            Assert.True((await s.App.Services.GetRequiredService<AccountService>().ChangePasswordAsync(who, Password, NewPassword, "192.0.2.7")).Ok);
            Assert.Equal(["true,2,user,0"], await s.State());
        }
        finally { await DisposeAsync(s); }
    }

    [Fact]
    public async Task SignOutEverywhereBumpsAndEndsTheSessions()
    {
        var s = await StartAsync();
        try
        {
            var who = await SignInAsync(s.App, "ulrich");
            await s.App.Services.GetRequiredService<AccountService>().LogoutOthersAsync(who, "192.0.2.7");
            Assert.Equal(["true,2,user,0"], await s.State());
        }
        finally { await DisposeAsync(s); }
    }

    [Fact]
    public async Task APersonWithoutAnAccountChangesNothing()
    {
        var s = await StartAsync();
        try
        {
            var before = await s.State();
            var other = (await s.App.Services.GetRequiredService<PeopleService>().CreateAsync(s.Admin, "stranger", "member", "192.0.2.7")).Value.Person.Id;
            Assert.True((await s.People.SetRoleAsync(s.Admin, other, "admin", "192.0.2.7")).Ok);
            Assert.Equal(before, await s.State());
        }
        finally { await DisposeAsync(s); }
    }

    [Fact]
    public async Task RunningTheHookTwiceGivesTheSameState()
    {
        var s = await StartAsync();
        try
        {
            var hook = s.App.Services.GetRequiredService<IEnumerable<IPersonChanged>>().OfType<PersonChangedHook>().Single();
            foreach (var kind in new[] { PersonChangeKind.PasswordChanged, PersonChangeKind.Blocked })
            {
                await hook.ChangedAsync(new PersonChange(s.Person, kind), default);
                var once = await s.State();
                await hook.ChangedAsync(new PersonChange(s.Person, kind), default);
                Assert.Equal(once, await s.State());
            }
            await hook.ChangedAsync(new PersonChange(s.Person, PersonChangeKind.RoleChanged, "member", "admin"), default);
            var role = await s.State();
            await hook.ChangedAsync(new PersonChange(s.Person, PersonChangeKind.RoleChanged, "member", "admin"), default);
            Assert.Equal(role, await s.State());
            await hook.ChangedAsync(new PersonChange(s.Person, PersonChangeKind.RoleChanged, "admin", "unknown-role"), default);
            Assert.Equal(role, await s.State());
        }
        finally { await DisposeAsync(s); }
    }

    [Theory]
    [InlineData("admin", "owner")]
    [InlineData("member", "user")]
    [InlineData("media_manager", "media_manager")]
    [InlineData("stranger", null)]
    public void RolesMapBackAsDecided(string baseRole, string? expected) => Assert.Equal(expected, AccountRoles.FromBase(baseRole));
}
