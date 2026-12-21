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
        // every account keeps exactly one hidden profile (decision of 2026-12-14); the user services need it, so the test accounts get theirs
        await db.ExecAsync("INSERT INTO \"UiLocales\" (\"Locale\", \"Name\") VALUES ('de', 'Deutsch') ON CONFLICT DO NOTHING");
        await db.ExecAsync("""
            DO $$ DECLARE a bigint; p bigint; BEGIN
              FOR a IN SELECT "Id" FROM "Accounts" WHERE "Id" NOT IN (SELECT "AccountId" FROM "AccountProfiles") LOOP
                INSERT INTO "Profiles" ("OwnerAccountId", "DisplayName", "UiLocaleId") SELECT a, 'p', "Id" FROM "UiLocales" ORDER BY "Id" LIMIT 1 RETURNING "Id" INTO p;
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (a, p);
              END LOOP; END $$
            """);

        // a plain member may open it (the page asks only for a session): the strip runs Monday to Sunday and keeps the chosen day in its links
        var (status, body) = await DownloadsPageTests.GetAsync(app, "/calendar?list=all&day=2026-12-23", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Kalender", body);
        Assert.Contains("day=2026-12-21", body);
        Assert.Contains("day=2026-12-27", body);
        Assert.DoesNotContain("day=2026-12-28", body);
        Assert.Contains("Diese Woche kommt nichts", body);
        Assert.DoesNotContain("<style", body);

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
