using System.Net;

namespace Jularr.Web.Tests;

public sealed class AiAdminPageTests
{
    [Fact]
    public async Task AdminSeesNoAiAppConnectedAndTheCodexUseAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/ai", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Wofür Jularr die KI nutzt", body);
        Assert.Contains("Übersetzung von Büchern", body);
        Assert.Contains("href=\"/Admin/Ai\"", body);
        Assert.Contains("Nicht verbunden", body);
        Assert.Contains("href=\"/settings/connections\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/ai", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Übersetzung von Büchern", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task AStoredModelThatIsNoTextDoesNotBreakThePage()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        await db.ExecAsync("""INSERT INTO base.instance_settings (key, value) VALUES ('ai.model', '5'::jsonb) ON CONFLICT (key) DO UPDATE SET value = EXCLUDED.value""");

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/ai", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Wofür Jularr die KI nutzt", body);
        await app.StopAsync();
    }
}
