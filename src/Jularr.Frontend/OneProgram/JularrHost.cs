using System.Globalization;
using System.Text.RegularExpressions;
using Base.Ui;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Core.Localization;
using Jularr.Frontend.Framework;
using Jularr.Frontend.Localization;
using Jularr.Frontend.Modules.Live;
using Jularr.Frontend.Modules.Pwa;
using Jularr.Frontend.Pages.Shared;
using Jularr.Web;
using Jularr.Web.Game;
using Jularr.Workers;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing.Matching;
using Microsoft.AspNetCore.StaticFiles;
using Npgsql;

namespace Jularr.Frontend.OneProgram;

// The program: the old pages and API, and with JULARR_NEW_PAGES on also base's pages in the same process. Off, nothing of base is registered, mapped or
// run. Program.cs calls the steps in this order: AddServices, PrepareDatabaseAsync, UsePipeline.
public static class JularrHost
{
    // Base's two pools and the pool of the sessions read for the old pages stay together with the old lanes under PostgreSQL's connections.
    public const int BasePoolSize = 6;
    public const int BaseSessionPoolSize = 4;

    public static void AddServices(WebApplicationBuilder builder)
    {
        var pages = NewPages.Parse(builder.Configuration[NewPages.Setting]);
        builder.Services.AddSingleton(pages);
        builder.Services.AddRazorPages(options => options.Conventions.AddJularrPages());

        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options => options.LoginPath = "/Account/Login");
        builder.Services.AddAuthorization();

        builder.Services.AddJularrServices(builder.Configuration);
        if (PreviewMode.IsOn(builder.Configuration)) PreviewMode.Add(builder.Services);
        builder.Services.AddJularrWorkers(preview: PreviewMode.IsOn(builder.Configuration));
        builder.Services.AddJularrLocalization(UiResources.English, UiCatalogs.Load());
        builder.Services.AddScoped<UiText>();
        if (!PreviewMode.IsOn(builder.Configuration)) builder.Services.AddHostedService<LanDiscoveryService>();
        builder.Services.AddScoped<AdminMenuCounters>();
        builder.Services.AddSingleton<ShellNavigation>();
        builder.Services.AddSingleton<FrontendAssets>();
        builder.Services.AddSingleton<Jularr.Web.IClientFiles, ClientFiles>();
        builder.Services.AddJularrCompression();

        // A stop (an update, docker stop) ends within this budget: open requests finish, workers begin nothing new and cut a running step after a
        // short grace. compose.yaml gives the container a few seconds more before it is killed.
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(15));

        if (pages.IsOn) AddNewPages(builder, pages);
    }

    private static void AddNewPages(WebApplicationBuilder builder, NewPages pages)
    {
        var services = builder.Services;
        var start = new NewPagesStart();
        services.AddSingleton(start);
        JularrWebHost.Add(builder, hostHasJularrServices: true, options => options with
        {
            Places = pages.Places(options.Places),
            Setup = pages.Has(NewPageAreas.Admin) ? options.Setup : null,
            PoolSize = BasePoolSize,
            BeforeMigrations = start.BackUpAsync
        });

        var database = builder.Configuration["JULARR_DB"];
        services.AddKeyedSingleton<NpgsqlDataSource>(ServiceApi.BaseDataSource, (_, _) => Base.Data.Database.Create(
            new NpgsqlConnectionStringBuilder(database) { SearchPath = null, MaxPoolSize = BaseSessionPoolSize }.ConnectionString, null, JularrWebHost.Schema));

        // an address both sides have leads to the old page unless it is written as the new one is; a new page of an area that is off is never chosen
        services.AddSingleton<MatcherPolicy>(new HostRoutePolicy(BaseEndpoint.Is,
            endpoint => endpoint is RouteEndpoint route && !pages.Serves(route.RoutePattern.RawText ?? "")));
    }

    // The database update, then (new pages on) base's own. Null: both are current. A failure is what the maintenance page shows; nothing else starts.
    public static async Task<DatabaseUpgradeFailure?> PrepareDatabaseAsync(WebApplication app, Action<DatabaseUpgradeProgress>? progress, CancellationToken ct)
    {
        if (PreviewMode.IsOn(app.Configuration))
            app.Logger.LogWarning("{Setting} is on: a preview to click through. No background job runs but the rows of Discover, and no other machine is reached.", PreviewMode.Setting);
        var failure = await DatabaseUpgrade.RunAsync(app.Services, ct, progress);
        if (failure is not null) return failure;
        if (app.Services.GetRequiredService<NewPages>().IsOn) return await app.Services.GetRequiredService<NewPagesStart>().RunAsync(app, progress, ct);
        await WarnOfPasswordsReplacedOnBaseAsync(app, ct);
        return null;
    }

    // With the new pages off again the passwords of before the switch count: say once per start for whom that is another one than on the new pages.
    private static async Task WarnOfPasswordsReplacedOnBaseAsync(WebApplication app, CancellationToken ct)
    {
        try
        {
            var ids = await app.Services.GetRequiredService<PersonChangeAccounts>().ReadAccountsWithPasswordReplacedOnBaseAsync(ct);
            if (ids.Count > 0)
            {
                app.Logger.LogWarning("{Setting} is off: the account(s) {Accounts} replaced their password on the new pages and sign in here with the one from before.",
                    NewPages.Setting, string.Join(", ", ids));
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            app.Logger.LogDebug(exception, "Passwords replaced on the new pages could not be looked up.");
        }
    }

    public static void UsePipeline(WebApplication app)
    {
        var pages = app.Services.GetRequiredService<NewPages>();
        app.UseExceptionHandler();
        app.UseTrustedProxies();
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        app.UseJularrHttpsRedirection();
        if (pages.IsOn)
        {
            // before the routing: this one file of base's has the colour the person chose for the app's sign
            app.Use((context, next) =>
            {
                if (HttpMethods.IsGet(context.Request.Method) && context.Request.Path == "/apple-touch-icon.png") context.Request.Path = PwaEndpoint.AppleIcon;
                return next(context);
            });
            app.UseBaseRequests();
        }

        app.UseResponseCompression();
        // EmulatorJS cores are .data files; pdf.js loads character maps, standard fonts and colour profiles.
        var contentTypes = new FileExtensionContentTypeProvider();
        contentTypes.Mappings[".data"] = "application/octet-stream";
        contentTypes.Mappings[".bcmap"] = "application/octet-stream";
        contentTypes.Mappings[".pfb"] = "application/octet-stream";
        contentTypes.Mappings[".icc"] = "application/octet-stream";
        app.UseStaticFiles(new StaticFileOptions
        {
            ContentTypeProvider = contentTypes,
            OnPrepareResponse = context =>
            {
                // Content fingerprints make these public assets immutable across releases.
                // Other resources (if any) must revalidate, never use the immutable policy.
                var immutable = context.Context.Request.Path.StartsWithSegments("/build/assets")
                    && Regex.IsMatch(context.File.Name, @"-[A-Za-z0-9_-]{8,}\.");
                context.Context.Response.Headers.CacheControl = immutable
                    ? "public,max-age=31536000,immutable"
                    : "public,no-cache";

                // the play screen of the new pages runs the emulator in a frame without an origin, which reads these files
                if (pages.IsOn && context.Context.Request.Path.StartsWithSegments("/emulator")) GameFrame.AllowFrame(context.Context);
            }
        });
        app.UseJularrErrorPages();
        // With the new pages on, a request was routed before this and is not routed twice; an error page shown again is routed here.
        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthentication();
        if (pages.IsOn) app.UseOneSignInAddresses();
        app.UseJularrSetupGate();
        app.UseAuthorization();

        // Every page's server time against its budget; the shell and the page handler report their parts.
        app.UseJularrPageTimings();

        // Resolve the full DB-backed language pack once per Razor request, after authorization.
        // Static resources and API service requests do not pass through localization rendering.
        app.Use(async (context, next) =>
        {
            if (context.GetEndpoint()?.Metadata.GetMetadata<PageActionDescriptor>() is not null)
            {
                // The same values the antiforgery token sets itself: any other value is overridden by it and logged as a warning on every page with a form.
                context.Response.Headers.CacheControl = "no-cache, no-store";
                context.Response.Headers.Pragma = "no-cache";
                var texts = context.RequestServices.GetRequiredService<UiText>();
                await texts.InitializeAsync(context);

                // Culture covers downstream rendering.
                var culture = CultureInfo.GetCultureInfo(texts.Locale);
                CultureInfo.CurrentCulture = culture;
                CultureInfo.CurrentUICulture = culture;
            }

            await next(context);
        });

        if (app.Environment.IsDevelopment())
        {
            // The end-to-end tests force an unhandled exception here to see the 500 page.
            IResult Fail() => throw new InvalidOperationException("Forced failure with a secret detail.");
            app.MapGet("/Development/Fail", Fail).AllowAnonymous();
        }

        app.MapJularrHealth();
        app.MapJularrServices();
        app.MapJularrLive();
        app.MapJularrPwa();
        app.MapRazorPages();
        // the old host serves the covers and the emulator's files itself: one owner per address
        if (!pages.IsOn) return;
        JularrWebHost.MapEndpoints(app, hostServesFiles: true);
        MapWaysToTheOldPages(app, pages);
    }

    // The new pages link to a title and to a work everywhere. With that area off its address leads on to the old host's page of the same thing.
    private static void MapWaysToTheOldPages(WebApplication app, NewPages pages)
    {
        void Lead(string from, string to) => app.MapGet(from + "{id:long}", (long id) => Results.Redirect(to + id.ToString(CultureInfo.InvariantCulture))).AllowAnonymous();
        if (!pages.Has(NewPageAreas.Title)) Lead("/title/", "/Details/");
        if (!pages.Has(NewPageAreas.Admin)) Lead("/works/", "/Admin/Works/");
    }
}
