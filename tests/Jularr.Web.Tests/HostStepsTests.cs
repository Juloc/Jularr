using Base.Accounts;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

/// <summary>The three steps a host calls (Add, Map, PrepareAsync) and where base's data folder lies.</summary>
public sealed class HostStepsTests
{
    private static string TempFolder() => Path.Combine(Path.GetTempPath(), "jularr-web-data-" + Guid.NewGuid().ToString("N"));

    private static List<string> Routes(WebApplication app) =>
        ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
            .Select(e => string.Join(",", e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []) + " " + e.RoutePattern.RawText)
            .Order(StringComparer.Ordinal).ToList();

    [Fact]
    public async Task WithOnlyDataPathSetTheKeysOfBaseAndOfJularrLieThere()
    {
        var data = TempFolder();
        try
        {
            await using var db = await TestDatabase.CreateAsync();
            await using var app = JularrWebHost.Build([], b =>
            {
                b.Configuration["BASE_DB"] = db.Connection;
                b.Configuration["DataPath"] = data;
                b.WebHost.UseTestServer();
            });
            await JularrWebHost.StartAsync(app);
            app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("test").Protect("a made-up secret");

            Assert.True(File.Exists(Path.Combine(data, JularrWebHost.BaseDataFolder, SecretBox.KeyFileName)));
            Assert.NotEmpty(Directory.GetFiles(Path.Combine(data, "keys"), "*.xml"));
            await app.StopAsync();
        }
        finally { if (Directory.Exists(data)) Directory.Delete(data, true); }
    }

    [Fact]
    public async Task AGivenBaseDataFolderWins()
    {
        var data = TempFolder();
        var baseData = TempFolder();
        try
        {
            // no database needed: base makes its key while it is added, and nothing here connects
            await using var app = JularrWebHost.Build([], b =>
            {
                b.Configuration["BASE_DB"] = "Host=127.0.0.1;Username=unused;Database=unused";
                b.Configuration["DataPath"] = data;
                b.Configuration["BASE_DATA"] = baseData;
            });

            Assert.True(File.Exists(Path.Combine(baseData, SecretBox.KeyFileName)));
            Assert.False(Directory.Exists(Path.Combine(data, JularrWebHost.BaseDataFolder)));
        }
        finally
        {
            if (Directory.Exists(data)) Directory.Delete(data, true);
            if (Directory.Exists(baseData)) Directory.Delete(baseData, true);
        }
    }

    [Fact]
    public async Task AGuestHostWithJularrsServicesGetsTheSameRoutesAndNoSecondBackend()
    {
        var data = TempFolder();
        try
        {
            await using var db = await TestDatabase.CreateAsync();
            await using var own = JularrWebHost.Build([], b =>
            {
                b.Configuration["BASE_DB"] = db.Connection;
                b.Configuration["DataPath"] = data;
            });

            var builder = WebApplication.CreateSlimBuilder();
            builder.Configuration["JULARR_DB"] = db.Connection;
            builder.Configuration["DataPath"] = data;
            builder.Services.AddJularrServices(builder.Configuration);
            JularrWebHost.Add(builder, hostHasJularrServices: true);
            Assert.Single(builder.Services, d => d.ServiceType == typeof(PersonChangeAccounts));
            await using var guest = builder.Build();
            JularrWebHost.Map(guest);
            await JularrWebHost.PrepareAsync(guest);

            Assert.NotEmpty(Routes(guest));
            Assert.Equal(Routes(own), Routes(guest));
            Assert.Contains("users", await db.ColumnAsync("select tablename from pg_tables where schemaname = 'base'"));
        }
        finally { if (Directory.Exists(data)) Directory.Delete(data, true); }
    }
}
