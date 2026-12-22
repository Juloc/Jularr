using System.Net;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class LogsPageTests
{
    // one media event (a grab, level info) and one failed background job (level error) with its cause
    private const string Seed = """
        INSERT INTO "WorkerJobs" ("Key") VALUES ('scanLibrary');
        INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "WorkerJobKey", "ErrorKey", "ErrorDetail", "FinishedAt") VALUES (4, 4, 'scanLibrary', 'made_up_failure', 'IOException: made-up cause', now());
        INSERT INTO "ActivityEvents" ("ActivityEventTypeId", "WorkTitle") VALUES (1, 'A Made-Up Film');
        """;

    private static async Task<(WebApplication App, string Admin, string Member)> StartAsync(TestDatabase db)
    {
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        return (app, admin, member);
    }

    [Fact]
    public async Task AdminSeesBothMessagesWithTheirFiltersAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/maintenance/logs", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("A Made-Up Film", body);
        Assert.Contains("made_up_failure", body);
        // the second line names the source and the cause; an error without words has a general title, its key and the whole cause stand in the fold
        Assert.Contains("Aufgaben · IOException: made-up cause", body);
        Assert.Contains("<strong>Mit einem Fehler ohne Beschreibung gescheitert</strong>", body);
        Assert.DoesNotContain("<strong>made_up_failure", body);
        // level and source as dropdowns of the filter bar; Application with the Diagnostics module (on by default)
        Assert.Contains("name=\"level\"", body);
        Assert.Contains("name=\"source\"", body);
        Assert.Contains("value=\"application\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/maintenance/logs", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("A Made-Up Film", memberBody);

        // with the Diagnostics module off there is no Application choice
        await db.ExecAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'Diagnostics'");
        var (_, off) = await DownloadsPageTests.GetAsync(app, "/maintenance/logs", admin);
        Assert.Contains("made_up_failure", off);
        Assert.DoesNotContain("value=\"application\"", off);
        await app.StopAsync();
    }

    [Fact]
    public async Task KeysShowAsReadableWordsInBothLanguages()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        // a failed job with a known error key and a known job, next to the seeded grab
        await db.ExecAsync("""
            INSERT INTO "WorkerJobs" ("Key") VALUES ('health');
            INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "WorkerJobKey", "ErrorKey", "FinishedAt") VALUES (4, 4, 'health', 'health_degraded', now());
            INSERT INTO "ActivityEvents" ("ActivityEventTypeId", "WorkTitle") VALUES (1, 'A Made-Up Film');
            """);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        // the helper asks in German
        var (_, de) = await DownloadsPageTests.GetAsync(app, "/maintenance/logs", admin);
        Assert.Contains("Ein Dienst hat beim letzten Gesundheitscheck nicht geantwortet.", de);
        Assert.Contains("Aufgaben · Gesundheitsprüfung", de);
        Assert.Contains("Medien · Geholt", de);
        Assert.DoesNotContain("health_degraded", de);

        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/maintenance/logs");
        request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + admin);
        request.Headers.Add("Accept-Language", "en");
        var en = await (await client.SendAsync(request)).Content.ReadAsStringAsync();
        Assert.Contains("A service did not answer the last health check.", en);
        Assert.Contains("Health check", en);
        Assert.Contains("Grabbed", en);
        Assert.DoesNotContain("health_degraded", en);
        await app.StopAsync();
    }

    [Fact]
    public async Task OneLevelValueOfTheAddressNarrowsTheList()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, _) = await StartAsync(db);
        await using var owner = app;

        var (_, errors) = await DownloadsPageTests.GetAsync(app, "/maintenance/logs?level=error", admin);
        Assert.Contains("made_up_failure", errors);
        Assert.DoesNotContain("A Made-Up Film", errors);

        var (_, info) = await DownloadsPageTests.GetAsync(app, "/maintenance/logs?level=info", admin);
        Assert.Contains("A Made-Up Film", info);
        Assert.DoesNotContain("made_up_failure", info);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheSourceFilterAndTheSearchNarrowTheList()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, _) = await StartAsync(db);
        await using var owner = app;

        var (_, media) = await DownloadsPageTests.GetAsync(app, "/maintenance/logs?source=media", admin);
        Assert.Contains("A Made-Up Film", media);
        Assert.DoesNotContain("made_up_failure", media);

        var (_, jobs) = await DownloadsPageTests.GetAsync(app, "/maintenance/logs?source=jobs", admin);
        Assert.Contains("made_up_failure", jobs);
        Assert.DoesNotContain("A Made-Up Film", jobs);

        var (_, found) = await DownloadsPageTests.GetAsync(app, "/maintenance/logs?q=made-up+cause", admin);
        Assert.Contains("made_up_failure", found);
        Assert.DoesNotContain("A Made-Up Film", found);

        // the part that loads the next rows answers the same list for the same filters
        var (partStatus, part) = await DownloadsPageTests.GetAsync(app, "/maintenance/logs/more?source=media", admin);
        Assert.Equal(HttpStatusCode.OK, partStatus);
        Assert.Contains("A Made-Up Film", part);
        await app.StopAsync();
    }

    [Fact]
    public async Task TwoValuesListTheirUnionAndACrossDropsOnlyItsOwnFilter()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, _) = await StartAsync(db);
        await using var owner = app;

        var (_, both) = await DownloadsPageTests.GetAsync(app, "/maintenance/logs?level=error&level=info", admin);
        Assert.Contains("A Made-Up Film", both);
        Assert.Contains("made_up_failure", both);

        var (_, one) = await DownloadsPageTests.GetAsync(app, "/maintenance/logs?level=error&level=info&source=jobs", admin);
        Assert.Contains("made_up_failure", one);
        Assert.DoesNotContain("A Made-Up Film", one);
        Assert.Contains("href=\"/maintenance/logs?source=jobs\"", one);
        Assert.Contains("href=\"/maintenance/logs?level=error&amp;level=info\"", one);

        var (_, part) = await DownloadsPageTests.GetAsync(app, "/maintenance/logs/more?level=info&level=warning&source=media&source=jobs&page=1", admin);
        Assert.Contains("A Made-Up Film", part);
        Assert.DoesNotContain("made_up_failure", part);

        var (_, none) = await DownloadsPageTests.GetAsync(app, "/maintenance/logs?level=warning&level=nothing&source=media", admin);
        Assert.Contains("name=\"level\"", none);
        Assert.Contains("Keine Treffer", none);
        Assert.Contains("Filter zurücksetzen", none);
        await app.StopAsync();
    }
}
