using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Base.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Integrations.Data.Common;
using Jularr.Integrations.Data.Browser;
using Jularr.Integrations.Logic.AniBridge;
using Jularr.Integrations.Logic.MyDubList;
using Jularr.Integrations.Logic.AniList;
using Jularr.Integrations.Logic.AnnasArchive;
using Jularr.Integrations.Logic.Browser;
using Jularr.Integrations.Logic.Codex;
using Jularr.Integrations.Logic.Djvu;
using Jularr.Integrations.Logic.Igdb;
using Jularr.Integrations.Logic.Libretro;
using Jularr.Integrations.Logic.MusicBrainz;
using Jularr.Integrations.Logic.Wikimedia;
using Jularr.Integrations.Logic.Common;
using Jularr.Integrations.Logic.Apple;
using Jularr.Integrations.Logic.Dnb;
using Jularr.Integrations.Logic.Gutenberg;
using Jularr.Integrations.Logic.AcoustId;
using Jularr.Integrations.Logic.Fanart;
using Jularr.Integrations.Logic.Hardcover;
using Jularr.Integrations.Logic.Opds;
using Jularr.Integrations.Logic.OpenLibrary;
using Jularr.Integrations.Logic.MediaServer;
using Jularr.Integrations.Logic.Plex;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Nas;
using Jularr.Integrations.Logic.Storage;
using Jularr.Integrations.Logic.Newznab;
using Jularr.Integrations.Logic.Narou;
using Jularr.Integrations.Logic.Nyaa;
using Jularr.Integrations.Logic.Sabnzbd;
using Jularr.Integrations.Logic.Qbittorrent;
using Jularr.Integrations.Logic.Servarr;
using Jularr.Integrations.Logic.Tmdb;
using Jularr.Integrations.Logic.Tvdb;
using Jularr.Integrations.Logic.Usenet;
using Jularr.Backend.Service.Core.Localization;
using Jularr.Backend.Service.Admin.Activity.V1;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.System.Operation.V1;
using Jularr.Backend.Service.Admin.Provider.V1;
using Jularr.Backend.Service.User.Reading.V1;
using Jularr.Backend.Service.Admin.Wanted.V1;
using Jularr.Backend.Service.System.Acquisition.V1;
using Jularr.Backend.Service.User.Playback.V1;
using Jularr.Backend.Service.Public.Localization.V1;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Jularr.Integrations.Data.Database;
using Jularr.Integrations.Logic.Database;
using Jularr.Integrations.Logic.Subtitles;
using Jularr.Integrations.Logic.Synology;
using Jularr.Integrations.Logic.Ocr;
using Jularr.Integrations.Logic.Translation;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Service.Public.Authentication.V1;

namespace Jularr.Backend.Service.Core
{
    public static class ServiceApi
    {
        public const string AuthenticationNonceCookieName = "jularr.auth_nonce";
        public const string DevicePairingCookieName = "jularr.device_pairing";
        public const string DevicePairingRateLimit = "device-pairing";
        // A cast device fetches a segment every few seconds, and several at once after a seek.
        public const string CastRateLimit = "cast";
        // Generous, for several phones and TVs behind one address; a phone's commands are also counted on their own (RemoteSignals).
        public const string RemoteRateLimit = "remote";
        public const string DeviceApprovalRateLimit = "device-approval";
        public const string SessionScheme = "jularr.session";
        public const string DeviceBearerScheme = "jularr.device";
        public const string BaseSessionScheme = "jularr.base";

        // The keyed data source on base's schema of the same database.
        public const string BaseDataSource = "jularr.base";
        public const string DeviceTokenHeader = "Jularr-Device-Token";
        public const string AdminPolicyName = "jularr.admin";
        public const string StorageReadPolicyName = "storage.read";
        public const string RulesReadPolicyName = "rules.read";
        public const string MediaReadPolicyName = "media.read";
        public const string RequestsReadPolicyName = "requests.read";
        public const string WantedReadPolicyName = "wanted.read";
        public const string AcquisitionManagePolicyName = "acquisition.manage";
        public const string LocalizationReadPolicyName = "localization.read";
        public const string AccountsReadPolicyName = "accounts.read";
        public const string ProvidersReadPolicyName = "providers.read";
        public const string InstanceSettingsReadPolicyName = "instance.settings.read";
        public const string BackupReadPolicyName = "backup.read";

        /// <summary>The old host: the backend's services (<see cref="AddJularrBackendServices"/>) plus every host concern.</summary>
        public static IServiceCollection AddJularrServices(this IServiceCollection services, IConfiguration configuration) =>
            AddJularrHostServices(services.AddJularrBackendServices(configuration), configuration);

        /// <summary>
        /// Only data, logic and service registrations: the databases, options, integrations and every service. No sign-in, cookies, data protection, antiforgery, error handling,
        /// rate limits or hosted services, so a host that has its own (Jularr.Web, on base) takes this alone. A service that needs <c>IDataProtectionProvider</c> gets the host's.
        /// </summary>
        public static IServiceCollection AddJularrBackendServices(this IServiceCollection services, IConfiguration configuration)
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(configuration);

            // Own the database lifetime.
            var connectionString = configuration["JULARR_DB"];
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException("JULARR_DB must be configured explicitly.");
            }

            // Web requests and background work draw on pools of their own.
            var webStatementTimeout = configuration.GetValue<TimeSpan?>("Database:WebStatementTimeout") ?? SqlLanes.WebStatementTimeout;
            var workerStatementTimeout = configuration.GetValue<TimeSpan?>("Database:WorkerStatementTimeout") ?? SqlLanes.WorkerStatementTimeout;
            // The sessions of the base host live in its schema of this same database; its own data source, its own pool, and the Search Path is base's schema alone (base refuses any other).
            services.AddKeyedSingleton(BaseDataSource, (_, _) => Base.Data.Database.Create(new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = null }.ConnectionString, null, Jularr.Shared.BaseHostIdentity.Schema));
            services.AddSingleton(provider => new SessionReader(provider.GetRequiredKeyedService<NpgsqlDataSource>(BaseDataSource)));
            services.AddSingleton(_ => SqlDatabase.Create(connectionString, SqlLane.Web, SqlLanes.WebPoolSize, SqlLanes.WebIdleInTransaction, webStatementTimeout));
            services.AddKeyedSingleton(SqlLane.Worker, (_, _) => SqlDatabase.Create(connectionString, SqlLane.Worker, SqlLanes.WorkerPoolSize, SqlLanes.WorkerIdleInTransaction, workerStatementTimeout));
            services.AddSingleton(provider => new DatabaseBaseline(connectionString, provider.GetRequiredService<IOptions<BackupOptions>>().Value, provider.GetRequiredService<PostgresBackupTools>(),
                logger: provider.GetRequiredService<ILoggerFactory>().CreateLogger<DatabaseBaseline>()));

            // Persistent state lives under one folder, /data in the image; every feature works without further settings.
            var data = DataFolder(configuration);
            string Folder(string? configured, string name) => configured is { Length: > 0 } ? configured : Path.Combine(data, name);
            var keyDirectory = KeyDirectory(configuration);

            services.Configure<AuthenticationOptions>(configuration.GetSection("Authentication"));
            services.Configure<LocalTranslationOptions>(configuration.GetSection("LocalTranslation"));
            services.Configure<StorageOptions>(configuration.GetSection("Storage"));
            services.Configure<MediaOptions>(options =>
            {
                configuration.GetSection("Media").Bind(options);
                options.TrickplayPath = Folder(options.TrickplayPath, "trickplay");
                options.TranslationPath = Folder(options.TranslationPath, "translation");
                options.OcrPath = Folder(options.OcrPath, "ocr");
                options.SpeechPath = Folder(options.SpeechPath, "speech");
                options.CoversPath = Folder(options.CoversPath, "covers");
                options.ReadingCachePath = Folder(options.ReadingCachePath, "reading");
            });
            services.Configure<BrowserOptions>(options =>
            {
                configuration.GetSection("Browser").Bind(options);
                options.ProfilePath = Folder(options.ProfilePath, "browser");
            });
            services.Configure<VpnOptions>(options =>
            {
                configuration.GetSection("Vpn").Bind(options);
                options.WorkPath = Folder(options.WorkPath, "vpn");
            });

            // Metadata mirrors.
            var providers = (configuration.GetSection("Providers").Get<ProviderOptions>() ?? new ProviderOptions()).Validated();
            services.AddSingleton(new MediaProbeClient { ExecutablePath = Executables.Resolve(configuration["Media:FfprobePath"], "ffprobe") });
            services.AddSingleton(new MediaTranscoder { ExecutablePath = Executables.Resolve(configuration["Media:FfmpegPath"], "ffmpeg") });
            services.AddSingleton(new JxlEncoder { ExecutablePath = Executables.Resolve(configuration["Media:CjxlPath"], "cjxl"), DecoderPath = Executables.Resolve(configuration["Media:DjxlPath"], "djxl") });
            services.AddSingleton(new AudioFingerprinter { ExecutablePath = Executables.Resolve(configuration["Media:FpcalcPath"], "fpcalc") });
            services.AddSingleton(new CodexConnection(new CodexCli { ExecutablePath = Executables.Resolve(configuration["Ai:CodexPath"], "codex"), HomePath = Folder(configuration["Ai:CodexHome"], "codex") }));
            services.AddSingleton(new ArchiveTools
            {
                Par2Path = Executables.Resolve(configuration["Usenet:Par2Path"], "par2"),
                SevenZipPath = Executables.Resolve(configuration["Usenet:SevenZipPath"], "7zz", "7z")
            });
            services.AddSingleton(new DjvuTools
            {
                DdjvuPath = Executables.Resolve(configuration["Reading:DdjvuPath"], "ddjvu"),
                DjvusedPath = Executables.Resolve(configuration["Reading:DjvusedPath"], "djvused")
            });

            // Backups reach the same database.
            var target = new NpgsqlConnectionStringBuilder(connectionString);
            services.Configure<BackupOptions>(options =>
            {
                configuration.GetSection("Backup").Bind(options);
                options.Path = Folder(options.Path, "backups");
                options.KeyDirectory = keyDirectory;
                var baseData = configuration["BASE_DATA"] is { Length: > 0 } own ? own : Path.Combine(DataFolder(configuration), Jularr.Shared.BaseHostIdentity.DataFolder);
                options.BaseKeyFile = Path.Combine(baseData, Base.Accounts.SecretBox.KeyFileName);
            });
            services.AddSingleton(new PostgresBackupTools
            {
                PgDumpPath = Executables.Resolve(configuration["Backup:PgDumpPath"], "pg_dump"),
                PgRestorePath = Executables.Resolve(configuration["Backup:PgRestorePath"], "pg_restore"),
                Connection = new PostgresConnection(target.Host ?? "localhost", target.Port, target.Database ?? "", target.Username ?? "", target.Password)
            });
            return RegisterServices(services, [typeof(Service).Assembly], providers);
        }

        public const string DataProtectionApplicationName = "Jularr";

        /// <summary>
        /// The one data-protection setup both hosts call: the key ring in the key folder (DataPath/keys or DataProtection:KeyDirectory, protected by DPAPI on Windows) and the
        /// application name "Jularr", so a secret protected in one host is read in the other.
        /// </summary>
        public static IServiceCollection AddJularrDataProtection(this IServiceCollection services, IConfiguration configuration)
        {
            var protection = services.AddDataProtection().SetApplicationName(DataProtectionApplicationName).PersistKeysToFileSystem(new DirectoryInfo(KeyDirectory(configuration)));
            if (OperatingSystem.IsWindows())
            {
                protection.ProtectKeysWithDpapi();
            }

            return services;
        }

        // The host concerns: sign-in schemes and their cookie, authorization policies, data protection, antiforgery, error handling, rate limits and the
        // hosted services (database baseline with the migrations, monitors, startup checks). Only a host that serves the old pages and API calls this;
        // a host that only calls the backend's services (Jularr.Web, on base) takes <see cref="AddJularrBackendServices"/> alone.
        private static IServiceCollection AddJularrHostServices(IServiceCollection services, IConfiguration? configuration)
        {
            if (configuration is not null)
            {
                services.AddHostedService<SqlLaneMonitor>();
                services.AddHostedService(provider => provider.GetRequiredService<DatabaseBaseline>());
                services.AddHealthChecks().Add(new HealthCheckRegistration("database",
                provider => new DatabaseReadyCheck(provider.GetRequiredService<DatabaseBaseline>(), provider.GetRequiredService<IHostApplicationLifetime>()), HealthStatus.Unhealthy, null));
                services.AddJularrDataProtection(configuration);
            }

            services.AddHostedService<JxlStartupCheck>();
            services.AddHostedService(provider => provider.GetRequiredService<ResourceHistory>());
            services.AddHostedService(provider => provider.GetRequiredService<LocalTranslationDownloads>());
            services.AddHostedService(provider => provider.GetRequiredService<TrustedProxies>());
            services.AddAntiforgery();
            services.AddProblemDetails();
            services.AddExceptionHandler<ServiceExceptionHandler>();
            services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
            services.ConfigureHttpJsonOptions(options => options.SerializerOptions.RespectRequiredConstructorParameters = true);
            services.AddScoped<SessionCookieEvents>();
            services.AddSingleton<DeviceTokenFailures>();

            // Token requests never read cookies.
            services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, DeviceBearerHandler>(DeviceBearerScheme, null)
                .AddScheme<AuthenticationSchemeOptions, BaseSessionHandler>(BaseSessionScheme, null)
                // A device token first; with base as the sign-in then its session cookie (it wins over the old cookie); else the old cookie.
                .AddPolicyScheme(SessionScheme, null, options => options.ForwardDefaultSelector = http =>
                    http.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? DeviceBearerScheme
                    : http.RequestServices.GetService<HostSignIn>() is { IsBase: true } && http.RequestServices.GetService<SessionReader>() is not null && BaseSessionHandler.HasCookie(http.Request) ? BaseSessionScheme
                    : CookieAuthenticationDefaults.AuthenticationScheme);
            services.PostConfigure<Microsoft.AspNetCore.Authentication.AuthenticationOptions>(options =>
            {
                if (options.SchemeMap.ContainsKey(CookieAuthenticationDefaults.AuthenticationScheme))
                {
                    options.DefaultScheme = SessionScheme;
                }
            });
            if (configuration is null)
            {
                services.AddDataProtection().SetApplicationName(DataProtectionApplicationName);
            }

            // Razor consumes verified service grants.
            services.AddRouting();
            services.AddAuthorization(options =>
            {
                foreach (var (policyName, permission) in new[] { (AdminPolicyName, "admin.access"), (StorageReadPolicyName, "storage.read"), (RulesReadPolicyName, "rules.read"),
                    (MediaReadPolicyName, "media.read"), (RequestsReadPolicyName, "requests.read"), (WantedReadPolicyName, "wanted.read"), (AcquisitionManagePolicyName, "acquisition.manage"),
                    (LocalizationReadPolicyName, "localization.read"), (AccountsReadPolicyName, "accounts.read"), (ProvidersReadPolicyName, "providers.read"),
                    (InstanceSettingsReadPolicyName, "instance.settings.read"), (BackupReadPolicyName, "backup.read") })
                {
                    options.AddPolicy(policyName, policy => policy.RequireAuthenticatedUser().RequireAssertion(async authorization =>
                    {
                        if (authorization.Resource is not HttpContext http)
                        {
                            return false;
                        }

                        var authentication = await http.RequestServices.GetRequiredService<ReadAuthenticationV1>()
                            .ExecuteAsync<AuthenticationResultV1>(cancellationToken: http.RequestAborted);
                        return authentication.Permissions.Contains(permission, StringComparer.Ordinal);
                    }));
                }
            });

            // Validate trusted auth configuration.
            services.AddOptions<AuthenticationOptions>()
                .Validate(options => options.SessionLifetimeHours is >= 1 and <= 720, "Session lifetime must be 1-720 hours.")
                .ValidateOnStart();

            // Harden session cookies. Lax, not Strict: an installed app opened from the home screen, a link from a mail or from Plex arrive as visits
            // from outside, and a Strict cookie would stay home on that first page, which then asks to sign in although the session is valid.
            // Writes stay protected: Lax never travels with another site's form posts, and every write also needs the antiforgery token.
            services.PostConfigure<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme, options =>
            {
                options.EventsType = typeof(SessionCookieEvents);
                options.SlidingExpiration = false;
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.Cookie.SameSite = SameSiteMode.Lax;
            });

            // Throttle public requests.
            services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.AddPolicy("public", http => RateLimitPartition.GetFixedWindowLimiter(
                    DeviceTokenFailures.Key(http.Connection.RemoteIpAddress),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 20,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
                options.AddPolicy(RemoteRateLimit, http => RateLimitPartition.GetFixedWindowLimiter(
                    DeviceTokenFailures.Key(http.Connection.RemoteIpAddress),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 3000,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
                // A TV page asks every few seconds until a phone confirms it; several may share one address.
                options.AddPolicy(CastRateLimit, http => RateLimitPartition.GetFixedWindowLimiter(
                    DeviceTokenFailures.Key(http.Connection.RemoteIpAddress),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 600,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
                options.AddPolicy(DevicePairingRateLimit, http => RateLimitPartition.GetFixedWindowLimiter(
                    DeviceTokenFailures.Key(http.Connection.RemoteIpAddress),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 60,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
                // Codes checked from one address, whichever accounts it uses.
                options.AddPolicy(DeviceApprovalRateLimit, http => RateLimitPartition.GetFixedWindowLimiter(
                    DeviceTokenFailures.Key(http.Connection.RemoteIpAddress),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
                options.AddPolicy("companion-claim", http => RateLimitPartition.GetFixedWindowLimiter(
                    DeviceTokenFailures.Key(http.Connection.RemoteIpAddress),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
                options.AddPolicy("companion-command", http => RateLimitPartition.GetFixedWindowLimiter(
                    DeviceTokenFailures.Key(http.Connection.RemoteIpAddress),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 30,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
                options.AddPolicy("companion-read", http => RateLimitPartition.GetFixedWindowLimiter(
                    DeviceTokenFailures.Key(http.Connection.RemoteIpAddress),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 120,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
                options.OnRejected = (context, token) => new ValueTask(
                    Results.Problem(statusCode: StatusCodes.Status429TooManyRequests, title: "rate_limit_exceeded",
                        extensions: new Dictionary<string, object?>
                        {
                            ["code"] = "rate_limit_exceeded",
                            ["resourceKey"] = ServiceErrorResources.GetKey("rate_limit_exceeded"),
                            ["traceId"] = context.HttpContext.TraceIdentifier
                        })
                        .ExecuteAsync(context.HttpContext));
            });

            return services;
        }

        /// <summary>Where Jularr keeps its persistent state: the setting DataPath, else "Jularr" in the user's local application data.</summary>
        public static string DataFolder(IConfiguration configuration) => configuration["DataPath"] is { Length: > 0 } dataPath ? dataPath
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jularr");

        private static string KeyDirectory(IConfiguration configuration)
        {
            var data = DataFolder(configuration);
            var keyDirectory = configuration["DataProtection:KeyDirectory"] is { Length: > 0 } configured ? configured : Path.Combine(data, "keys");
            if (!Path.IsPathFullyQualified(data) || !Path.IsPathFullyQualified(keyDirectory))
            {
                throw new InvalidOperationException("DataPath and DataProtection:KeyDirectory must be absolute persistent paths.");
            }

            return keyDirectory;
        }

        internal static IServiceCollection AddJularrServices(this IServiceCollection services, NpgsqlDataSource database, params Assembly[] assemblies)
        {
            // Tests own isolated data sources; both lanes share one.
            services.AddSingleton(new SqlDatabase(database));
            services.AddKeyedSingleton(SqlLane.Worker, new SqlDatabase(database, SqlLane.Worker));
            return AddJularrHostServices(RegisterServices(services, assemblies, new ProviderOptions()), null);
        }

        private static IServiceCollection RegisterServices(IServiceCollection services, Assembly[] assemblies, ProviderOptions providers)
        {
            // The Owner's ChatGPT sign-in that CodexTranslationProvider needs. The host registers its own with the configured paths; a bare container (tests) gets one with no
            // Codex installed, which is "not connected" everywhere.
            services.TryAddSingleton(_ => new CodexConnection(new CodexCli { ExecutablePath = null, HomePath = Path.Combine(Path.GetTempPath(), "jularr-codex-unconfigured") }));

            // Who signs browsers in: this host itself, unless the program registers base's sign-in after this call.
            services.TryAddSingleton<HostSignIn>();
            services.TryAddSingleton(provider => new OldSessionSignOut(provider.GetRequiredService<SqlDatabase>(),
                provider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>(), provider.GetRequiredService<TimeProvider>()));

            // Recent warnings and errors for the Owner's system page.
            services.TryAddSingleton<AcquisitionSearchSignal>();
            // Base's notifications of the same database; a bare container (tests) has no base data source and sends nothing.
            services.TryAddSingleton(provider => new Jularr.Backend.Service.System.Acquisition.V1.BaseNotices(provider.GetKeyedService<NpgsqlDataSource>(BaseDataSource)));
            services.TryAddSingleton<LiveChanges>();
            services.TryAddSingleton<RemoteSignals>();
            services.TryAddSingleton<ActiveSearches>();
            services.TryAddSingleton<Admin.Wanted.V1.WantedSearchRuns>();
            services.TryAddSingleton<Admin.Media.V1.MetadataSearchRuns>();
            services.TryAddSingleton<System.Media.V1.ArtistReadRuns>();
            services.TryAddSingleton<System.Media.V1.ReleaseSongRuns>();
            services.TryAddSingleton<Admin.Acquisition.V1.IndexerSearchOffers>();
            services.TryAddSingleton<WorkSignals>();
            services.TryAddSingleton<SearchRunCancellation>();
            services.TryAddSingleton<UserActivity>();
            services.TryAddSingleton<WorkerJobs>();
            services.TryAddSingleton<WorkerJobRunner>();
            services.TryAddSingleton<RecentLogs>();
            services.TryAddSingleton<ServiceTimings>();
            services.TryAddSingleton<ProviderObservations>();
            services.TryAddSingleton(new NewznabGate(NewznabGate.DefaultSpacing));

            // Each provider's own request spacing, shared by every caller of the process.
            services.TryAddSingleton(new RequestPace<OpenLibraryClient>(OpenLibraryClient.DefaultSpacing));
            services.TryAddSingleton(new RequestPace<AniListClient>(AniListClient.DefaultSpacing));
            services.TryAddSingleton(new RequestPace<MusicBrainzClient>(MusicBrainzClient.DefaultSpacing));
            services.TryAddSingleton(new RequestPace<DnbClient>(DnbClient.DefaultSpacing));
            services.TryAddSingleton(new RequestPace<AppleBooksClient>(AppleBooksClient.DefaultSpacing));
            services.TryAddSingleton(new RequestPace<IgdbClient>(IgdbClient.DefaultSpacing));
            services.TryAddSingleton(new NarouPace(NarouClient.RequestInterval));
            services.TryAddSingleton<HealthChecks>();
            services.TryAddSingleton<ResourceHistory>();
            services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, RecentLogs>(provider => provider.GetRequiredService<RecentLogs>()));

            // Discover concrete services.
            var serviceTypes = assemblies.Distinct().SelectMany(assembly => assembly.GetTypes())
                .Where(type => type.IsVisible && !type.IsAbstract && !type.ContainsGenericParameters && typeof(Service).IsAssignableFrom(type))
                .Distinct().ToArray();

            // Register shared infrastructure.
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton<MediaProbeClient>();
            services.TryAddSingleton<WakeOnLanClient>();
            services.TryAddSingleton<SmbShares>();
            services.TryAddSingleton<StorageStreamServer>();
            services.TryAddSingleton<StorageAccess>();
            services.TryAddSingleton<DownloadStorage>();
            services.TryAddSingleton<MediaTranscoder>();
            services.TryAddSingleton<JxlEncoder>();
            services.TryAddSingleton<TranscodeBenchmarkClient>();
            services.TryAddSingleton<TranscodeHardware>();
            services.TryAddSingleton<AudioFingerprinter>();
            services.TryAddSingleton<PlaybackTranscodes>();
            services.TryAddSingleton<PlaybackCastTokens>();
            services.TryAddSingleton<SubtitleExtractions>();
            services.TryAddSingleton<SubtitlePreparations>();
            services.TryAddTransient<PlaybackSubtitles>();
            services.TryAddTransient<PlaybackFonts>();
            services.TryAddSingleton<SubtitleTranslations>();
            services.TryAddTransient<WantedAcquisition>();
            services.TryAddTransient<FeedSync>();
            services.TryAddTransient<MetadataCatalog>();
            services.TryAddSingleton<ExternalFeedCache>();
            services.TryAddTransient<MediaImportPlanner>();
            services.TryAddTransient<Jularr.Backend.Service.Admin.Media.V1.MediaImportProcessor>();
            services.TryAddTransient<WorkMetadata>();
            services.TryAddTransient<TvdbMetadata>();
            services.TryAddSingleton<TvdbConnectionState>();
            services.TryAddSingleton<PlexLibraries>();
            services.TryAddTransient<PlexServer>();
            services.TryAddTransient<MediaServers>();
            services.TryAddTransient<LibraryReplacements>();
            services.TryAddTransient<BookMetadata>();
            services.TryAddTransient<GameRomIdentification>();
            services.TryAddTransient<MusicTagIdentification>();
            services.TryAddTransient<BookWorkMatching>();
            services.TryAddTransient<AudiobookIdentification>();
            services.TryAddTransient<AniListMetadata>();
            services.TryAddTransient<NarouMetadata>();
            services.TryAddTransient<AniListMatcher>();
            services.TryAddTransient<AniListAccounts>();
            services.TryAddTransient<MusicMetadata>();
            services.TryAddTransient<GameMetadata>();
            services.TryAddTransient<GameMatcher>();
            services.TryAddTransient<DirectSources>();
            services.TryAddTransient<NyaaSources>();
            services.TryAddTransient<SubtitleProviders>();
            services.TryAddTransient<Jularr.Backend.Service.Admin.Acquisition.V1.AcquisitionConnectionProbe>();
            services.TryAddTransient<HealthProbes>();
            services.TryAddTransient<SubtitleFiles>();
            services.TryAddTransient<SubtitleHandSearch>();
            services.TryAddSingleton<SubtitleSearchBudget>();
            services.TryAddTransient<DownloadImport>();
            services.TryAddSingleton<UsenetDownloader>();
            services.TryAddSingleton<DownloadSpeeds>();
            services.TryAddSingleton<DirectDownloadCleanup>();
            services.TryAddSingleton<ArchiveTools>();
            services.TryAddSingleton<DjvuTools>();
            services.TryAddSingleton<PostgresBackupTools>();
            services.TryAddTransient<UsenetJob>();
            services.TryAddTransient<TorrentJob>();
            services.TryAddSingleton<ISourceGateResolver, NoSourceGateResolver>();
            services.TryAddSingleton(provider => new BrowserPackages(provider.GetRequiredService<IOptions<BrowserOptions>>().Value));
            services.AddSingleton<SourceBrowser>(provider => new SourceBrowser(provider.GetRequiredService<IOptions<BrowserOptions>>().Value,
                provider.GetRequiredService<BrowserPackages>(),
                route: new BrowserRoutes(provider.GetRequiredKeyedService<SqlDatabase>(SqlLane.Worker), provider.GetRequiredService<NetworkRoutes>(), always: false)));
            // The browser of the sources that chose VPN: its own process and profile, and every connection through a tunnel.
            services.AddKeyedSingleton(BrowserRoutes.VpnBrowserKey, (provider, _) => new SourceBrowser(provider.GetRequiredService<IOptions<BrowserOptions>>().Value,
                provider.GetRequiredService<BrowserPackages>(), route: new BrowserRoutes(provider.GetRequiredKeyedService<SqlDatabase>(SqlLane.Worker),
                    provider.GetRequiredService<NetworkRoutes>(), always: true), profileFolder: "vpn"));
            services.AddSingleton<ISourceBrowser>(provider => provider.GetRequiredService<SourceBrowser>());
            services.AddSingleton<IBrowserInteraction>(provider => provider.GetRequiredService<SourceBrowser>());
            services.TryAddSingleton(provider => new BrowserAssistance(provider.GetRequiredService<IBrowserInteraction>(), provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredKeyedService<SourceBrowser>(BrowserRoutes.VpnBrowserKey)));
            services.TryAddSingleton<SourceGateRelease>();
            services.TryAddSingleton<VpnTunnels>();
            services.TryAddSingleton<NetworkRoutes>();
            services.TryAddSingleton<RoutedClients>();
            services.TryAddSingleton<ProviderRoutes>();
            services.TryAddSingleton(provider => new DirectRouteWatch(provider.GetRequiredService<NetworkRoutes>(), provider.GetRequiredKeyedService<SqlDatabase>(SqlLane.Worker)));
            services.TryAddSingleton(provider => new VpnRouteCaches(provider.GetRequiredService<ProviderRoutes>(), provider.GetRequiredService<NetworkRoutes>(), provider.GetRequiredService<SourceBrowser>(),
                provider.GetRequiredKeyedService<SourceBrowser>(BrowserRoutes.VpnBrowserKey), provider.GetRequiredService<ILogger<VpnRouteCaches>>()));
            services.TryAddSingleton<QbittorrentExitChecks>();
            services.TryAddTransient<ReadingContent>();
            services.TryAddTransient<ReadingDerivation>();
            services.TryAddSingleton<ReadingActivity>();
            services.TryAddSingleton<ReadingFiles>();
            services.TryAddSingleton<TranslationFiles>();
            services.TryAddSingleton<TranslationLanes>();
            services.TryAddSingleton<BookTranslationProgress>();
            services.TryAddSingleton<LocalTranslationMachines>();
            // Every server translation provider registers here; model ids name it as "<Key>:<model>".
            services.AddSingleton<ITranslationProvider, OllamaTranslationProvider>();
            services.AddSingleton<ITranslationProvider, CodexTranslationProvider>();
            services.TryAddSingleton<TranslationProviders>();
            services.TryAddSingleton<LocalTranslationDownloads>();
            // Ollama's own limits bound each question and translation; a model download may take hours, as long as progress keeps coming.
            AddClient<OllamaLocalModels>(services, ExternalCallLimits.Download(600, TimeSpan.FromHours(12)), null, handler: () => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false });
            services.TryAddSingleton<SpeechFiles>();
            AddClient<Jularr.Integrations.Logic.Speech.SpeechCatalogClient>(services, ExternalCallLimits.Answer(25), null, agent: true,
                handler: () => new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 3, UseCookies = false });
            AddClient<Jularr.Integrations.Logic.Speech.SpeechModelClient>(services, ExternalCallLimits.Download(300, TimeSpan.FromMinutes(5)), null, agent: true,
                handler: () => new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 3, UseCookies = false });
            services.TryAddSingleton<IPageRecognizer, OcrFiles>();
            services.AddMemoryCache(options => options.SizeLimit = 20_000);
            services.TryAddSingleton<UiLocalizationCache>();
            services.AddSingleton(new ServiceCatalog(serviceTypes));
            services.AddHttpContextAccessor();
            services.AddScoped<IServiceGate, ServiceGate>();
            services.AddScoped(provider => new SessionAuthentication(provider.GetRequiredService<SqlDatabase>()));
            services.AddScoped(provider => new BaseSessionBridge(provider.GetService<SessionReader>(), provider.GetRequiredService<SessionAuthentication>(), provider.GetRequiredService<SqlDatabase>(),
                provider.GetRequiredService<IOptions<AuthenticationOptions>>().Value, provider.GetRequiredService<TimeProvider>()));
            services.AddSingleton(provider => new PersonChangeAccounts(provider.GetRequiredService<SqlDatabase>()));
            services.AddSingleton(provider => new JularrSetupState(provider.GetRequiredService<SqlDatabase>()));
            services.AddSingleton<TrustedProxies>();


            var covers = new CoverMirrors(new Dictionary<string, Uri>(providers.Images, StringComparer.OrdinalIgnoreCase));
            services.AddSingleton(covers);

            // Bound external communication; pasted source links reach public addresses only. Files and long lists keep coming for a long time,
            // as long as data keeps coming; answers arrive whole within their time.
            AddClient<PlexClient>(services, ExternalCallLimits.Answer(10), 1);
            AddClient<GutenbergClient>(services, ExternalCallLimits.Download(60, FileTotal), null, agent: true);
            AddClient<MozillaTranslationsClient>(services, ExternalCallLimits.Download(600, FileTotal), null, agent: true);
            AddClient<OcrModelClient>(services, ExternalCallLimits.Download(600, FileTotal), null, agent: true, baseAddress: providers.OcrModels,
                handler: () => new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 3, UseCookies = false });
            AddClient<OpdsClient>(services, ExternalCallLimits.Download(60, FileTotal), null, agent: true);
            services.TryAddSingleton<AnnasArchiveMirrors>();
            AddClient<AnnasArchiveClient>(services, ExternalCallLimits.Download(60, FileTotal), null, agent: true, publicOnly: true);
            AddClient<OpenLibraryClient>(services, ExternalCallLimits.Answer(15), 4, agent: true, baseAddress: providers.OpenLibrary, provider: "openlibrary");
            AddClient<HardcoverClient>(services, ExternalCallLimits.Answer(15), 4, agent: true, baseAddress: providers.Hardcover, provider: "hardcover");
            AddClient<AcoustIdClient>(services, ExternalCallLimits.Answer(15), 1, agent: true, baseAddress: providers.AcoustId, provider: "acoustid");
            services.TryAddSingleton(providers);
            AddClient<AniListClient>(services, ExternalCallLimits.Answer(15), 4, agent: true, baseAddress: providers.AniList, provider: "anilist");
            AddClient<AniBridgeClient>(services, ExternalCallLimits.Download(60, FileTotal), null, agent: true, baseAddress: providers.AnimeMappings,
                handler: () => new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 3, UseCookies = false });
            AddClient<MyDubListClient>(services, ExternalCallLimits.Download(60, FileTotal), null, agent: true, baseAddress: providers.AnimeDubs,
                handler: () => new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 3, UseCookies = false });
            AddClient<MusicBrainzClient>(services, ExternalCallLimits.Answer(20), 4, agent: true, baseAddress: providers.MusicBrainz, provider: "musicbrainz");
            AddClient<DnbClient>(services, ExternalCallLimits.Answer(30), 8, agent: true, baseAddress: DnbClient.Address);
            AddClient<AppleBooksClient>(services, ExternalCallLimits.Answer(30), 8, agent: true, baseAddress: AppleBooksClient.Address);
            // Artist pictures: Wikidata names the image, Wikimedia Commons its address, author and licence. Public addresses only, and on MusicBrainz's route.
            AddClient<WikimediaClient>(services, ExternalCallLimits.Answer(20), 2, agent: true, handler: () => CoverClient.CreateHandler(covers),
                publicOnly: true, routing: new ClientRouting(["musicbrainz"], PublicOnly: true));
            // Artist pictures with the Owner's key. It travels in a header; the default handler follows no redirect, so it reaches no other host.
            AddClient<FanartClient>(services, ExternalCallLimits.Answer(20), 2, agent: true, baseAddress: providers.Fanart, provider: "fanarttv");
            AddClient<IgdbClient>(services, ExternalCallLimits.Answer(20), 8, agent: true, provider: "igdb");
            AddClient<LibretroClient>(services, ExternalCallLimits.Answer(60), 16, agent: true, baseAddress: providers.Libretro);
            AddClient<SynologyClient>(services, ExternalCallLimits.Answer(30), 4, handler: SynologyClient.CreateHandler);
            AddClient<ServarrApiClient>(services, ExternalCallLimits.Download(60, ListTotal), 32);
            AddClient<PlexServerClient>(services, ExternalCallLimits.Download(20, ListTotal), 16);
            AddClient<MediaServerClient>(services, ExternalCallLimits.Download(30, ListTotal), 32);
            AddClient<NewznabClient>(services, ExternalCallLimits.Download(30, ListTotal), 16);
            AddClient<TmdbClient>(services, ExternalCallLimits.Answer(15), 4, baseAddress: providers.Tmdb, provider: "tmdb");
            AddClient<TvdbClient>(services, ExternalCallLimits.Answer(15), 4, baseAddress: providers.Tvdb, provider: "tvdb");
            AddClient<SabnzbdClient>(services, ExternalCallLimits.Answer(15), 16);
            AddClient<QbittorrentClient>(services, ExternalCallLimits.Answer(15), 16);
            AddClient<OpenSubtitlesClient>(services, ExternalCallLimits.Answer(30), 12, agent: true);
            AddClient<SubDlClient>(services, ExternalCallLimits.Answer(30), 12, agent: true);
            AddClient<NyaaClient>(services, ExternalCallLimits.Answer(30), 16, agent: true, publicOnly: true);
            AddClient<NarouClient>(services, ExternalCallLimits.Download(60, ListTotal), null, agent: true, publicOnly: true,
                // Scoped: this client is also the Narō acquisition source, which has its own switch. Any metadata call of Narō must run inside
                // ProviderRouteScope.Begin("syosetu") (NarouMetadata does), or it is not routed: a new entry point must open the scope.
                routing: new ClientRouting([NarouMetadata.Namespace], ScopedOnly: true, PublicOnly: true));

            // Covers come from the providers' image hosts only, over public addresses.
            AddClient<CoverClient>(services, ExternalCallLimits.Answer(30), null, agent: true, handler: () => CoverClient.CreateHandler(covers),
                routing: new ClientRouting([], FailsAsHttp: true, PublicOnly: true));
            services.TryAddTransient<CoverStore>();
            services.TryAddSingleton<CoverSweep>();
            services.TryAddSingleton<BesideCoverLooks>();


            // Bind each service runtime.
            services.AddScoped<SqlLaneChoice>();
            services.AddScoped(provider => new ServiceRuntime(SqlLanes.Database(provider), provider.GetRequiredService<IServiceGate>(), provider.GetRequiredService<ServiceTimings>(),
                provider.GetRequiredService<ILogger<ServiceRuntime>>()));
            foreach (var type in serviceTypes)
            {
                // Compile internal constructor activation.
                var create = Activators.GetOrAdd(type, static type =>
                {
                    var constructor = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Single();
                    var providerParameter = Expression.Parameter(typeof(IServiceProvider), "provider");
                    var dependencies = constructor.GetParameters().Select(parameter => Expression.Convert(
                        Expression.Call(typeof(ServiceProviderServiceExtensions), nameof(ServiceProviderServiceExtensions.GetRequiredService),
                            Type.EmptyTypes, providerParameter, Expression.Constant(parameter.ParameterType)), parameter.ParameterType));
                    return Expression.Lambda<Func<IServiceProvider, Service>>(Expression.New(constructor, dependencies), providerParameter).Compile();
                });

                // Bind the authorized runtime.
                services.AddScoped(type, provider =>
                {
                    var service = create(provider);
                    service.BindRuntime(provider.GetRequiredService<ServiceRuntime>());
                    return service;
                });
            }

            return services;
        }

        // Each service type's activation, compiled once per process (a host that registers the services again, as every test host does, reuses it).
        private static readonly global::System.Collections.Concurrent.ConcurrentDictionary<Type, Func<IServiceProvider, Service>> Activators = new();

        public static IEndpointRouteBuilder MapJularrServices(this IEndpointRouteBuilder endpoints)
        {
            var catalog = endpoints.ServiceProvider.GetRequiredService<ServiceCatalog>();
            using var scope = endpoints.ServiceProvider.CreateScope();
            var routes = new HashSet<(string Method, string Route)>();
            foreach (var type in catalog.ServiceTypes)
            {
                var definition = (IServiceDefinition)scope.ServiceProvider.GetRequiredService(type);
                definition.ValidateDefinition();
                var endpoint = type.GetCustomAttribute<ServiceEndpointAttribute>();
                if (endpoint is null)
                {
                    continue;
                }

                var method = CheckedMethod(type, endpoint, definition.OperationType);
                if (definition.ServiceArea == ServiceArea.System
                    || !endpoint.Route.StartsWith("/api/", StringComparison.Ordinal)
                    || !routes.Add((method, endpoint.Route.ToUpperInvariant())))
                {
                    throw new InvalidOperationException("Invalid or duplicate service endpoint declaration.");
                }

                var contract = type.BaseType;
                while (contract is not null && (!contract.IsGenericType || contract.GetGenericTypeDefinition() != typeof(Service<,>)))
                {
                    contract = contract.BaseType;
                }

                var arguments = contract?.GetGenericArguments() ?? throw new InvalidOperationException("An API service must use the shared service base.");
                var noData = arguments[1] == typeof(NoData);
                if (!typeof(BaseData).IsAssignableFrom(arguments[0])
                    || !noData && !typeof(BaseData).IsAssignableFrom(arguments[1])
                    || !typeof(BaseData).IsAssignableFrom(definition.DefaultResultType))
                {
                    throw new InvalidOperationException("API parameters, data and results must use BaseData contracts.");
                }

                if (method == "GET" && !noData)
                {
                    throw new InvalidOperationException("A read endpoint cannot require a request body.");
                }

                // Bind the shared HTTP adapter.
                var upload = !noData && FormDataBinder.HasFile(arguments[1]);
                var factory = typeof(ServiceApi).GetMethod(noData ? nameof(CreateParameterHandler) : upload ? nameof(CreateUploadHandler) : nameof(CreateBodyHandler),
                    BindingFlags.Static | BindingFlags.NonPublic)!;
                var handler = (Delegate)factory.MakeGenericMethod([type, .. arguments]).Invoke(null, null)!;
                // Files also answer HEAD, so clients can check them against their own cache.
                string[] methods = method == "GET" && typeof(IFileOutput).IsAssignableFrom(definition.DefaultResultType) ? ["GET", "HEAD"] : [method];
                var route = endpoints.MapMethods(endpoint.Route, methods, handler)
                    .WithName(type.FullName!)
                    .WithMetadata(endpoint)
                    .Produces(StatusCodes.Status200OK, definition.DefaultResultType)
                    .ProducesProblem(StatusCodes.Status400BadRequest)
                    .ProducesProblem(StatusCodes.Status401Unauthorized)
                    .ProducesProblem(StatusCodes.Status403Forbidden)
                    .ProducesProblem(StatusCodes.Status404NotFound);

                if (type.GetCustomAttribute<SentByItselfAttribute>() is { } sentByItself)
                {
                    route.WithMetadata(sentByItself);
                }

                if (type.GetCustomAttribute<CountsItsOwnUseAttribute>() is { } countsItself)
                {
                    route.WithMetadata(countsItself);
                }

                if (definition.ServiceArea == ServiceArea.Public)
                {
                    route.RequireRateLimiting(endpoint.RateLimit ?? "public").WithMetadata(new RequestSizeLimitAttribute(16 * 1024));
                }
                else if (endpoint.RateLimit is { } policy)
                {
                    route.RequireRateLimiting(policy);
                }

                // Uploads may be as large as their file field allows.
                if (upload)
                {
                    var limit = FormDataBinder.RequestLimit(arguments[1]);
                    route.WithMetadata(new RequestSizeLimitAttribute(limit), new RequestFormLimitsAttribute { MultipartBodyLengthLimit = limit });
                }
            }

            return endpoints;
        }

        // The method the operation asks for, which the declaration must name. Only a service marked for it executes on a GET.
        internal static string CheckedMethod(Type type, ServiceEndpointAttribute endpoint, ServiceOperationType operation)
        {
            var isMarked = type.IsDefined(typeof(ExecutesOnGetAttribute), false);
            var method = operation switch
            {
                ServiceOperationType.Read => "GET",
                ServiceOperationType.Execute when isMarked => "GET",
                ServiceOperationType.Create or ServiceOperationType.Execute => "POST",
                ServiceOperationType.Update => "PUT",
                ServiceOperationType.Delete => "DELETE",
                _ => throw new InvalidOperationException("Unknown service operation.")
            };
            return endpoint.Method == method && (!isMarked || operation == ServiceOperationType.Execute)
                ? method
                : throw new InvalidOperationException("Invalid or duplicate service endpoint declaration.");
        }

        // A whole file or long list may take this long, as long as data keeps coming.
        private static readonly TimeSpan FileTotal = TimeSpan.FromHours(6);
        private static readonly TimeSpan ListTotal = TimeSpan.FromMinutes(10);

        // No automatic redirects, cookies or request logs. The call limits own every timeout, and a SocketsHttpHandler connects within their Connect.
        // No call goes out while its service holds a SQL transaction open; a metadata provider's client also reports how its requests ended, for the health check.
        private static void AddClient<TClient>(IServiceCollection services, ExternalCallLimits limits, int? bufferMegabytes, bool agent = false, Func<HttpMessageHandler>? handler = null,
            Uri? baseAddress = null, string? provider = null, bool publicOnly = false, ClientRouting? routing = null) where TClient : class
        {
            // The same description builds the client over a VPN lease (RoutedClients).
            var profile = new ClientProfile(limits, bufferMegabytes, agent, baseAddress, provider, publicOnly, routing ?? (provider is null ? null : new ClientRouting([provider])));
            services.AddSingleton(new ClientProfile<TClient>(profile));
            var client = services.AddHttpClient<TClient>(profile.Configure)
                .ConfigurePrimaryHttpMessageHandler(() => profile.ConfigurePrimary(handler?.Invoke() ?? (publicOnly ? PublicNetwork.CreateHandler()
                    : new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }))).RemoveAllLoggers();
            foreach (var make in profile.Handlers()) client.AddHttpMessageHandler(make);
            if (profile.RouteHandler() is { } route) client.AddHttpMessageHandler(route);
        }

        // The one writer of a stored image for every host: entity tag and last change (a matching If-None-Match or If-Modified-Since answers 304), the cache time, and the headers that keep it a picture.
        public static IResult WriteCacheableFile(HttpContext http, ICacheableFileOutput stored)
        {
            // After its age a kept image is still shown at once and asked for again behind the page.
            http.Response.Headers.CacheControl = stored.IsVersioned ? "private,max-age=31536000,immutable"
                : stored.MaxAge is { } age ? "private,max-age=" + ((long)age.TotalSeconds).ToString(global::System.Globalization.CultureInfo.InvariantCulture) + ",stale-while-revalidate=2592000" : "private,no-cache";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            http.Response.Headers.Vary = "Accept";
            if (stored.ContentType.StartsWith("image/svg", StringComparison.OrdinalIgnoreCase))
            {
                http.Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'; style-src 'unsafe-inline'; img-src data:";
            }

            return Results.Stream(stored.Content, stored.ContentType, null, stored.LastModified, new Microsoft.Net.Http.Headers.EntityTagHeaderValue(stored.ETag), true);
        }

        private static Delegate CreateParameterHandler<TService, TParameters, TData>() where TService : Service<TParameters, TData> =>
            async ([AsParameters] TParameters parameters, [FromServices] TService service, HttpContext http,
                [FromServices] IAntiforgery antiforgery, CancellationToken cancellationToken) =>
            {
                // Only a service marked to execute on a GET goes without a token, like a read.
                if (service.OperationType != ServiceOperationType.Read && !typeof(TService).IsDefined(typeof(ExecutesOnGetAttribute), false) && !IsAppRequest(http))
                {
                    await antiforgery.ValidateRequestAsync(http);
                }

                var result = await service.ExecuteAsync(parameters, default!, cancellationToken);

                // A cast device plays from another origin.
                if (result is ICrossOriginOutput)
                {
                    http.Response.Headers["Access-Control-Allow-Origin"] = "*";
                    http.Response.Headers["Access-Control-Expose-Headers"] = "Content-Length, Content-Range, Accept-Ranges";
                }

                if (result is IWindowOutput { UntilMs: { } until })
                {
                    http.Response.Headers["Jularr-Subtitle-Until"] = until.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
                }

                // Authorized files stream after the service committed.
                if (result is ICacheableFileOutput stored)
                {
                    return WriteCacheableFile(http, stored);
                }

                if (result is ITaggedFileOutput tagged)
                {
                    http.Response.Headers.CacheControl = "private,no-cache";
                    http.Response.Headers.XContentTypeOptions = "nosniff";
                    return (IResult)Results.Stream(tagged.Content, tagged.ContentType, entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue(tagged.ETag), enableRangeProcessing: true);
                }

                if (result is IFileOutput file)
                {
                    http.Response.Headers.CacheControl = file is IImmutableFileOutput ? "private,max-age=31536000,immutable" : "private,no-store";
                    return (IResult)Results.Stream(file.Content, file.ContentType, enableRangeProcessing: true);
                }

                if (result is IDownloadOutput download)
                {
                    http.Response.Headers.CacheControl = "private,no-store";
                    return Results.File(download.Bytes, download.ContentType, download.FileName);
                }

                if (result is IBinaryOutput binary)
                {
                    http.Response.Headers.CacheControl = "private,max-age=3600";
                    http.Response.Headers.XContentTypeOptions = "nosniff";

                    // A vector picture shown on its own runs no script.
                    if (binary.ContentType.StartsWith("image/svg", StringComparison.OrdinalIgnoreCase))
                    {
                        http.Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'; style-src 'unsafe-inline'; img-src data:";
                    }

                    return Results.Bytes(binary.Bytes, binary.ContentType);
                }

                if (result is ITextOutput text)
                {
                    http.Response.Headers.CacheControl = "private,no-store";
                    return Results.Text(text.Text, text.ContentType);
                }

                if (service.OperationType == ServiceOperationType.Read)
                {
                    http.Response.Headers["RequestVerificationToken"] = antiforgery.GetAndStoreTokens(http).RequestToken;
                }

                await ApplyAuthenticationAsync(http, result, antiforgery);
                return (IResult)Results.Ok<object>(result);
            };

        private static Delegate CreateBodyHandler<TService, TParameters, TData>() where TService : Service<TParameters, TData> =>
            async ([AsParameters] TParameters parameters, [FromBody] TData data, [FromServices] TService service,
                HttpContext http, [FromServices] IAntiforgery antiforgery, CancellationToken cancellationToken) =>
            {
                if (!IsAppRequest(http))
                {
                    await antiforgery.ValidateRequestAsync(http);
                }

                var result = await service.ExecuteAsync(parameters, data, cancellationToken);
                await ApplyAuthenticationAsync(http, result, antiforgery);
                return Results.Ok<object>(result);
            };

        private static Delegate CreateUploadHandler<TService, TParameters, TData>() where TService : Service<TParameters, TData> =>
            async ([AsParameters] TParameters parameters, [FromServices] TService service, HttpContext http, [FromServices] IAntiforgery antiforgery, CancellationToken cancellationToken) =>
            {
                if (!IsAppRequest(http))
                {
                    await antiforgery.ValidateRequestAsync(http);
                }

                if (!http.Request.HasFormContentType)
                {
                    throw new BadHttpRequestException("A form with the file is required.");
                }

                await service.AuthorizeAsync(parameters, cancellationToken);

                var data = FormDataBinder.Bind<TData>(await http.Request.ReadFormAsync(cancellationToken));
                var result = await service.ExecuteAsync(parameters, data, cancellationToken);
                await ApplyAuthenticationAsync(http, result, antiforgery);
                return Results.Ok<object>(result);
            };

        // No cookies, no cross-site forgery.
        internal static bool IsAppRequest(HttpContext http) =>
            http.User.Identity?.AuthenticationType == DeviceBearerScheme || http.GetEndpoint()?.Metadata.GetMetadata<ServiceEndpointAttribute>()?.ForApps == true;

        // Razor shares committed auth effects.
        public static async Task ApplyAuthenticationAsync(HttpContext http, IServiceOutput result, IAntiforgery antiforgery)
        {
            // Never cached, with the values an antiforgery token sets itself: a page shown again after this would otherwise log a warning.
            http.Response.Headers.CacheControl = "no-cache, no-store";
            http.Response.Headers.Pragma = "no-cache";

            // Apps receive tokens, not cookies.
            if (IsAppRequest(http))
            {
                if (result is ISessionResult { Session: { } appSession })
                {
                    http.Response.Headers[DeviceTokenHeader] = DeviceBearerHandler.Token(appSession);
                }

                return;
            }

            // Clear only after committed logout.
            if (result is ISessionEndResult { EndsCurrentSession: true })
            {
                // with base as the sign-in this host's own session from before ends too; base's session ends with the sign-out in any case
                var isBase = http.RequestServices.GetService<HostSignIn>() is { IsBase: true };
                if (isBase)
                {
                    await http.RequestServices.GetRequiredService<OldSessionSignOut>().EndAsync(http, http.RequestAborted);
                }

                if (isBase || BaseSessionHandler.HasCookie(http.Request))
                {
                    await BaseSessionHandler.SignOutAsync(http, http.RequestAborted);
                }

                await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                http.User = new ClaimsPrincipal(new ClaimsIdentity());
                http.Response.Cookies.Delete(AuthenticationNonceCookieName, new CookieOptions { Path = "/", Secure = http.Request.IsHttps, HttpOnly = true, SameSite = SameSiteMode.Strict });
                http.Response.Headers["RequestVerificationToken"] = antiforgery.GetAndStoreTokens(http).RequestToken;
            }

            // Publish the committed session.
            if (result is ISessionResult { Session: { } session })
            {
                var principal = new ClaimsPrincipal(new ClaimsIdentity([
                    new Claim(ClaimTypes.NameIdentifier, session.AccountId.ToString(CultureInfo.InvariantCulture)),
                    new Claim(ServiceGate.SessionClaimType, session.PublicId.ToString("D")),
                    new Claim(ServiceGate.SessionRevisionClaimType, session.RotationRevision.ToString(CultureInfo.InvariantCulture)),
                    new Claim(ServiceGate.SessionTokenClaimType, session.Token)], CookieAuthenticationDefaults.AuthenticationScheme));
                await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
                    new AuthenticationProperties { ExpiresUtc = session.ExpiresAt, IsPersistent = true });
                http.User = principal;
                http.Response.Headers["RequestVerificationToken"] = antiforgery.GetAndStoreTokens(http).RequestToken;
                BrowserDevice.Issue(http);
            }

            if (result is IAuthenticationChallengeResult challenge)
            {
                http.Response.Cookies.Append(AuthenticationNonceCookieName, challenge.BrowserNonce, new CookieOptions
                {
                    HttpOnly = true,
                    Secure = http.Request.IsHttps,
                    SameSite = SameSiteMode.Strict,
                    Path = "/",
                    Expires = challenge.ExpiresAt
                });
            }
        }

        private sealed record ServiceCatalog(Type[] ServiceTypes);
    }
}
