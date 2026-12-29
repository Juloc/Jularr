using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Service;
using Jularr.Backend.Service.Core;
using Jularr.Frontend.OneProgram;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Jularr.Web.Tests;

/// <summary>
/// The whole program (Jularr.Frontend) as Program.cs starts it, on a throwaway database and without its workers: the real database update, the real
/// pipeline. <see cref="Install"/> keeps the database, the data folder and the accounts across starts, as an installation does.
/// </summary>
internal sealed class Install : IAsyncDisposable
{
    public const string OwnerPassword = "made-up-owner-password-1";
    public const string MemberPassword = "made-up-member-password-2";

    public required TestDatabase Db { get; init; }
    public string Data { get; } = Path.Combine(Path.GetTempPath(), "jularr-one-" + Guid.NewGuid().ToString("N"));
    public long Owner { get; private set; }
    public long Member { get; private set; }

    public static async Task<Install> CreateAsync() => new() { Db = await TestDatabase.CreateAsync() };

    /// <summary>An installation of the version before the new pages that is set up (base never ran on it): an owner and a member with a password and a profile.</summary>
    public static async Task<Install> ExistingAsync()
    {
        var install = await CreateAsync();
        await using (var old = await install.StartAsync(null, before: true)) { }
        install.Owner = await OldAccounts.AddAsync(install.Db, "olivia", "owner", true, OwnerPassword);
        install.Member = await OldAccounts.AddAsync(install.Db, "ulrich", "user", true, MemberPassword);
        await JularrSchema.ProfilesAsync(install.Db);
        await install.Db.ExecAsync("update \"InstanceSetupState\" set \"OwnerCreatedAt\" = now(), \"CompletedAt\" = now()");
        return install;
    }

    public static string Frontend()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Jularr.sln"))) root = root.Parent;
        return Path.Combine(root!.FullName, "src", "Jularr.Frontend");
    }

    /// <summary>A pg_dump stand-in that writes a dump's first bytes, or fails.</summary>
    public string Dump(bool succeeds)
    {
        Directory.CreateDirectory(Data);
        var script = Path.Combine(Data, succeeds ? "pg-dump.sh" : "pg-dump-fails.sh");
        File.WriteAllText(script, succeeds
            ? "#!/bin/sh\nfor a in \"$@\"; do case \"$a\" in --file=*) printf 'PGDMP' > \"${a#--file=}\";; esac; done\n"
            : "#!/bin/sh\necho 'pg_dump: error: simulated failure' >&2\nexit 1\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return script;
    }

    public string Backups => Path.Combine(Data, "backups");

    private sealed class ClientFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, n) => { ctx.Connection.RemoteIpAddress ??= IPAddress.Parse("192.0.2.7"); return n(ctx); });
            next(app);
        };
    }

    /// <summary>
    /// <paramref name="before"/> stands for the version before base was always there: only the old database update runs, and its own passwords sign in.
    /// </summary>
    public async Task<Running> StartAsync(string? newPages, bool dumpFails = false, IReadOnlyDictionary<string, string>? settings = null, ILoggerProvider? logs = null, bool before = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = "Jularr.Frontend", ContentRootPath = Frontend(), EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Configuration["JULARR_DB"] = new NpgsqlConnectionStringBuilder(Db.Connection) { Pooling = true }.ConnectionString;
        builder.Configuration["DataPath"] = Data;
        builder.Configuration["Storage:RequireMountPoint"] = "false";
        builder.Configuration["JULARR_NEW_PAGES"] = newPages;
        builder.Configuration["BASE_SECRET_KEY"] = Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray());
        builder.Configuration["BASE_SETUP_CODE"] = "TEST-CODE-0000";
        foreach (var tool in new[] { "Media:FfprobePath", "Media:FfmpegPath", "Media:FpcalcPath", "Media:CjxlPath", "Usenet:Par2Path", "Usenet:SevenZipPath", "Backup:PgRestorePath", "Browser:Path" })
        {
            builder.Configuration[tool] = "";
        }

        builder.Configuration["Backup:PgDumpPath"] = Dump(!dumpFails);
        foreach (var (key, value) in settings ?? new Dictionary<string, string>()) builder.Configuration[key] = value;

        JularrHost.AddServices(builder);
        foreach (var worker in builder.Services.Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType?.Namespace is "Jularr.Workers" or "Jularr.Frontend.Framework").ToList())
        {
            builder.Services.Remove(worker);
        }

        builder.Services.AddTransient<IStartupFilter, ClientFilter>();
        if (before) builder.Services.AddSingleton<HostSignIn>();
        if (logs is not null) builder.Logging.AddProvider(logs);
        var app = builder.Build();
        var failure = before ? await DatabaseUpgrade.RunAsync(app.Services, CancellationToken.None, null) : await JularrHost.PrepareDatabaseAsync(app, null, CancellationToken.None);
        if (failure is null)
        {
            JularrHost.UsePipeline(app);
            await app.StartAsync();
        }

        return new Running(app, failure);
    }

    /// <summary>The base person of an account.</summary>
    public async Task<Guid> PersonAsync(long account) => Guid.Parse((await Db.ColumnAsync($"select \"BaseUserId\"::text from \"AccountBaseUsers\" where \"AccountId\" = {account}")).Single());

    public async Task<string> ScalarAsync(string sql) => (await Db.ColumnAsync(sql)).Single();

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        if (Directory.Exists(Data)) Directory.Delete(Data, true);
    }
}

/// <summary>A started program (or the failure its start ended with).</summary>
internal sealed class Running(WebApplication app, DatabaseUpgradeFailure? failure) : IAsyncDisposable
{
    public WebApplication App => app;
    public DatabaseUpgradeFailure? Failure => failure;

    public Browser Browser() => new(app);

    /// <summary>A browser signed in at base with a password, as the sign-in page does it.</summary>
    public async Task<Browser> SignedInAsync(string name, string password)
    {
        var browser = Browser();
        using var response = await browser.PostBaseAsync("/sign-in", ("user", name), ("password", password));
        Assert.True(response.StatusCode == HttpStatusCode.SeeOther, $"sign-in of {name}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        Assert.NotNull(browser.BaseCookie);
        return browser;
    }

    public async ValueTask DisposeAsync()
    {
        if (failure is null) await app.StopAsync();
        await app.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
    }
}

/// <summary>Every line the program logs.</summary>
internal sealed class Logged : ILoggerProvider, ILogger
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _lines = new();
    public string All => string.Join("\n", _lines);
    public ILogger CreateLogger(string categoryName) => this;
    public void Dispose() { }
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        _lines.Enqueue(formatter(state, exception) + " " + exception);
}

/// <summary>A browser against the test server: it keeps cookies across requests and follows no redirect.</summary>
internal sealed class Browser(WebApplication app)
{
    public Dictionary<string, string> Cookies { get; } = new(StringComparer.Ordinal);
    private string? _token;

    public static string BaseCookieName => Base.Service.Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false);
    public const string OldCookieName = ".AspNetCore.Cookies";

    public string? BaseCookie => Cookies.GetValueOrDefault(BaseCookieName);
    public string? OldCookie => Cookies.GetValueOrDefault(OldCookieName);

    /// <summary>The same cookies in another browser window.</summary>
    public Browser Copy(WebApplication? other = null)
    {
        var copy = new Browser(other ?? app);
        foreach (var (key, value) in Cookies) copy.Cookies[key] = value;
        return copy;
    }

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? content = null, params (string Name, string Value)[] headers)
    {
        var client = app.GetTestServer().CreateClient();
        using var request = new HttpRequestMessage(method, path) { Content = content };
        if (Cookies.Count > 0) request.Headers.Add("Cookie", string.Join("; ", Cookies.Select(c => c.Key + "=" + c.Value)));
        foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
        var response = await client.SendAsync(request);
        if (response.Headers.TryGetValues("Set-Cookie", out var set))
        {
            foreach (var cookie in set)
            {
                var pair = cookie.Split(';')[0].Split('=', 2);
                if (pair[1].Length == 0 || cookie.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase)) Cookies.Remove(pair[0]);
                else Cookies[pair[0]] = pair[1];
            }
        }

        if (response.Headers.TryGetValues("RequestVerificationToken", out var tokens)) _token = tokens.Single();
        return response;
    }

    public async Task<(HttpStatusCode Status, string? Location, string Body)> GetAsync(string path, params (string Name, string Value)[] headers)
    {
        using var response = await SendAsync(HttpMethod.Get, path, null, [("Accept", "text/html"), .. headers]);
        return (response.StatusCode, Local(response.Headers.Location), await response.Content.ReadAsStringAsync());
    }

    // the cookie sign-in redirects with the whole address
    private static string? Local(Uri? location) => location is null ? null : location.IsAbsoluteUri ? location.PathAndQuery : location.OriginalString;

    /// <summary>A post to a page of base, from its own origin (the script header stands for the form token).</summary>
    public Task<HttpResponseMessage> PostBaseAsync(string path, params (string Name, string Value)[] fields) =>
        SendAsync(HttpMethod.Post, path, new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value))),
            ("Origin", "http://localhost"), (RequestChecks.Header, "1"));

    /// <summary>The press that confirms a step of a base page that cannot be taken back: the form token of the page and the field naming the step.</summary>
    public async Task<HttpResponseMessage> ConfirmBaseAsync(string path, string purpose)
    {
        var (_, _, body) = await GetAsync(path);
        var token = Regex.Match(body, "name=\"_token\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        Assert.True(token.Length > 0, "no form token on " + path + ": " + body);
        return await SendAsync(HttpMethod.Post, path, new FormUrlEncodedContent([new("_token", token), new(Base.Service.StepUpRule.ButtonField, purpose)]), ("Origin", "http://localhost"));
    }

    /// <summary>A call of the old API as its own pages make it: the antiforgery token a read hands out.</summary>
    public async Task<HttpResponseMessage> ApiAsync(HttpMethod method, string path, object? data = null)
    {
        if (method != HttpMethod.Get) (await SendAsync(HttpMethod.Get, "/api/v1/auth")).Dispose();
        var content = data is null ? null : new StringContent(JsonSerializer.Serialize(data, new JsonSerializerOptions(JsonSerializerDefaults.Web)), Encoding.UTF8, "application/json");
        return await SendAsync(method, path, content, _token is null ? [] : [("RequestVerificationToken", _token)]);
    }

    public async Task<bool> OldIsSignedInAsync()
    {
        using var response = await SendAsync(HttpMethod.Get, "/api/v1/auth");
        using var state = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return state.RootElement.GetProperty("accountId").ValueKind == JsonValueKind.Number;
    }

    public async Task<bool> BaseIsSignedInAsync() => (await GetAsync("/account")).Status == HttpStatusCode.OK;

    /// <summary>Submits a form of an old page: its hidden fields with the given ones.</summary>
    public async Task<HttpResponseMessage> SubmitOldFormAsync(string page, string action, params (string Name, string Value)[] fields)
    {
        var (status, _, body) = await GetAsync(page);
        Assert.Equal(HttpStatusCode.OK, status);
        var token = Regex.Match(body, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);
        return await SendAsync(HttpMethod.Post, action, new FormUrlEncodedContent(
            fields.Append(("__RequestVerificationToken", token)).Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2))));
    }

    /// <summary>A bearer token of a paired device of the account, as the pairing makes its row.</summary>
    public static async Task<string> DeviceAsync(TestDatabase db, long account)
    {
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var id = Guid.NewGuid();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
        await db.ExecAsync($"""
            insert into "AccountSessions" ("PublicId", "AccountId", "ActiveProfileId", "TokenHash", "CredentialRevision", "ExpiresAt", "DeviceName", "DevicePlatform")
            select '{id}', a."Id", (select p."ProfileId" from "AccountProfiles" p where p."AccountId" = a."Id" limit 1), decode('{hash}', 'hex'), a."CredentialRevision", now() + interval '1 day', 'TV', 'tv'
            from "Accounts" a where a."Id" = {account}
            """);
        var revision = (await db.ColumnAsync($"select \"RotationRevision\"::text from \"AccountSessions\" where \"PublicId\" = '{id}'")).Single();
        return $"{id}.{revision}.{secret}";
    }

    public static async Task<bool> DeviceWorksAsync(Running program, string token)
    {
        using var response = await program.Browser().SendAsync(HttpMethod.Get, "/api/v1/profiles", null, ("Authorization", "Bearer " + token));
        return response.StatusCode == HttpStatusCode.OK;
    }
}
