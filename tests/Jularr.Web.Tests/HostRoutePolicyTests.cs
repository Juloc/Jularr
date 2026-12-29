using System.Net;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Core.Localization;
using Jularr.Frontend.Framework;
using Jularr.Frontend.Localization;
using Jularr.Frontend.Modules.Live;
using Jularr.Frontend.Modules.Pwa;
using Jularr.Frontend.Pages.Shared;
using Jularr.Workers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Matching;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jularr.Web.Tests;

/// <summary>
/// The real route tables of both hosts in one router with <see cref="HostRoutePolicy"/>. Only routing runs: no page, no service and no database.
/// The test sits here because this project alone can see both hosts.
/// </summary>
public sealed class HostRoutePolicyTests
{
    private const string Chosen = "X-Chosen";

    // the hosts write their data protection keys here, never into the folder of this machine's own Jularr
    private static readonly string Keys = Path.Combine(Path.GetTempPath(), "jularr-route-keys-" + Guid.NewGuid().ToString("N"));

    private sealed record Address(bool IsNew, string Route, string Method, string Path);

    [Fact]
    public async Task EveryAddressLeadsToExactlyOnePage()
    {
        await using var oldHost = BuildOldHost();
        await using var newHost = BuildNewHost();
        var oldEndpoints = Endpoints(oldHost);
        var newEndpoints = Endpoints(newHost);
        Assert.True(oldEndpoints.Count > 100 && newEndpoints.Count > 100, $"{oldEndpoints.Count} old, {newEndpoints.Count} new");

        await using var both = await RouterAsync([.. oldEndpoints, .. newEndpoints], newEndpoints);
        await using var oldOnly = await RouterAsync(oldEndpoints, newEndpoints);
        using var client = both.GetTestClient();
        using var oldClient = oldOnly.GetTestClient();

        var addresses = Addresses(oldEndpoints, false).Concat(Addresses(newEndpoints, true)).ToList();
        var wrong = new List<string>();
        var doubles = new SortedSet<string>(StringComparer.Ordinal);
        var exactDoubles = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var address in addresses)
        {
            var expected = Name(address.IsNew, address.Route);
            if (address.IsNew && await SendAsync(oldClient, address.Method, address.Path) is { } twin && twin.StartsWith("old ", StringComparison.Ordinal))
            {
                var exact = IsWrittenIn(twin[4..], address.Path);
                doubles.Add($"{(exact ? "exact" : "case ")} {address.Method,-6} {address.Path}  old {twin[4..]}  new {address.Route}");
                if (exact)
                {
                    expected = twin;
                    exactDoubles.Add(address.Path);
                }
            }

            var actual = await SendAsync(client, address.Method, address.Path);
            if (actual != expected) wrong.Add($"{address.Method} {address.Path}: expected {expected}, got {actual}");

            // an old bookmark or a typed address in another case is never ambiguous
            foreach (var path in new[] { address.Path.ToUpperInvariant(), address.Path.ToLowerInvariant() })
            {
                if (await SendAsync(client, address.Method, path) is "ambiguous") wrong.Add($"{address.Method} {path}: ambiguous");
            }
        }

        var output = TestContext.Current.TestOutputHelper!;
        output.WriteLine($"{oldEndpoints.Count} old and {newEndpoints.Count} new endpoints, {addresses.Count} addresses, {doubles.Count} in both:");
        foreach (var line in doubles) output.WriteLine(line);

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        // the manifest, both covers, the artist's picture and missing covers and the error page (base's /Error/{code?} and the old /Error/{code:int?}); the player and the reader, where the new host holds only their place (PlayerPlace) and the old pages answer
        Assert.Equal(["/Error", "/Error/5", "/Player/5", "/Read/5", "/api/v1/covers/5/5", "/api/v1/covers/external", "/api/v1/music/artists/5/missing/5/cover", "/api/v1/music/artists/5/picture", "/manifest.webmanifest"], exactDoubles);

        // the new search names the part of the title it is for (0: the whole of it), so the old page keeps its address
        Assert.StartsWith("new ", await SendAsync(client, "GET", "/admin/wanted/5/search/0"));
        Assert.StartsWith("old ", await SendAsync(client, "GET", "/Admin/Wanted/5/Search"));
        Assert.StartsWith("old ", await SendAsync(client, "GET", "/ADMIN/wanted/5/SEARCH"));
        Assert.StartsWith("old ", await SendAsync(client, "GET", "/Admin/Storage"));
        Assert.StartsWith("new ", await SendAsync(client, "GET", "/admin/storage"));
        if (Directory.Exists(Keys)) Directory.Delete(Keys, true);
    }

    // as src/Jularr.Frontend/Program.cs maps its endpoints; nothing is started, so no database is opened
    private static WebApplication BuildOldHost()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Configuration["DataProtection:KeyDirectory"] = Keys;
        builder.Configuration["JULARR_DB"] = "Host=127.0.0.1;Port=1;Database=none;Username=none";
        builder.Services.AddRazorPages(options => options.Conventions.AddJularrPages()).AddApplicationPart(typeof(PageConventions).Assembly);
        builder.Services.AddAuthorization();
        builder.Services.AddJularrServices(builder.Configuration);
        builder.Services.AddJularrWorkers();
        builder.Services.AddJularrLocalization(UiResources.English);
        builder.Services.AddScoped<UiText>();
        builder.Services.AddScoped<AdminMenuCounters>();
        builder.Services.AddSingleton<ShellNavigation>();
        builder.Services.AddSingleton<FrontendAssets>();
        var app = builder.Build();
        app.MapJularrHealth();
        app.MapJularrServices();
        app.MapJularrLive();
        app.MapJularrPwa();
        app.MapRazorPages();
        return app;
    }

    private static WebApplication BuildNewHost() => JularrWebHost.Build([], b =>
    {
        b.Logging.ClearProviders();
        b.Configuration["DataProtection:KeyDirectory"] = Keys;
        b.Configuration["BASE_DB"] = "Host=127.0.0.1;Port=1;Database=none;Username=none";
        // made-up value for tests only
        b.Configuration["BASE_SECRET_KEY"] = Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray());
    });

    private static List<Endpoint> Endpoints(WebApplication app) => ((IEndpointRouteBuilder)app).DataSources
        .SelectMany(source => source.Endpoints)
        .Where(endpoint => endpoint.Metadata.GetMetadata<ISuppressMatchingMetadata>() is null)
        .ToList();

    private static async Task<WebApplication> RouterAsync(List<Endpoint> endpoints, List<Endpoint> newEndpoints)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Keys));
        // Razor pages bring their own matcher policies, as in the real process
        builder.Services.AddRazorPages().AddApplicationPart(typeof(PageConventions).Assembly);
        var isNew = newEndpoints.ToHashSet();
        builder.Services.AddSingleton<MatcherPolicy>(new HostRoutePolicy(isNew.Contains));
        var app = builder.Build();
        ((IEndpointRouteBuilder)app).DataSources.Add(new DefaultEndpointDataSource(endpoints));
        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (Exception e) when (e.GetType().Name == "AmbiguousMatchException")
            {
                context.Response.Headers[Chosen] = "ambiguous";
            }
        });
        app.UseRouting();
        // answers with the chosen endpoint and never runs it
        app.Use((HttpContext context, RequestDelegate _) =>
        {
            if (context.GetEndpoint() is RouteEndpoint endpoint)
                context.Response.Headers[Chosen] = Name(isNew.Contains(endpoint), endpoint.RoutePattern.RawText!);
            return Task.CompletedTask;
        });
        await app.StartAsync();
        return app;
    }

    private static string Name(bool isNew, string route) => (isNew ? "new /" : "old /") + route.TrimStart('/');

    private static async Task<string?> SendAsync(HttpClient client, string method, string path)
    {
        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));
        return response.Headers.TryGetValues(Chosen, out var values) ? values.Single() : null;
    }

    /// <summary>Every address of the endpoints as its route writes it, per method (a Razor page takes any method: GET and POST stand for it).</summary>
    private static IEnumerable<Address> Addresses(List<Endpoint> endpoints, bool isNew) =>
        from endpoint in endpoints.Cast<RouteEndpoint>()
        from method in endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET", "POST"]
        from path in Paths(endpoint.RoutePattern)
        select new Address(isNew, endpoint.RoutePattern.RawText!, method, path);

    // without and with the optional parameters
    private static IEnumerable<string> Paths(RoutePattern pattern) => new[] { false, true }.Select(optional =>
    {
        var segments = new List<string>();
        foreach (var segment in pattern.PathSegments)
        {
            if (!optional && segment.Parts is [RoutePatternParameterPart { IsOptional: true }]) break;
            segments.Add(string.Concat(segment.Parts.Select(part => part switch
            {
                RoutePatternLiteralPart literal => literal.Content,
                RoutePatternSeparatorPart separator => separator.Content,
                RoutePatternParameterPart parameter => Sample(parameter),
                _ => throw new InvalidOperationException(pattern.RawText),
            })));
        }

        return "/" + string.Join('/', segments);
    }).Distinct();

    // a number also fits a parameter without a constraint, so /admin/wanted/5/search is seen in both hosts
    private static string Sample(RoutePatternParameterPart parameter)
    {
        var rules = string.Join(' ', parameter.ParameterPolicies.Select(policy => policy.Content));
        if (rules.Contains("Activity|History", StringComparison.Ordinal)) return "Activity";
        if (rules.Contains("^Blocked$", StringComparison.Ordinal)) return "Blocked";
        return rules.Contains("guid", StringComparison.Ordinal) ? "00000000-0000-0000-0000-000000000005" : "5";
    }

    private static bool IsWrittenIn(string route, string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return RoutePatternFactory.Parse(route).PathSegments.Zip(parts)
            .All(pair => pair.First.Parts is not [RoutePatternLiteralPart literal] || literal.Content == pair.Second);
    }
}
