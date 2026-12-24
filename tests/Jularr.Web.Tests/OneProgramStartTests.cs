using System.Net;
using System.Text.Json;
using Base.Ui;
using Base.Web;
using Jularr.Backend.Service.Core;
using Jularr.Frontend.Framework;
using Jularr.Frontend.OneProgram;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Matching;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

/// <summary>The start of the whole program: off it is the old host alone; on, base's migrations run behind a backup, and a failure starts nothing.</summary>
public sealed class OneProgramStartTests
{
    private const string BaseSchemas = "select count(*)::text from pg_namespace where nspname = 'base'";
    private const string BaseTables = "select count(*)::text from pg_tables where schemaname = 'base'";

    private static List<Endpoint> Endpoints(WebApplication app) => [.. ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)];

    [Fact]
    public async Task OffNothingOfBaseIsThereAndNoSchemaIsMade()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync("off");

        Assert.Null(program.App.Services.GetService<BaseAppOptions>());
        Assert.Null(program.App.Services.GetService<OneSignIn>());
        Assert.False(program.App.Services.GetRequiredService<HostSignIn>().IsBase);
        Assert.DoesNotContain(program.App.Services.GetServices<MatcherPolicy>(), policy => policy is HostRoutePolicy);
        Assert.DoesNotContain(Endpoints(program.App), BaseEndpoint.Is);
        Assert.DoesNotContain(program.App.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>(), hosted => hosted.GetType().Namespace!.StartsWith("Base.", StringComparison.Ordinal));
        Assert.Equal("0", await install.ScalarAsync(BaseSchemas));
        Assert.Equal(HttpStatusCode.NotFound, (await program.Browser().GetAsync("/sign-in")).Status);
        Assert.False(Directory.Exists(install.Backups), "no backup without a change");
    }

    [Fact]
    public void AnUnknownWordStopsTheStart()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["JULARR_NEW_PAGES"] = "everything";
        var error = Assert.Throws<InvalidOperationException>(() => JularrHost.AddServices(builder));
        Assert.Contains("everything", error.Message);
    }

    [Fact]
    public async Task OnAnExistingInstallationIsBackedUpOnceBeforeBaseChangesTheDatabase()
    {
        await using var install = await Install.ExistingAsync();
        await using (var first = await install.StartAsync("all"))
        {
            Assert.Null(first.Failure);
            var backup = Assert.Single(Directory.GetDirectories(install.Backups));
            using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(backup, "backup.json")));
            var made = manifest.RootElement.GetProperty("CreatedAt").GetDateTime().ToUniversalTime();
            var applied = DateTime.Parse(await install.ScalarAsync("select to_char(min(applied_at) at time zone 'UTC', 'YYYY-MM-DD\"T\"HH24:MI:SS.US\"Z\"') from base.schema_migrations"), null, System.Globalization.DateTimeStyles.RoundtripKind);
            Assert.True(made <= applied, $"backup {made:O}, first base migration {applied:O}");
            Assert.Equal("Update", manifest.RootElement.GetProperty("Kind").GetString());
        }

        // base is current now: nothing to back up again
        await using var second = await install.StartAsync("all");
        Assert.Null(second.Failure);
        Assert.Single(Directory.GetDirectories(install.Backups));
    }

    [Fact]
    public async Task ABackupThatFailsLeavesBaseUntouchedAndStartsNothing()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync("all", dumpFails: true);

        Assert.Equal("backup", program.Failure?.Migration);
        // base makes its schema and history table before it asks for the backup; no script of it ran
        Assert.Equal("1", await install.ScalarAsync(BaseTables));
        Assert.Equal("0", await install.ScalarAsync("select count(*)::text from base.schema_migrations"));
        Assert.Contains("503", DatabaseMaintenance.Page(program.Failure!));
    }

    [Fact]
    public async Task AFailedMigrationOfBaseShowsTheMaintenancePageAndOffStartsAsBefore()
    {
        await using var install = await Install.ExistingAsync();
        // a table in the way of base's first script
        await install.Db.ExecAsync("create schema base; create table base.users (made_up int)");

        await using (var program = await install.StartAsync("all"))
        {
            Assert.Equal("new_pages_failed", program.Failure?.Code);
            Assert.Contains("JULARR_NEW_PAGES", DatabaseMaintenance.Page(program.Failure!));
            Assert.Single(Directory.GetDirectories(install.Backups));
        }

        await using var old = await install.StartAsync(null);
        Assert.Null(old.Failure);
        Assert.Equal(HttpStatusCode.OK, (await old.Browser().GetAsync("/Account/Login")).Status);
    }

    [Fact]
    public async Task AnEmptyDatabaseNeedsNoBackupAndLeadsToBasesFirstSetup()
    {
        await using var install = await Install.CreateAsync();
        await using var program = await install.StartAsync("admin", dumpFails: true);
        Assert.Null(program.Failure);

        var visitor = program.Browser();
        Assert.Equal("/Setup", (await visitor.GetAsync("/")).Location);
        Assert.Equal("/setup", (await visitor.GetAsync("/Setup")).Location);
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/setup")).Status);
    }

    // without the new administration base has no page that makes Jularr's first owner: the program does, for the first administrator alone
    [Theory]
    [InlineData("admin")]
    [InlineData("calendar")]
    public async Task TheFirstAdministratorOfBaseBecomesJularrsOwnerAndNobodyLoops(string areas)
    {
        await using var install = await Install.CreateAsync();
        await using var program = await install.StartAsync(areas);
        var users = program.App.Services.GetRequiredService<Base.Accounts.UserStore>();
        var sessions = program.App.Services.GetRequiredService<Base.Accounts.SessionStore>();
        var first = await users.CreateAsync("first", "", "made-up-secret", true, [], [Base.Accounts.Roles.Admin], false, noTotp: true);
        var second = await users.CreateAsync("second", "", "made-up-secret", true, [], [Base.Accounts.Roles.Admin], false, noTotp: true);
        var browser = program.Browser();
        browser.Cookies[Browser.BaseCookieName] = await sessions.CreateAsync(second.Id, "192.0.2.7", "test");

        // somebody else first: no account, and no way round in circles
        Assert.Equal("/account", (await browser.GetAsync("/Settings")).Location);
        Assert.Equal("/account", (await browser.GetAsync("/Account/Login?ReturnUrl=%2FSettings")).Location);
        Assert.Equal("0", await install.ScalarAsync("select count(*)::text from \"Accounts\""));

        browser.Cookies[Browser.BaseCookieName] = await sessions.CreateAsync(first.Id, "192.0.2.7", "test");
        Assert.Equal("/", (await browser.GetAsync("/")).Location);
        Assert.Equal("first,1", await install.ScalarAsync("select \"Username\" || ',' || \"AccountRoleTypeId\" from \"Accounts\""));
        Assert.Equal("/Setup/Progress", (await browser.GetAsync("/")).Location);
    }
}
