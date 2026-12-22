using Base.Accounts;
using Base.Core;
using Base.Web;
using Jularr.Backend.Service.Core;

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
        AppIcon = "jularr",
        Look = Base.Ui.Look.Default with { Side = Base.Ui.Side.Narrow },
        Registration = new RegistrationOptions { Role = "member" },
        Places =
        [
            new("/discover", "preview.place.alles", Base.Ui.Ic.Grid, Base.Service.Permissions.Session) { PhoneBar = true }, new("/discover/filme", "preview.place.filme", Base.Ui.Ic.Video, Base.Service.Permissions.Session),
            new("/discover/serien", "preview.place.serien", Base.Ui.Ic.Monitor, Base.Service.Permissions.Session), new("/discover/anime", "preview.place.anime", Base.Ui.Ic.Spark, Base.Service.Permissions.Session),
            new("/discover/manga", "preview.place.manga", Base.Ui.Ic.Manga, Base.Service.Permissions.Session), new("/discover/lightnovels", "preview.place.lightnovels", Base.Ui.Ic.Novel, Base.Service.Permissions.Session),
            new("/discover/buecher", "preview.place.buecher", Base.Ui.Ic.Book, Base.Service.Permissions.Session), new("/discover/musik", "preview.place.musik", Base.Ui.Ic.Music, Base.Service.Permissions.Session),
            new("/discover/spiele", "preview.place.spiele", Base.Ui.Ic.Gamepad, Base.Service.Permissions.Session),
            new("/library", "preview.place.library", Base.Ui.Ic.Archive, Base.Service.Permissions.Session) { NavGroup = "preview.group.mine", PhoneBar = true },
            new("/calendar", "preview.place.calendar", Base.Ui.Ic.Calendar, Base.Service.Permissions.Session) { NavGroup = "preview.group.mine" },
            new("/favorites", "preview.place.favorites", "heart", Base.Service.Permissions.Session) { NavGroup = "preview.group.mine", PhoneBar = true },
            new("/requests", "preview.place.requests", Base.Ui.Ic.Inbox, Base.Service.Permissions.Session) { NavGroup = "preview.group.mine" },
            new("/anilist", "preview.place.anilist", Base.Ui.Ic.List, Base.Service.Permissions.Session) { NavGroup = "preview.group.mine" },
            new("/activity", "preview.place.admin", Base.Ui.Ic.Shield, Base.Service.Permissions.Session, Foot: true, Check: c => c.Role == Roles.Admin),
            new("/settings", "preview.place.settings", Base.Ui.Ic.Sliders, Base.Service.Permissions.Session, Foot: true),
        ],

        Roles =
        [
            new(Roles.Admin, new Localized("Administrator", "Administration")),
            new("member", new Localized("Member", "Mitglied")),
            new(MediaManagerRole, new Localized("Media manager", "Medienverwaltung")),
        ],
    };

    /// <summary>The connection string base uses: BASE_DB as given, else JULARR_DB (the database of the old host). Base puts its tables into the schema itself. Null when neither is set.</summary>
    public static string? ResolveConnection(Func<string, string?> setting) =>
        setting("BASE_DB") is { Length: > 0 } given ? given : setting("JULARR_DB") is { Length: > 0 } jularr ? jularr : null;

    /// <summary>Makes the app. <paramref name="configure"/> lets the program or a test change the host (the connection, the test server).</summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateSlimBuilder(args);
        configure?.Invoke(builder);
        builder.AddBase(Options);
        // The backend's services on the same database as the old host (it reads JULARR_DB); its jobs and migrations stay in the old host (see AddJularrBackendServices).
        if (builder.Configuration["BASE_DB"] is { Length: > 0 } db) builder.Configuration["JULARR_DB"] = db;
        builder.Services.AddJularrBackendServices(builder.Configuration);
        // The same key ring and application name as the old host (one shared call), so secrets protected there are read here.
        builder.Services.AddJularrDataProtection(builder.Configuration);
        AddPersonChanged(builder.Services, builder.Configuration);
        var app = builder.Build();
        app.UseBase();
        app.MapBase();
        return app;
    }

    /// <summary>Stage 1.3b: base's person changes reach Jularr's own accounts (one hook; the connection is BASE_DB, read when the hook is first used).</summary>
    public static void AddPersonChanged(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(sp => new PersonChangeLogic(sp.GetRequiredService<PersonChangeAccounts>(), sp.GetRequiredService<ILogger<PersonChangeLogic>>()));
        services.AddSingleton<IPersonChanged, PersonChangedHook>();
    }

    /// <summary>The start step of stage 1.2: only when <c>JULARR_IMPORT_PEOPLE</c> is true (off by default), the accounts of the old host become base people, once.</summary>
    private static async Task ImportPeopleIfOnAsync(WebApplication app)
    {
        if (!AccountImport.IsOn(app.Configuration[AccountImport.SwitchName])) return;
        var import = new AccountImport(new AccountImportData(app.Configuration["BASE_DB"]!), app.Services.GetRequiredService<PeopleImport>(), app.Services.GetRequiredService<ILogger<AccountImport>>());
        await import.RunAsync();
    }

    /// <summary>Brings base's tables up to date (in the schema "base") and starts.</summary>
    public static async Task StartAsync(WebApplication app)
    {
        if (string.IsNullOrWhiteSpace(app.Configuration["BASE_DB"]))
            throw new InvalidOperationException("BASE_DB is not set: Jularr.Web needs the database (BASE_DB, or JULARR_DB for the database of the old host).");
        await app.StartBaseAsync();
        await ImportPeopleIfOnAsync(app);
        await app.StartAsync();
    }
}
