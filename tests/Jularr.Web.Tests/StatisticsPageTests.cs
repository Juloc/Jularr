using System.Net;
using Base.Accounts;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Web.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

public sealed class StatisticsPageTests
{
    [Fact]
    public void ThePeriodAndTheHoursAreRead()
    {
        Assert.Equal(30, StatisticsPage.DaysOf(null));
        Assert.Equal(7, StatisticsPage.DaysOf(7));
        Assert.Equal(0, StatisticsPage.DaysOf(0));
        Assert.Equal(30, StatisticsPage.DaysOf(12));
        Assert.Equal((2, 5), StatisticsPage.HoursOf((2 * 60 + 5) * 60_000L + 59_000));
        Assert.Equal((0, 0), StatisticsPage.HoursOf(-1));
        Assert.Equal("statistics.completed.series", StatisticsPage.CompletedKey(MediaType.Series));
    }

    [Fact]
    public async Task AMemberSeesTheNumbersTheModuleCanBeOffAndAPersonWithoutAnAccountGetsNone()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'Statistics');""");
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);

        // a plain member may open it: the periods as tabs (the chosen one current), the numbers, and the empty list of a person who played nothing
        var (status, body) = await DownloadsPageTests.GetAsync(app, "/statistics?days=7", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("href=\"/statistics?days=365\"", body);
        Assert.Matches("aria-current=\"page\"[^>]*href=\"/statistics\\?days=7\"|href=\"/statistics\\?days=7\"[^>]*aria-current=\"page\"", body.ReplaceLineEndings(" "));
        Assert.Contains("Zeit im Player", body);
        Assert.Contains("0 Std. 0 Min.", body);
        Assert.Contains("Noch nichts gespielt", body);
        Assert.DoesNotContain("<style", body);

        // one medium: its own address, the period stays, an unknown one is not found, retro games only where they count
        var (filmsStatus, films) = await DownloadsPageTests.GetAsync(app, "/statistics/filme?days=7", member);
        Assert.Equal(HttpStatusCode.OK, filmsStatus);
        Assert.Contains("Statistik · Filme", WebUtility.HtmlDecode(films));
        Assert.Contains("href=\"/statistics/filme?days=365\"", films);
        Assert.Contains("href=\"/statistics/anime?days=7\"", films);
        Assert.DoesNotContain("Retro-Spiele", films);
        Assert.Contains("Retro-Spiele", (await DownloadsPageTests.GetAsync(app, "/statistics/spiele", member)).Body);
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/statistics/nothing", member)).Status);

        // with the module off the page says so instead of numbers
        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = FALSE WHERE "Key" = 'Statistics';""");
        var (offStatus, offBody) = await DownloadsPageTests.GetAsync(app, "/statistics", member);
        Assert.Equal(HttpStatusCode.OK, offStatus);
        Assert.Contains("Statistik ist aus", offBody);
        Assert.DoesNotContain("Zeit im Player", offBody);

        // a person nobody maps to a Jularr account gets the no-account answer
        var stranger = await app.Services.GetRequiredService<UserStore>().CreateAsync("stranger", "", "made-up-secret", true, [], ["member"], false, noTotp: true);
        var token = await app.Services.GetRequiredService<SessionStore>().CreateAsync(stranger.Id, "192.0.2.7", "test");
        var (strangerStatus, strangerBody) = await DownloadsPageTests.GetAsync(app, "/statistics", token);
        Assert.Equal(HttpStatusCode.Forbidden, strangerStatus);
        Assert.DoesNotContain("Zeit im Player", strangerBody);
        await app.StopAsync();
    }
}
