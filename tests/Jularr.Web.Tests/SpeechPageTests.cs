using System.Net;
using System.Security.Cryptography;
using System.Text;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

public sealed class SpeechPageTests
{
    private static readonly string Key = Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray());

    private sealed class ClientFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, n) => { ctx.Connection.RemoteIpAddress ??= IPAddress.Parse("192.0.2.7"); return n(ctx); });
            next(app);
        };
    }

    // a catalogue of two made-up voices whose packages are already in the speech folder (so switching on downloads nothing)
    private sealed class Voices : IDisposable
    {
        public string Folder { get; } = Directory.CreateTempSubdirectory("jularr-speech-").FullName;
        public string HashA { get; }
        public string HashB { get; }

        public Voices()
        {
            HashA = Package("voice-a");
            HashB = Package("voice-b");
            var json = $$"""
                {"models":[
                 {"id":"made-up-a","version":"v1","name":"Made-up voice A","language":"de-DE","voice":"0","license":"CC0-1.0","licenseUrl":"https://example.com/a","source":"https://example.com/a.tar.bz2","sizeBytes":{{"voice-a".Length}},"sha256":"{{HashA}}","sampleUrl":"https://k2-fsa.github.io/sherpa/onnx/tts/all/piper/mp3/a.mp3"},
                 {"id":"made-up-b","version":"v1","name":"Made-up voice B","language":"en-US","voice":"0","license":"CC0-1.0","licenseUrl":"https://example.com/b","source":"https://example.com/b.tar.bz2","sizeBytes":{{"voice-b".Length}},"sha256":"{{HashB}}"}
                ]}
                """;
            File.WriteAllText(Path.Combine(Folder, "catalog.json"), json);
        }

        private string Package(string content)
        {
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
            File.WriteAllText(Path.Combine(Folder, hash + ".tar.bz2"), content);
            return hash;
        }

        public void Dispose() => Directory.Delete(Folder, true);
    }

    private static async Task<WebApplication> StartAsync(TestDatabase db, Voices voices)
    {
        var app = JularrWebHost.Build([], b =>
        {
            b.Configuration["BASE_DB"] = db.Connection;
            b.Configuration["BASE_SECRET_KEY"] = Key;
            b.Configuration["BASE_SETUP_CODE"] = "TEST-CODE-0000";
            b.Configuration["Media:SpeechPath"] = voices.Folder;
            b.WebHost.UseTestServer();
            b.Services.AddTransient<IStartupFilter, ClientFilter>();
        });
        await JularrWebHost.StartAsync(app);
        return app;
    }

    private const string ModuleOn = """UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Reading';""";

    private static async Task<(HttpStatusCode Status, string Body, string? Location)> PostAsync(WebApplication app, string path, string session, bool token, params (string Name, string Value)[] fields)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + session);
        request.Headers.Add("Origin", "http://localhost");
        request.Headers.Host = "localhost";
        request.Headers.Add("Accept-Language", "de");
        if (token) request.Headers.Add(RequestChecks.Header, "1");
        request.Content = new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(), response.Headers.Location?.ToString());
    }

    private static async Task<string> StatesAsync(TestDatabase db) => string.Join(',', await db.ColumnAsync("""SELECT "Hash" || ':' || "IsEnabled"::text FROM "SpeechModels" ORDER BY "Hash" """));

    [Fact]
    public async Task AdminSeesTheVoicesWithTheirTabsAndAMemberIsRefusedOnThePageAndEveryPost()
    {
        using var voices = new Voices();
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(ModuleOn);
        await using var app = await StartAsync(db, voices);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/languages/speech", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Made-up voice A", body);
        Assert.Contains("Made-up voice B", body);
        Assert.Contains("Einschalten", body);
        Assert.Contains("Hörprobe", body);
        Assert.Contains("Liste aktualisieren", body);
        Assert.Contains(voices.HashA, body);
        Assert.Contains("href=\"/admin/languages/speech\"", body);
        Assert.DoesNotContain("<style", body);

        // the search and the language filter are in the address
        var (_, found) = await DownloadsPageTests.GetAsync(app, "/admin/languages/speech?q=voice+b", admin);
        Assert.Contains("Made-up voice B", found);
        Assert.DoesNotContain("Made-up voice A", found);
        var (_, german) = await DownloadsPageTests.GetAsync(app, "/admin/languages/speech?language=de-DE", admin);
        Assert.Contains("Made-up voice A", german);
        Assert.DoesNotContain("Made-up voice B", german);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/languages/speech", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-up voice A", memberBody);
        var (onStatus, _, _) = await PostAsync(app, "/admin/languages/speech/switch/" + voices.HashA, member, true, ("on", "1"), ("version", "0"));
        Assert.NotEqual(HttpStatusCode.SeeOther, onStatus);
        var (refreshStatus, _, _) = await PostAsync(app, "/admin/languages/speech/refresh", member, true);
        Assert.NotEqual(HttpStatusCode.SeeOther, refreshStatus);
        Assert.Equal("", await StatesAsync(db));
        await app.StopAsync();
    }

    [Fact]
    public async Task APostWithoutTheTokenChangesNothing()
    {
        using var voices = new Voices();
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(ModuleOn);
        await using var app = await StartAsync(db, voices);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, _, _) = await PostAsync(app, "/admin/languages/speech/switch/" + voices.HashA, admin, false, ("on", "1"), ("version", "0"));
        Assert.NotEqual(HttpStatusCode.SeeOther, status);
        Assert.Equal("", await StatesAsync(db));
        await app.StopAsync();
    }

    [Fact]
    public async Task SwitchingOneVoiceOnAndOffChangesOnlyThatVoiceAndAnUnknownIdIsRefused()
    {
        using var voices = new Voices();
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        // voice B is already on; voice A has no row yet
        await db.ExecAsync(ModuleOn + $"INSERT INTO \"SpeechModels\" (\"Hash\", \"IsEnabled\", \"Version\") VALUES ('{voices.HashB}', TRUE, 1);");
        await using var app = await StartAsync(db, voices);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var untouched = voices.HashB + ":true";

        var (_, before) = await DownloadsPageTests.GetAsync(app, "/admin/languages/speech", admin);
        Assert.Contains("Ausschalten", before);

        var (on, _, location) = await PostAsync(app, "/admin/languages/speech/switch/" + voices.HashA, admin, true, ("on", "1"), ("version", "0"));
        Assert.Equal(HttpStatusCode.SeeOther, on);
        Assert.StartsWith("/admin/languages/speech", location);
        Assert.Equal(string.Join(',', new[] { voices.HashA + ":true", untouched }.Order(StringComparer.Ordinal)), await StatesAsync(db));

        var (off, _, _) = await PostAsync(app, "/admin/languages/speech/switch/" + voices.HashA, admin, true, ("on", "0"), ("version", "1"));
        Assert.Equal(HttpStatusCode.SeeOther, off);
        Assert.Equal(string.Join(',', new[] { voices.HashA + ":false", untouched }.Order(StringComparer.Ordinal)), await StatesAsync(db));

        var unknown = new string('a', 64);
        var (refused, _, _) = await PostAsync(app, "/admin/languages/speech/switch/" + unknown, admin, true, ("on", "1"), ("version", "0"));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        var (malformed, _, _) = await PostAsync(app, "/admin/languages/speech/switch/not-a-hash", admin, true, ("on", "1"), ("version", "0"));
        Assert.NotEqual(HttpStatusCode.SeeOther, malformed);
        Assert.DoesNotContain(unknown, await StatesAsync(db));
        Assert.Equal(string.Join(',', new[] { voices.HashA + ":false", untouched }.Order(StringComparer.Ordinal)), await StatesAsync(db));
        await app.StopAsync();
    }

    [Fact]
    public async Task WithoutTheReadingModuleThePageLeadsToFeatures()
    {
        using var voices = new Voices();
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = FALSE WHERE "Key" = 'Reading';""");
        await using var app = await StartAsync(db, voices);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/languages/speech", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("href=\"/admin/settings/features\"", body);
        Assert.DoesNotContain("Made-up voice A", body);
        await PostAsync(app, "/admin/languages/speech/switch/" + voices.HashA, admin, true, ("on", "1"), ("version", "0"));
        Assert.Equal("", await StatesAsync(db));
        await app.StopAsync();
    }
}
