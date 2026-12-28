using Base.Web.Settings;
using Base.Accounts;
using Base.Core;
using Base.Ui;
using Base.Web;
using Jularr.Backend.Service.Core;
using Jularr.Web.Game;
using Jularr.Web.Pages;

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
        AppIcon = AppIdValue,
        Registration = new RegistrationOptions { Role = "member" },
        // Jularr's own setup after base's first account (the old /Setup wizard): JularrSetup
        Setup = JularrSetup.Steps,
        Roles =
        [
            new(Roles.Admin, new Localized("Administrator", "Administration")),
            new("member", new Localized("Member", "Mitglied")),
            new(MediaManagerRole, new Localized("Media manager", "Medienverwaltung")),
        ],
        FrameBar = () => new Components.ListenPlayer(),
        Places = JularrMenu.Places,
    };

    /// <summary>The connection string base uses: BASE_DB as given, else JULARR_DB (the database of the old host). Base puts its tables into the schema itself. Null when neither is set.</summary>
    public static string? ResolveConnection(Func<string, string?> setting) =>
        setting("BASE_DB") is { Length: > 0 } given ? given : setting("JULARR_DB") is { Length: > 0 } jularr ? jularr : null;

    /// <summary>Base's data folder inside Jularr's own (DataPath), when <c>BASE_DATA</c> is not set.</summary>
    public const string BaseDataFolder = "base";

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
    public static void Add(WebApplicationBuilder builder, bool hostHasJularrServices)
    {
        var configuration = builder.Configuration;
        if (ResolveConnection(key => configuration[key]) is { } connection) configuration["BASE_DB"] = connection;
        if (string.IsNullOrEmpty(configuration["BASE_DATA"])) configuration["BASE_DATA"] = Path.Combine(ServiceApi.DataFolder(configuration), BaseDataFolder);
        builder.AddBase(Options);
        if (!hostHasJularrServices)
        {
            // The backend's services on the same database as the old host (it reads JULARR_DB); its jobs and migrations stay in the old host (see AddJularrBackendServices).
            if (configuration["BASE_DB"] is { Length: > 0 } db) configuration["JULARR_DB"] = db;
            builder.Services.AddJularrBackendServices(configuration);
            // The same key ring and application name as the old host (one shared call), so secrets protected there are read here.
            builder.Services.AddJularrDataProtection(configuration);
        }

        AddPersonChanged(builder.Services, configuration);
        // Jularr's card on base's person page (request rule, blocked media, transcoding priority, source checks), instead of the old Accounts and Request users pages
        builder.Services.AddScoped<IPersonCard, Pages.PersonJularrCard>();
        builder.Services.AddScoped<Pages.FavoriteReads>();
        builder.Services.AddSingleton<IRegistrationHook, JoinHook>();
        builder.Services.AddSingleton<IMenuBadges>(sp => new MenuCounts(ct => MenuCountsData.ReadAsync(configuration["BASE_DB"]!, ct), TimeProvider.System, sp.GetRequiredService<ILogger<MenuCounts>>(), sp.GetRequiredService<MenuCountsLive>().Changed));
    }

    /// <summary>
    /// Step 2 of 3: base's middleware and pages, then Jularr's doors. It takes the application because base's calls do. The middleware (security headers, error page, compression)
    /// applies to every request that passes it, the host's own included, so a host calls this before its own endpoints' middleware is added.
    /// </summary>
    public static void Map(WebApplication app)
    {
        app.UseBase();
        app.MapBase();
        app.MapCovers();
        app.MapGameFrame();       // the emulator of the play screen: its files and, on its own answer only, its wider content policy
        app.MapGamePlay();        // what the play page reads and writes
    }

    /// <summary>Step 3 of 3, before the host starts to answer: brings base's tables up to date (in the schema "base"), stores the registration mode once and, when switched on, imports the people.</summary>
    public static async Task PrepareAsync(WebApplication app, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(app.Configuration["BASE_DB"]))
            throw new InvalidOperationException("BASE_DB is not set: Jularr.Web needs the database (BASE_DB, or JULARR_DB for the database of the old host).");
        ct.ThrowIfCancellationRequested();
        await app.StartBaseAsync();
        ct.ThrowIfCancellationRequested();
        await LibraryKind.ReadOnAsync(app.Configuration["BASE_DB"]!, ct);
        await StoreRegistrationModeAsync(app, ct);
        await ImportPeopleIfOnAsync(app, ct);
    }

    /// <summary>Stage 1.3b: base's person changes reach Jularr's own accounts (one hook; the connection is BASE_DB, read when the hook is first used).</summary>
    public static void AddPersonChanged(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(sp => new PersonChangeLogic(sp.GetRequiredService<PersonChangeAccounts>(), sp.GetRequiredService<ILogger<PersonChangeLogic>>()));
        services.AddSingleton<IPersonChanged, PersonChangedHook>();
    }

    /// <summary>The start step of stage 1.2: only when <c>JULARR_IMPORT_PEOPLE</c> is true (off by default), the accounts of the old host become base people, once.</summary>
    private static async Task ImportPeopleIfOnAsync(WebApplication app, CancellationToken ct)
    {
        if (!AccountImport.IsOn(app.Configuration[AccountImport.SwitchName])) return;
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
