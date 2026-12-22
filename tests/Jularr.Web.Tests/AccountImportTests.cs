using System.Collections.Concurrent;
using System.Net;
using Base.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jularr.Web.Tests;

public sealed class AccountImportTests
{
    // made-up values for tests only
    private static readonly string Key = Convert.ToBase64String(Enumerable.Repeat((byte)9, 32).ToArray());
    private const string OldPassword = "made-up-old-password-1";

    private sealed class Lines : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Seen { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Seen.Enqueue(formatter(state, exception));
        public void Dispose() { }
    }

    private sealed class ClientFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, n) => { ctx.Connection.RemoteIpAddress ??= IPAddress.Parse("192.0.2.7"); return n(ctx); });
            next(app);
        };
    }

    private static async Task<WebApplication> StartAsync(TestDatabase db, string? importSwitch, Lines? lines = null)
    {
        var app = JularrWebHost.Build([], b =>
        {
            b.Configuration["BASE_DB"] = db.Connection;
            b.Configuration["BASE_SECRET_KEY"] = Key;
            b.Configuration["BASE_SETUP_CODE"] = "TEST-CODE-0000";
            if (importSwitch is not null) b.Configuration[AccountImport.SwitchName] = importSwitch;
            b.WebHost.UseTestServer();
            b.Services.AddTransient<IStartupFilter, ClientFilter>();
            if (lines is not null) b.Logging.AddProvider(lines);
        });
        await JularrWebHost.StartAsync(app);
        return app;
    }

    private static async Task<TestDatabase> NewAsync()
    {
        var db = await TestDatabase.CreateAsync();
        await OldAccounts.InstallAsync(db);
        return db;
    }

    private static async Task<TestDatabase> NewWithInstanceAsync()
    {
        var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);   // the profiles and the instance settings too
        await db.ExecAsync("INSERT INTO \"UiLocales\" (\"Locale\", \"Name\") VALUES ('de', 'Deutsch') ON CONFLICT DO NOTHING");
        return db;
    }

    private static Task AddProfileAsync(TestDatabase db, long account, string locale) =>
        db.ExecAsync($"WITH p AS (INSERT INTO \"Profiles\" (\"OwnerAccountId\", \"DisplayName\", \"UiLocaleId\") SELECT {account}, 'p', \"Id\" FROM \"UiLocales\" WHERE \"Locale\" = '{locale}' RETURNING \"Id\") INSERT INTO \"AccountProfiles\" (\"AccountId\", \"ProfileId\") SELECT {account}, \"Id\" FROM p");

    private const string LangOf = "select s.value::text from base.user_settings s join base.users u on u.id = s.user_id where s.key = 'lang' and u.name = ";

    [Fact]
    public async Task AGermanAccountBecomesAPersonWhoseBaseLanguageIsGerman()
    {
        await using var db = await NewWithInstanceAsync();
        var account = await OldAccounts.AddAsync(db, "gerda", "user", true, OldPassword);
        await AddProfileAsync(db, account, "de");
        await using var app = await StartAsync(db, "true");
        Assert.Equal(["\"de\""], await db.ColumnAsync(LangOf + "'gerda'"));
        await app.StopAsync();
    }

    [Fact]
    public async Task AnAccountWithoutALanguageGetsTheInstanceDefault()
    {
        await using var db = await NewWithInstanceAsync();
        await db.ExecAsync("UPDATE \"InstanceSettings\" SET \"UiLocaleId\" = (SELECT \"Id\" FROM \"UiLocales\" WHERE \"Locale\" = 'de') WHERE \"Id\" = 1");
        await OldAccounts.AddAsync(db, "olaf", "user", true, OldPassword);
        await using var app = await StartAsync(db, "true");
        Assert.Equal(["\"de\""], await db.ColumnAsync(LangOf + "'olaf'"));
        await app.StopAsync();
    }

    [Fact]
    public async Task ALanguageIsSetOnceAnAlreadyImportedPersonGetsItAndASecondRunChangesNothing()
    {
        await using var db = await NewWithInstanceAsync();
        var account = await OldAccounts.AddAsync(db, "gerda", "user", true, OldPassword);
        await AddProfileAsync(db, account, "de");
        await using (var first = await StartAsync(db, "true")) await first.StopAsync();
        // an earlier import without a language: the setting is gone, the person is mapped
        await db.ExecAsync("delete from base.user_settings where key = 'lang'");
        await using (var second = await StartAsync(db, "true")) await second.StopAsync();
        Assert.Equal(["\"de\""], await db.ColumnAsync(LangOf + "'gerda'"));
        // the person's own later choice stays
        await db.ExecAsync("update base.user_settings set value = '\"en\"' where key = 'lang'");
        await using (var third = await StartAsync(db, "true")) await third.StopAsync();
        Assert.Equal(["\"en\""], await db.ColumnAsync(LangOf + "'gerda'"));
        Assert.Equal(["1"], await db.ColumnAsync("select count(*)::text from base.user_settings where key = 'lang'"));
    }

    [Fact]
    public async Task EachAccountBecomesOneBasePersonWithTheMappedRole()
    {
        await using var db = await NewAsync();
        var owner = await OldAccounts.AddAsync(db, "olivia", "owner", true, OldPassword);
        var member = await OldAccounts.AddAsync(db, "ulrich", "user", true, OldPassword);
        var manager = await OldAccounts.AddAsync(db, "manuela", "media_manager", true, OldPassword);
        await using var app = await StartAsync(db, "true");

        var users = app.Services.GetRequiredService<UserStore>();
        foreach (var (name, role) in new[] { ("olivia", "admin"), ("ulrich", "member"), ("manuela", "media_manager") })
            Assert.Equal(role, (await users.FindByNameAsync(name))!.Role);
        Assert.Equal(["3"], await db.ColumnAsync("select count(*)::text from base.users"));
        Assert.Equal(["3"], await db.ColumnAsync("select count(*)::text from \"AccountBaseUsers\""));
        foreach (var (id, name) in new[] { (owner, "olivia"), (member, "ulrich"), (manager, "manuela") })
            Assert.Equal([(await users.FindByNameAsync(name))!.Id.ToString()], await db.ColumnAsync($"select \"BaseUserId\"::text from \"AccountBaseUsers\" where \"AccountId\" = {id}"));
        await app.StopAsync();
    }

    [Fact]
    public async Task ASecondRunChangesNothing()
    {
        await using var db = await NewAsync();
        await OldAccounts.AddAsync(db, "olivia", "owner", true, OldPassword);
        await using (var first = await StartAsync(db, "true")) await first.StopAsync();
        const string state = "select m.\"AccountId\"::text || u.id::text || u.name || u.password_hash from \"AccountBaseUsers\" m join base.users u on u.id = m.\"BaseUserId\"";
        var before = await db.ColumnAsync(state);
        Assert.Single(before);

        await using (var second = await StartAsync(db, "true")) await second.StopAsync();
        Assert.Equal(before, await db.ColumnAsync(state));
        Assert.Equal(["1"], await db.ColumnAsync("select count(*)::text from base.users"));
        // the old tables stay as they were
        Assert.Equal(["1"], await db.ColumnAsync("select count(*)::text from \"AccountPasswords\""));
    }

    [Fact]
    public async Task TheOldPasswordSignsInThroughBaseOnceAndTheHashBecomesArgon2id()
    {
        await using var db = await NewAsync();
        await OldAccounts.AddAsync(db, "olivia", "owner", true, OldPassword);
        await using var app = await StartAsync(db, "true");
        var account = app.Services.GetRequiredService<AccountService>();
        var old = (await db.ColumnAsync("select \"PasswordHash\" from \"AccountPasswords\"")).Single();
        var stored = (await db.ColumnAsync("select password_hash from base.users where name = 'olivia'")).Single();
        Assert.False(stored.StartsWith("argon2id$", StringComparison.Ordinal));

        var begun = await account.BeginLoginAsync("olivia", OldPassword, "192.0.2.7");
        Assert.True(begun.Ok);
        Assert.NotNull(begun.Value.Done);   // the default second factor is optional (decision 789): the right old password signs in at once, and the hash is replaced
        var after = (await db.ColumnAsync("select password_hash from base.users where name = 'olivia'")).Single();
        Assert.StartsWith("argon2id$", after);
        // the old table is untouched, so the old sign-in keeps working
        Assert.Equal([old], await db.ColumnAsync("select \"PasswordHash\" from \"AccountPasswords\""));
        await app.StopAsync();
    }

    [Fact]
    public async Task AWrongPasswordFails()
    {
        await using var db = await NewAsync();
        await OldAccounts.AddAsync(db, "olivia", "owner", true, OldPassword);
        await using var app = await StartAsync(db, "true");
        var begun = await app.Services.GetRequiredService<AccountService>().BeginLoginAsync("olivia", "made-up-wrong-password", "192.0.2.7");
        Assert.False(begun.Ok);
        await app.StopAsync();
    }

    [Fact]
    public async Task ADisabledAccountIsABlockedPerson()
    {
        await using var db = await NewAsync();
        await OldAccounts.AddAsync(db, "bernd", "user", false, OldPassword);
        await using var app = await StartAsync(db, "true");
        var user = (await app.Services.GetRequiredService<UserStore>().FindByNameAsync("bernd"))!;
        Assert.Equal(PersonState.Blocked, user.State);
        var begun = await app.Services.GetRequiredService<AccountService>().BeginLoginAsync("bernd", OldPassword, "192.0.2.7");
        Assert.False(begun.Ok);
        await app.StopAsync();
    }

    [Fact]
    public async Task ARefusedNameAndAnAccountWithoutPasswordAreSkippedLoggedAndNotMapped()
    {
        await using var db = await NewAsync();
        // a name with a space cannot exist in the old table, so a name base refuses is made by lifting the old check on the copy
        await db.ExecAsync("alter table \"Accounts\" drop constraint \"CK_Accounts_Username\"");
        var refused = await OldAccounts.AddAsync(db, "a b", "user", true, OldPassword);
        var plex = await OldAccounts.AddAsync(db, "plexonly", "user", true, null);
        var good = await OldAccounts.AddAsync(db, "gerda", "user", true, OldPassword);
        var lines = new Lines();
        await using var app = await StartAsync(db, "true", lines);

        Assert.Equal([good.ToString()], await db.ColumnAsync("select \"AccountId\"::text from \"AccountBaseUsers\""));
        Assert.Equal(["1"], await db.ColumnAsync("select count(*)::text from base.users"));
        var seen = lines.Seen.ToList();
        Assert.Single(seen, l => l.Contains($"account {refused} skipped (account.name)"));
        Assert.Single(seen, l => l.Contains($"account {plex} skipped (no.password)"));
        // never a name or a hash in a line of the import
        Assert.DoesNotContain(seen.Where(l => l.StartsWith("People import")), l => l.Contains("plexonly") || l.Contains("AQAAAA"));
        await app.StopAsync();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    [InlineData("")]
    public async Task WithTheSwitchOffNothingIsImported(string? setting)
    {
        await using var db = await NewAsync();
        await OldAccounts.AddAsync(db, "olivia", "owner", true, OldPassword);
        await using var app = await StartAsync(db, setting);
        Assert.Equal(["0"], await db.ColumnAsync("select count(*)::text from base.users"));
        Assert.Equal(["0"], await db.ColumnAsync("select count(*)::text from \"AccountBaseUsers\""));
        await app.StopAsync();
    }

    [Theory]
    [InlineData("owner", "admin")]
    [InlineData("user", "member")]
    [InlineData("media_manager", "media_manager")]
    [InlineData("stranger", null)]
    public void RolesMapAsDecided(string old, string? expected) => Assert.Equal(expected, AccountRoles.ToBase(old));
}
