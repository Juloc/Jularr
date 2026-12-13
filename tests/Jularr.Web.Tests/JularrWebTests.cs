using System.Net;
using System.Net.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

[TestClass]
public sealed class JularrWebTests
{
    // made-up values for tests only (never a real key or code)
    private static readonly string Key = Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray());

    private static async Task<WebApplication> StartAsync(TestDatabase db)
    {
        var app = JularrWebHost.Build([], b =>
        {
            b.Configuration["BASE_DB"] = db.WithBaseSchema;
            b.Configuration["BASE_SECRET_KEY"] = Key;
            b.Configuration["BASE_SETUP_CODE"] = "TEST-CODE-0000";
            b.WebHost.UseTestServer();
            // the test server knows no client address: every request comes from the same made-up one
            b.Services.AddTransient<IStartupFilter, ClientFilter>();
        });
        await JularrWebHost.StartAsync(app);
        return app;
    }

    private sealed class ClientFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, n) => { ctx.Connection.RemoteIpAddress ??= IPAddress.Parse("192.0.2.7"); return n(ctx); });
            next(app);
        };
    }

    private const string PublicTables = "select tablename from pg_tables where schemaname = 'public' order by tablename";

    [TestMethod]
    public async Task StartsAndServesSignIn()
    {
        await using var db = await TestDatabase.CreateAsync();
        await using var app = await StartAsync(db);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/sign-in");
        var body = await response.Content.ReadAsStringAsync();
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        StringAssert.Contains(body, "<form", "the sign-in page holds its form");
        StringAssert.Contains(body, "password", "the sign-in form asks for the password");
        await app.StopAsync();
    }

    [TestMethod]
    public async Task BaseTablesLiveInSchemaBase()
    {
        await using var db = await TestDatabase.CreateAsync();
        // a few tables of the old host's kind, in public, before base starts (one named like base's own migration table)
        await db.ExecAsync("create table \"Works\" (\"Id\" bigint primary key, \"CanonicalTitle\" text not null); create table \"Accounts\" (\"Id\" bigint primary key); create table schema_migrations (version int primary key)");
        var before = await db.ColumnAsync(PublicTables);
        Assert.AreEqual(3, before.Count);

        await using (var app = await StartAsync(db))
            await app.StopAsync();

        var inBase = await db.ColumnAsync("select tablename from pg_tables where schemaname = 'base'");
        foreach (var name in new[] { "users", "sessions", "schema_migrations" })
            CollectionAssert.Contains(inBase, name, $"base.{name} exists");
        CollectionAssert.AreEqual(before, await db.ColumnAsync(PublicTables), "public holds exactly the old tables");
    }

    [TestMethod]
    public async Task SecondStartAppliesNothing()
    {
        await using var db = await TestDatabase.CreateAsync();
        await using (var app = await StartAsync(db))
            await app.StopAsync();
        var first = await db.ColumnAsync("select id from base.schema_migrations order by id");
        Assert.IsTrue(first.Count > 0, "the first start applied base's scripts");
        var stamps = await db.ColumnAsync("select applied_at::text from base.schema_migrations order by id");

        await using (var app = await StartAsync(db))
            await app.StopAsync();
        CollectionAssert.AreEqual(first, await db.ColumnAsync("select id from base.schema_migrations order by id"), "no script was added");
        CollectionAssert.AreEqual(stamps, await db.ColumnAsync("select applied_at::text from base.schema_migrations order by id"), "no script was applied again");
    }
}
