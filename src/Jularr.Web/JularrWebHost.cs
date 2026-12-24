using Base.Web.Settings;
using Base.Accounts;
using Base.Core;
using Base.Web;
using Jularr.Backend.Service.Core;
using Jularr.Web.Game;

namespace Jularr.Web;

/// <summary>
/// Jularr's new host on base: its definition (id, name, roles, registration, desk window) and the calls of the base. It has no pages and no migrations of its own yet;
/// base's tables live in the schema "base" of Jularr's database (docs/DECISIONS.md), which base itself creates (<see cref="BaseAppOptions.Schema"/>).
/// </summary>
public static class JularrWebHost
{
    public const string AppIdValue = Jularr.Shared.BaseHostIdentity.AppId;

    /// <summary>The schema of base's tables in Jularr's database, so they never meet Jularr's own tables.</summary>
    public const string Schema = Jularr.Shared.BaseHostIdentity.Schema;

    /// <summary>The role of Jularr's media managers (the old role "media_manager"); the owner is "admin", a user is "member".</summary>
    public const string MediaManagerRole = "media_manager";

    public const string DefaultUrl = "http://127.0.0.1:5180";

    /// <summary>
    /// The definition. Registration is switched on with "member" as the role of a person who asks; the mode itself (invite, members, approval, open) is base's instance setting
    /// <c>people.registration</c>, which the owner sets to "approval" (the owner's decision of 2026-12-14: a stranger asks, the owner approves).
    /// </summary>
    public static BaseAppOptions Options => new(AppIdValue, "Jularr", typeof(JularrWebHost).Assembly)
    {
        Description = new Localized("Your own media library.", "Deine eigene Medienbibliothek."),
        Schema = Schema,
        Embeddable = true,
        ActionsDock = true,
        Registration = new RegistrationOptions { Role = "member" },
        // The people of the import keep signing in with their old password however late they first come: it counted on this server until then.
        ImportValidFor = TimeSpan.FromDays(3650),
        // Jularr's own setup after base's first account (the old /Setup wizard): JularrSetup
        Setup = JularrSetup.Steps,
        Roles =
        [
            new(Roles.Admin, new Localized("Administrator", "Administration")),
            new("member", new Localized("Member", "Mitglied")),
            new(MediaManagerRole, new Localized("Media manager", "Medienverwaltung")),
        ],
        // the menu: the places of every signed-in role first (the pages ask only for a session; the backend checks its own right for the mapped account), then the admin places in the owner's order
        // (docs/plans/admin-menu.md, "On base"): Dashboard and Activity with no heading, then the groups. A place the person may not open is not shown, so a member sees only the first four.
        // Not yet on base and so not listed: the other acquisition and connection pages.
        // Maintenance opens its first tab, Server; its other pages (Logs included) light it up through Also.
        Places =
        [
            new Base.Ui.Place(Pages.DiscoverBase.Route, "explore.title", Base.Ui.Ic.Spark, Base.Service.Permissions.Session),
            new Base.Ui.Place(Pages.MyLibraryPage.Path, "mylibrary.title", Base.Ui.Ic.Archive, Base.Service.Permissions.Session),
            new Base.Ui.Place("/calendar", "calendar.title", Base.Ui.Ic.Calendar, Base.Service.Permissions.Session),
            new Base.Ui.Place(Pages.FavoritesPageBase.Path, "favorites.title", "heart", Base.Service.Permissions.Session, [Pages.FavoritesKindPage.Path]),
            new Base.Ui.Place("/requests", "requests.place", Base.Ui.Ic.Inbox, Base.Service.Permissions.Session),
            new Base.Ui.Place(Pages.StatisticsPage.Path, "statistics.title", Base.Ui.Ic.Clock, Base.Service.Permissions.Session),
            new Base.Ui.Place(Pages.AdminDashboardPage.Path, "dashboard.title", Base.Ui.Ic.Grid, Pages.DownloadsPage.Permission),
            new Base.Ui.Place(Pages.ActivityPage.Path, "activity.title", Base.Ui.Ic.Activity, Pages.DownloadsPage.Permission),
            new Base.Ui.Place(Pages.WorksPage.Path, "works.title", Base.Ui.Ic.Book, Pages.WorkPage.Permission, [Pages.WorkPage.Path, Pages.UnidentifiedPage.Path, Pages.MatchesPage.Path, Pages.ImportListPage.Path]) { NavGroup = "nav.media" },
            new Base.Ui.Place(Pages.LibraryPage.Path, "library.title", Base.Ui.Ic.Folder, Pages.DownloadsPage.Permission, [Pages.LibraryFilesPage.Path, Pages.RenamePage.Path]) { NavGroup = "nav.media" },
            new Base.Ui.Place(Pages.DownloadViews.Overview, "downloads.title", Base.Ui.Ic.Download, Pages.DownloadsPage.Permission) { NavGroup = "nav.acquisition" },
            new Base.Ui.Place(Pages.WantedPage.Path, "wanted.title", Base.Ui.Ic.Star, Pages.DownloadsPage.Permission),
            new Base.Ui.Place(Pages.SearchPage.Path, "search.page_title", Base.Ui.Ic.Search, Pages.DownloadsPage.Permission),
            new Base.Ui.Place(Pages.SourcesPage.Path, "sources.title", Base.Ui.Ic.Globe, Pages.DownloadsPage.Permission, [Pages.SourcesAddPage.Path, Pages.TakeoverPage.Path, Pages.BrowserPage.Path]),
            new Base.Ui.Place(Pages.ProfilesPage.Path, "profiles.title", Base.Ui.Ic.List, Pages.DownloadsPage.Permission, [Pages.ProfileLanguagesPage.Path, Pages.CustomFormatsPage.Path, Pages.ReleaseGroupsPage.Path, Pages.QualitySizesPage.Path]),
            new Base.Ui.Place(Pages.ProvidersPage.Path, "integrations.title", Base.Ui.Ic.Link, Pages.DownloadsPage.Permission, [Pages.CatalogPage.Path, Pages.MediaServersPage.Path]) { NavGroup = "nav.connections" },
            new Base.Ui.Place(Pages.StoragePage.Path, "storage.title", Base.Ui.Ic.Disk, Pages.DownloadsPage.Permission) { NavGroup = "nav.connections" },
            new Base.Ui.Place(Pages.AiAdminPage.Path, "aiuse.title", Base.Ui.Ic.Spark, Pages.DownloadsPage.Permission) { NavGroup = "nav.connections" },
            new Base.Ui.Place(Pages.RequestReviewPage.Path, "nav.users", Base.Ui.Ic.User, Pages.DownloadsPage.Permission) { NavGroup = "nav.system" },
            new Base.Ui.Place(Pages.InstancePage.Path, "nav.settings", Base.Ui.Ic.Sliders, Pages.DownloadsPage.Permission) { NavGroup = "nav.system" },
            new Base.Ui.Place(Pages.LanguagesPage.Path, "nav.languages", Base.Ui.Ic.Globe, Pages.DownloadsPage.Permission) { NavGroup = "nav.system" },
            new Base.Ui.Place(Pages.ServerPage.Path, "nav.maintenance", Base.Ui.Ic.Cpu, Pages.DownloadsPage.Permission, [Pages.LogsPage.Path]) { NavGroup = "nav.system" },
            // settings areas of a person (not in the menu of places): the same data as the old Settings page
            new Base.Ui.Place(Pages.PlaybackSettingsPage.Path, "playback.title", Base.Ui.Ic.Video, Base.Service.Permissions.Session, SettingsGroup: "settings.group.media", SubKey: "playback.sub"),
            new Base.Ui.Place(Pages.LanguageSettingsPage.Path, "languages.title", Base.Ui.Ic.Globe, Base.Service.Permissions.Session, SettingsGroup: "settings.group.media", SubKey: "languages.sub"),
            new Base.Ui.Place(Pages.AniListSettingsPage.Path, "anilist.title", Base.Ui.Ic.Link, Base.Service.Permissions.Session, SettingsGroup: "settings.group.media", SubKey: "anilist.sub"),
            new Base.Ui.Place(Pages.DevicePairPage.Path, "devices.pair.title", Base.Ui.Ic.Monitor, Base.Service.Permissions.Session, SettingsGroup: "settings.group.media", SubKey: "devices.sub"),
            new Base.Ui.Place(Pages.RemotePage.Path, "remote.title", Base.Ui.Ic.Phone, Base.Service.Permissions.Session, SettingsGroup: "settings.group.media", SubKey: "remote.sub"),
        ],
    };

    /// <summary>The connection string base uses: BASE_DB as given, else JULARR_DB (the database of the old host). Base puts its tables into the schema itself. Null when neither is set.</summary>
    public static string? ResolveConnection(Func<string, string?> setting) =>
        setting("BASE_DB") is { Length: > 0 } given ? given : setting("JULARR_DB") is { Length: > 0 } jularr ? jularr : null;

    /// <summary>Base's data folder inside Jularr's own (DataPath), when <c>BASE_DATA</c> is not set.</summary>
    public const string BaseDataFolder = Jularr.Shared.BaseHostIdentity.DataFolder;

    /// <summary>Makes the app of this program: <see cref="Add"/>, then <see cref="Map"/>. <paramref name="configure"/> lets the program or a test change the host (the connection, the test server).</summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateSlimBuilder(args);
        configure?.Invoke(builder);
        Add(builder, hostHasJularrServices: false);
        var app = builder.Build();
        Map(app);
        return app;
    }

    /// <summary>
    /// Step 1 of 3 for a host (this program, or another one that serves these pages in its own process): base and what the pages need. It takes the builder because base's own call does.
    /// Base's data folder is <c>BASE_DATA</c>, else the folder "base" under Jularr's DataPath (never a folder relative to the program, which the image does not let it write).
    /// <paramref name="hostHasJularrServices"/>: true when the host has called <c>AddJularrServices</c>, which brings the backend's services and the data protection; they are then not added again.
    /// </summary>
    public static void Add(WebApplicationBuilder builder, bool hostHasJularrServices, Func<BaseAppOptions, BaseAppOptions>? define = null)
    {
        var configuration = builder.Configuration;
        if (ResolveConnection(key => configuration[key]) is { } connection) configuration["BASE_DB"] = connection;
        if (string.IsNullOrEmpty(configuration["BASE_DATA"])) configuration["BASE_DATA"] = Path.Combine(ServiceApi.DataFolder(configuration), BaseDataFolder);
        // the people come over right after base's migrations, so base offers no first setup (and logs no code) where there is somebody
        var start = new PeopleStart();
        builder.Services.AddSingleton(start);
        builder.AddBase((define?.Invoke(Options) ?? Options) with { AfterMigrations = start.RunAsync });
        if (!hostHasJularrServices)
        {
            // The backend's services on the same database as the old host (it reads JULARR_DB); its jobs and migrations stay in the old host (see AddJularrBackendServices).
            if (configuration["BASE_DB"] is { Length: > 0 } db) configuration["JULARR_DB"] = db;
            builder.Services.AddJularrBackendServices(configuration);
            // The same key ring and application name as the old host (one shared call), so secrets protected there are read here.
            builder.Services.AddJularrDataProtection(configuration);
        }

        AddPersonChanged(builder.Services, configuration);
        // one sign-in: the backend takes base's session, refuses its own passwords, and what it ends or changes reaches base
        builder.Services.AddSingleton<OneSignIn>();
        builder.Services.AddSingleton<HostSignIn>(provider => provider.GetRequiredService<OneSignIn>());
        // Jularr's card on base's person page (request rule, blocked media, transcoding priority, source checks), instead of the old Accounts and Request users pages
        builder.Services.AddScoped<IPersonCard, Pages.PersonJularrCard>();
        builder.Services.AddSingleton<IRegistrationHook, JoinHook>();
        builder.Services.AddSingleton<IPersonDeleting, PersonDeletingHook>();
        // every page is served here; a host that leaves areas out registers its own after this call
        builder.Services.AddSingleton(new HostedPages());
    }

    /// <summary>
    /// Step 2 of 3: base's middleware and pages, then Jularr's doors. It takes the application because base's calls do. The middleware (security headers, error page, compression)
    /// applies to every request that passes it, the host's own included, so a host calls this before its own endpoints' middleware is added.
    /// </summary>
    public static void Map(WebApplication app)
    {
        app.UseBase();
        MapEndpoints(app, hostServesFiles: false);
    }

    /// <summary>
    /// The pages and doors alone, for a host that gives base's requests a branch of their own (<c>BaseApp.IsBaseRequest</c>, which holds every one of these).
    /// <paramref name="hostServesFiles"/>: the host serves the two cover addresses and the emulator's files itself, so they are not mapped a second time.
    /// </summary>
    public static void MapEndpoints(WebApplication app, bool hostServesFiles)
    {
        app.MapBase();
        if (!hostServesFiles) app.MapCovers();
        // Jularr's own doors are base requests like its pages: the same headers, error page and compression
        var doors = app.MapGroup("").WithMetadata(Base.Ui.BaseEndpoint.Mark);
        doors.MapGameFrame(app, emulatorFiles: !hostServesFiles);       // the emulator of the play screen: its files and, on its own answer only, its wider content policy
        doors.MapGamePlay();                                            // what the play page reads and writes
    }

    /// <summary>Step 3 of 3, before the host starts to answer: brings base's tables up to date (in the schema "base"), stores the registration mode once and, when switched on, imports the people.</summary>
    public static async Task PrepareAsync(WebApplication app, CancellationToken ct = default, bool importPeople = false)
    {
        if (string.IsNullOrWhiteSpace(app.Configuration["BASE_DB"]))
            throw new InvalidOperationException("BASE_DB is not set: Jularr.Web needs the database (BASE_DB, or JULARR_DB for the database of the old host).");
        ct.ThrowIfCancellationRequested();
        if (importPeople || AccountImport.IsOn(app.Configuration[AccountImport.SwitchName]))
            app.Services.GetRequiredService<PeopleStart>().Step = () => ImportPeopleAsync(app, ct);
        await app.StartBaseAsync();
        ct.ThrowIfCancellationRequested();
        await StoreRegistrationModeAsync(app, ct);
    }

    /// <summary>Stage 1.3b: base's person changes reach Jularr's own accounts (one hook; the connection is BASE_DB, read when the hook is first used).</summary>
    public static void AddPersonChanged(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(sp => new PersonChangeLogic(sp.GetRequiredService<PersonChangeAccounts>(), sp.GetRequiredService<ILogger<PersonChangeLogic>>()));
        services.AddSingleton<IPersonChanged, PersonChangedHook>();
    }

    /// <summary>The start step of stage 1.2 (with <c>JULARR_IMPORT_PEOPLE</c>, or when the host asks for it): the accounts of the old host become base people, once.</summary>
    private static async Task ImportPeopleAsync(WebApplication app, CancellationToken ct)
    {
        var import = new AccountImport(new AccountImportData(app.Configuration["BASE_DB"]!), app.Services.GetRequiredService<PeopleImport>(), app.Services.GetRequiredService<SettingsStore>(), app.Services.GetRequiredService<SettingRules>(), app.Services.GetRequiredService<ILogger<AccountImport>>());
        await import.RunAsync(ct);
    }

    /// <summary>
    /// The registration mode, stored once while none is stored (a mode the owner chose later on base's installation page stays). A fresh installation (no first owner yet) gets the owner's choice of
    /// 2026-12-14, "approval" (a stranger asks, the owner approves). An installation that ran before keeps what it had: "approval" when its own module Registration was on, else "invite" (nobody comes in alone),
    /// so an upgrade never opens the registration by itself. Without Jularr's tables (a host started on an empty database) nothing is stored.
    /// </summary>
    private static async Task StoreRegistrationModeAsync(WebApplication app, CancellationToken ct)
    {
        var store = app.Services.GetRequiredService<SettingsStore>();
        if ((await store.GetInstanceAsync()).ContainsKey(RegistrationPolicy.SettingKey)) return;
        if (await RegistrationModeData.ModeAsync(app.Configuration["BASE_DB"]!, ct) is not { } mode) return;
        var json = System.Text.Json.JsonSerializer.Serialize(mode);
        await store.SetInstanceAsync(RegistrationPolicy.SettingKey, json);
        app.Services.GetRequiredService<RegistrationPolicy>().Apply(json);
    }

    /// <summary>The start of this program: <see cref="PrepareAsync"/>, then the server.</summary>
    public static async Task StartAsync(WebApplication app)
    {
        await PrepareAsync(app);
        await app.StartAsync();
    }
}

// What this start does right after base's migrations (BaseAppOptions.AfterMigrations); set before base is started.
internal sealed class PeopleStart
{
    public Func<Task>? Step { get; set; }

    public Task RunAsync() => Step?.Invoke() ?? Task.CompletedTask;
}
