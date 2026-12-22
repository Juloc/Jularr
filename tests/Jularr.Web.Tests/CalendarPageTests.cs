using System.Net;
using Base.Accounts;
using Base.Service;
using Jularr.Web.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

public sealed class CalendarPageTests
{
    [Fact]
    public void TheWeekStartsOnMondayAndADayChoosesItsWeek()
    {
        // 2026-12-23 is a Wednesday; its Monday is 2026-12-21 and the Sunday after is the 27th
        var today = new DateOnly(2026, 12, 23);
        Assert.Equal(new DateOnly(2026, 12, 21), CalendarPage.MondayOf(today));
        Assert.Equal(new DateOnly(2026, 12, 21), CalendarPage.MondayOf(new DateOnly(2026, 12, 27)));
        Assert.Equal(new DateOnly(2026, 12, 28), CalendarPage.MondayOf(new DateOnly(2026, 12, 28)));
        Assert.Equal((new DateOnly(2026, 12, 21), today, 0), CalendarPage.Choose(today, null, null));
        Assert.Equal((new DateOnly(2026, 12, 28), new DateOnly(2026, 12, 28), 1), CalendarPage.Choose(today, null, 1));
        Assert.Equal((new DateOnly(2026, 12, 28), new DateOnly(2026, 12, 30), 1), CalendarPage.Choose(today, "2026-12-30", null));
        // a day that is not a date falls back to today
        Assert.Equal((new DateOnly(2026, 12, 21), today, 0), CalendarPage.Choose(today, "nonsense", null));
    }

    [Fact]
    public async Task APersonWithAMappedAccountSeesTheWeekAndOneWithoutGetsNoAccount()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);

        // a plain member may open it (the page asks only for a session): the strip runs Monday to Sunday and keeps the chosen day in its links
        var (status, body) = await DownloadsPageTests.GetAsync(app, "/calendar?list=all&day=2026-12-23", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Kalender", body);
        Assert.Contains("day=2026-12-21", body);
        Assert.Contains("day=2026-12-27", body);
        Assert.DoesNotContain("day=2026-12-28", body);
        Assert.Contains("Diese Woche kommt nichts", body);
        Assert.DoesNotContain("<style", body);

        // a release links to its details, and a provider's cover comes through the cover proxy (the page may load only its own pictures)
        await db.ExecAsync("""
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleasedOn", "ImageUrl") VALUES (7001, 1, 'Example Film', '2026-12-23', 'https://images.example.com/film.jpg');
            INSERT INTO "WatchlistEntries" ("ProfileId", "WorkId") SELECT "Id", 7001 FROM "Profiles";
            """);
        var (_, filled) = await DownloadsPageTests.GetAsync(app, "/calendar?day=2026-12-23", member);
        Assert.Contains("Example Film", filled);
        Assert.Contains("href=\"/Details/7001\"", filled);
        Assert.Contains("src=\"/api/v1/covers/", filled);
        Assert.DoesNotContain("src=\"https://images.example.com", filled);

        // a person nobody maps to a Jularr account gets the no-account answer and no calendar
        var users = app.Services.GetRequiredService<UserStore>();
        var stranger = await users.CreateAsync("stranger", "", "made-up-secret", true, [], ["member"], false, noTotp: true);
        var token = await app.Services.GetRequiredService<SessionStore>().CreateAsync(stranger.Id, "192.0.2.7", "test");
        var (strangerStatus, strangerBody) = await DownloadsPageTests.GetAsync(app, "/calendar", token);
        Assert.NotEqual(HttpStatusCode.OK, strangerStatus);
        Assert.DoesNotContain("Diese Woche kommt nichts", strangerBody);
        await app.StopAsync();
    }
}
