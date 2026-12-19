using System.Net;
using System.Text.Json;
using Base.Accounts;
using Jularr.Backend.Service.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

public sealed class JularrWebTests
{
    // made-up values for tests only (never a real key or code)
    private static readonly string Key = Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray());

    private static async Task<WebApplication> StartAsync(TestDatabase db)
    {
        var app = JularrWebHost.Build([], b =>
        {
            b.Configuration["BASE_DB"] = db.Connection;
            b.Configuration["BASE_SECRET_KEY"] = Key;
            b.Configuration["BASE_SETUP_CODE"] = "TEST-CODE-0000";
            b.WebHost.UseTestServer();
            // the test server knows no client address: every request comes from the same made-up one
            b.Services.AddTransient<Microsoft.AspNetCore.Hosting.IStartupFilter, ClientFilter>();
        });
        await JularrWebHost.StartAsync(app);
        return app;
    }

    private sealed class ClientFilter : Microsoft.AspNetCore.Hosting.IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, n) => { ctx.Connection.RemoteIpAddress ??= IPAddress.Parse("192.0.2.7"); return n(ctx); });
            next(app);
        };
    }

    private const string PublicTables = "select tablename from pg_tables where schemaname = 'public' order by tablename";

    [Fact]
    public async Task BaseTablesAreCreatedInSchemaBaseOnly()
    {
        await using var db = await TestDatabase.CreateAsync();
        // tables of the old host's kind in public before base starts, two of them named like base's own (users, schema_migrations), one with a row
        await db.ExecAsync("create table \"Works\" (\"Id\" bigint primary key, \"CanonicalTitle\" text not null); insert into \"Works\" values (1, 'A made-up title'); " +
                           "create table users (id int primary key, name text); create table schema_migrations (version int primary key); insert into schema_migrations values (7)");
        var before = await db.ColumnAsync(PublicTables);
        Assert.Equal(3, before.Count);

        await using (var app = await StartAsync(db)) await app.StopAsync();

        var inBase = await db.ColumnAsync("select tablename from pg_tables where schemaname = 'base'");
        foreach (var name in new[] { "users", "sessions", "schema_migrations" }) Assert.Contains(name, inBase);
        Assert.Equal(before, await db.ColumnAsync(PublicTables));
        Assert.Equal(["A made-up title"], await db.ColumnAsync("select \"CanonicalTitle\" from public.\"Works\""));
        Assert.Equal(["7"], await db.ColumnAsync("select version::text from public.schema_migrations"));
        Assert.Equal(["0"], await db.ColumnAsync("select count(*)::text from public.users"));
    }

    [Fact]
    public async Task SecondStartAppliesNothingAgain()
    {
        await using var db = await TestDatabase.CreateAsync();
        await using (var app = await StartAsync(db)) await app.StopAsync();
        const string ids = "select id::text from base.schema_migrations order by id";
        const string stamps = "select applied_at::text from base.schema_migrations order by id";
        var firstIds = await db.ColumnAsync(ids);
        var firstStamps = await db.ColumnAsync(stamps);
        Assert.NotEmpty(firstIds);
        var tables = await db.ColumnAsync("select tablename from pg_tables where schemaname = 'base' order by tablename");

        await using (var app = await StartAsync(db)) await app.StopAsync();
        Assert.Equal(firstIds, await db.ColumnAsync(ids));
        Assert.Equal(firstStamps, await db.ColumnAsync(stamps));
        Assert.Equal(tables, await db.ColumnAsync("select tablename from pg_tables where schemaname = 'base' order by tablename"));
    }

    [Fact]
    public async Task HostResolvesBackendServicesOnTheSameDatabaseWithoutItsJobs()
    {
        await using var db = await TestDatabase.CreateAsync();
        await using var app = await StartAsync(db);
        using var scope = app.Services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<Jularr.Backend.Service.Admin.Activity.V1.ReadDownloadClientsV1>());
        // the backend's hosted services (baseline with migrations, monitors) are not started here, only base's own
        var hosted = app.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().Select(h => h.GetType().Namespace ?? "").ToList();
        Assert.DoesNotContain(hosted, n => n.StartsWith("Jularr.Backend", StringComparison.Ordinal));
        // Jularr's own migrations did not run: none of the old host's tables exist in public
        Assert.Empty(await db.ColumnAsync("select tablename from pg_tables where schemaname = 'public'"));
        await app.StopAsync();
    }

    [Fact]
    public async Task ASecretProtectedByTheOldHostSetupIsReadThroughTheWebHost()
    {
        var keys = Path.Combine(Path.GetTempPath(), "jularr-web-keys-" + Guid.NewGuid().ToString("N"));
        var settings = new Dictionary<string, string?> { ["DataProtection:KeyDirectory"] = keys };
        try
        {
            // the old host's setup: the shared call on its own container
            var old = new ServiceCollection().AddJularrDataProtection(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
            using var oldProvider = old.BuildServiceProvider();
            var sealedValue = oldProvider.GetRequiredService<IDataProtectionProvider>().CreateProtector("test").Protect("a made-up secret");

            await using var db = await TestDatabase.CreateAsync();
            var app = JularrWebHost.Build([], b =>
            {
                b.Configuration["BASE_DB"] = db.Connection;
                b.Configuration["BASE_SECRET_KEY"] = Key;
                b.Configuration["DataProtection:KeyDirectory"] = keys;
                b.WebHost.UseTestServer();
            });
            await using (app)
            {
                var web = app.Services.GetRequiredService<IDataProtectionProvider>();
                Assert.Equal("a made-up secret", web.CreateProtector("test").Unprotect(sealedValue));
            }
        }
        finally { if (Directory.Exists(keys)) Directory.Delete(keys, true); }
    }

    [Fact]
    public async Task AboutNamesTheThreeRolesAndTheEmbedFlag()
    {
        await using var db = await TestDatabase.CreateAsync();
        await using var app = await StartAsync(db);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/api/about");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("jularr", json.RootElement.GetProperty("id").GetString());
        var keys = json.RootElement.GetProperty("roles").EnumerateArray().Select(r => r.GetProperty("key").GetString()).ToList();
        Assert.Equal(["admin", "member", "media_manager"], keys);
        Assert.Equal(JsonValueKind.Object, json.RootElement.GetProperty("embed").ValueKind);
        // the app allows the desk window; "embed.hub" turns true only once a hub is connected
        Assert.True(JularrWebHost.Options.Embeddable);
        // the owner's decision of 2026-12-15: a password alone signs a person in; an authenticator stays the person's choice
        Assert.True(JularrWebHost.Options.SecondFactorOptional);
        Assert.False(json.RootElement.GetProperty("embed").GetProperty("hub").GetBoolean());
        await app.StopAsync();
    }

    [Fact]
    public async Task SetupAnswersOnAFreshDatabaseAndSignInOnceAPersonExists()
    {
        await using var db = await TestDatabase.CreateAsync();
        await using var app = await StartAsync(db);
        using var client = app.GetTestClient();
        using var setup = await client.GetAsync("/setup");
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);

        // without any person base sends /sign-in to /setup; with one it shows the form
        await app.Services.GetRequiredService<UserStore>().CreateAsync("tester", "!no-password-matches-this", "made-up-secret", confirmed: true, [], [Base.Accounts.Roles.Admin], replacePending: false);
        using var signIn = await client.GetAsync("/sign-in");
        var body = await signIn.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        Assert.Contains("<form", body);
        Assert.Contains("password", body);
        await app.StopAsync();
    }

    [Fact]
    public void RegistrationNamesAKnownRoleAndTheStartRefusesAnUnknownOne()
    {
        var options = JularrWebHost.Options;
        Assert.Equal("base", options.Schema);
        Assert.NotNull(options.Registration);
        options.Registration.Check(options.Roles);
        Assert.Throws<InvalidOperationException>(() => new RegistrationOptions { Role = "stranger" }.Check(options.Roles));
        Assert.Throws<InvalidOperationException>(() => new RegistrationOptions { Role = Base.Accounts.Roles.Admin }.Check(options.Roles));
    }

    [Fact]
    public void ConnectionComesFromBaseDbThenJularrDbAsGiven()
    {
        Assert.Equal("Host=a", JularrWebHost.ResolveConnection(k => k == "BASE_DB" ? "Host=a" : "Host=b"));
        Assert.Equal("Host=b", JularrWebHost.ResolveConnection(k => k == "JULARR_DB" ? "Host=b" : null));
        Assert.Null(JularrWebHost.ResolveConnection(_ => null));
    }
}
