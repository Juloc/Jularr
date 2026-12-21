using System.Net;

namespace Jularr.Web.Tests;

public sealed class PerformancePageTests
{
    private const string On = """UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Diagnostics';""";
    private const string Off = """UPDATE "InstanceModules" SET "IsEnabled" = FALSE WHERE "Key" = 'Diagnostics';""";

    [Fact]
    public async Task AdminSeesTheCardsWithoutOwnStyleAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(On);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/system/performance", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Prozessor", body);
        Assert.Contains("Erlaubtes Maximum", body);
        Assert.Contains("Langsame Seiten", body);
        // the tab row of Maintenance, this tab being the current one
        Assert.Contains("href=\"/admin/system/performance\"", body);
        Assert.Contains("href=\"/admin/system/backup\"", body);
        Assert.DoesNotContain("<style", body);
        Assert.DoesNotContain("style=\"", body);
        Assert.DoesNotContain("Leistung ist ausgeschaltet", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/system/performance", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Langsame Seiten", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task WithDiagnosticsOffThePageSaysSoAndLinksToTheFeatures()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Off);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/system/performance", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Leistung ist ausgeschaltet", body);
        Assert.Contains("href=\"/admin/settings/features\"", body);
        Assert.DoesNotContain("Langsame Seiten", body);
        await app.StopAsync();
    }

    [Theory]
    [InlineData("/Pages/Admin/Jobs/Jobs.cshtml", "performance.name.pages.admin.jobs.jobs.cshtml")]
    [InlineData("/Pages/Admin/Jobs/Jobs.cshtml:Save", "performance.name.pages.admin.jobs.jobs.cshtml.save")]
    public void ThePlainNameKeyIsTheServiceInLowerCaseWithDots(string service, string key) =>
        Assert.Equal(key, Jularr.Web.Pages.PerformancePage.NameKey(service));
}
