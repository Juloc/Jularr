using System.Net;
using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Service;
using Jularr.Web.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Jularr.Web.Tests;

public sealed class CalendarPageTests
{
    // Wednesday, 23 December 2026, noon UTC
    private sealed class Noon : TimeProvider { public override DateTimeOffset GetUtcNow() => new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero); }

    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'Calendar', 'Requests');
        INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleasedOn", "ImageUrl") VALUES
            (7001, 1, NULL, 'Example Film', '2026-12-23', 'https://images.example.com/film.jpg'), (7002, 2, 1, 'Example Anime', NULL, NULL), (7003, 2, NULL, 'Not On The List', NULL, NULL);
        INSERT INTO "WorkUnits" ("Id", "WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "ReleasedOn", "ReleasedAt") VALUES
            (1, 7002, NULL, 1, 1, NULL, NULL), (2, 7002, 1, 2, 5, '2026-12-25', '2026-12-25 16:30:00+00'), (3, 7002, 1, 2, 6, '2027-01-01', '2027-01-01 16:30:00+00'),
            (4, 7003, NULL, 1, 1, NULL, NULL), (5, 7003, 4, 2, 1, '2026-12-24', NULL), (6, 7002, 1, 2, 7, '2026-12-27', NULL), (7, 7002, 1, 2, 8, '2026-12-28', NULL);
        INSERT INTO "WatchlistEntries" ("ProfileId", "WorkId") SELECT "Id", unnest(ARRAY[7001, 7002]) FROM "Profiles";
        INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (1, 7003);
        INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 7003, 1);
        INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (1, 7003, 1, 5, 1);
        """;

    [Fact]
    public void AViewReadsItsDaysAndStepsByItself()
    {
        var day = new DateOnly(2026, 12, 27);
        Assert.Equal((new DateOnly(2026, 12, 21), 7), CalendarStep.Read(CalendarView.Week, day));
        Assert.Equal((day.AddDays(-3), 7), CalendarStep.Read(CalendarView.Day, day));
        Assert.Equal((new DateOnly(2028, 1, 31), 35), CalendarStep.Read(CalendarView.Month, new DateOnly(2028, 2, 10)));       // whole weeks, from the last day of January
        Assert.Equal((new DateOnly(2026, 6, 1), 35), CalendarStep.Read(CalendarView.Month, new DateOnly(2026, 6, 30)));
        Assert.Equal(day.AddDays(1), CalendarStep.Move(CalendarView.Day, day, 1));
        Assert.Equal(day.AddDays(-7), CalendarStep.Move(CalendarView.Week, day, -1));
        Assert.Equal(new DateOnly(2027, 1, 1), CalendarStep.Move(CalendarView.Month, day, 1));
    }

    [Fact]
    public void TheAddressKeepsTheViewTheDayAndTheListAndTheMediumIsItsPath()
    {
        var anime = LibraryKind.All.Single(k => k.Key == "anime");
        var query = new CalendarQuery(CalendarView.Month, new DateOnly(2026, 12, 1), null, true);
        Assert.Equal("/calendar?view=month&list=all&day=2026-12-01", query.Href);
        Assert.Equal("/calendar/anime?view=week&list=mine", new CalendarQuery(CalendarView.Week, null, anime, false).Href);
    }

    [Fact]
    public async Task DayWeekAndMonthShowThePersonsReleasesInTheirTimeZone()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db, b => b.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new Noon())));
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        await db.ExecAsync(Seed);
        async Task<string> Page(string path)
        {
            var (status, body) = await DownloadsPageTests.GetAsync(app, path, member);
            Assert.True(status == HttpStatusCode.OK, path + ": " + status);
            Assert.DoesNotContain("<style", body); Assert.DoesNotContain("style=\"", body);
            return body;
        }
        // the board without the phone's strip and day after it
        static string Board(string page) => page[..page.IndexOf("class=\"rk-phone", StringComparison.Ordinal)];

        // the week, with the person's own titles only; the person of the test has told no zone, so a time is the installation's: UTC
        var week = await Page("/calendar");
        var board = Board(week);
        Assert.Contains("21. bis 27. Dezember", week);
        Assert.Contains("Example Film", board); Assert.Contains("Example Anime", board); Assert.Contains("S1 · F5", board); Assert.DoesNotContain("Not On The List", week);
        Assert.Contains("<a class=\"rk-card\" href=\"/title/7002\">", board);
        // a date without a time stands in the row without one, before the hours; a time stands in its hour
        Assert.Matches("class=\"rk-oz rk-r2\">ohne Uhrzeit.*S1 · F7.*16:00</div>.*>16:30</b>", board);
        Assert.Contains("day=2026-12-16", week); Assert.Contains("day=2026-12-30", week);
        Assert.Contains("Nur meine", week); Assert.Contains("list=all", week);

        // the day with the three before and after it; more of them come from the part on both sides
        var day = await Page("/calendar?view=day");
        Assert.Contains("Heute, Mittwoch, 23. Dezember", day); Assert.Contains("Example Film", day); Assert.Equal(7, Regex.Count(day, "class=\"endless-item[ \"]"));
        Assert.Matches("class=\"endless-item opens\" data-key=\"2026-12-23\"", day);
        Assert.Contains("data-before=\"/calendar-days?list=mine&amp;day=2026-12-16\"", day);
        Assert.Contains("16:30", await Page("/calendar?view=day&day=2026-12-25"));
        var more = await Page("/calendar-days?list=mine&day=2026-12-30");
        Assert.Contains("data-key=\"2026-12-27\"", more); Assert.Contains("data-key=\"2027-01-02\"", more); Assert.Contains("day=2027-01-06", more);
        Assert.DoesNotContain("data-after", await Page("/calendar-days?day=2028-12-20"));

        // the month: each release on its own day, also two without a time on two days
        var month = await Page("/calendar?view=month");
        Assert.Contains("Dezember 2026", month); Assert.Contains("rk-mon", month);
        Assert.Equal(5, Regex.Count(month, "class=\"rk-tz\""));                                 // four of the month and the one of 1 January, which stands in the last week
        Assert.Contains("href=\"/calendar?view=day&amp;list=mine&amp;day=2026-12-28\"", month);
        // on a phone a press on a day goes to it in the list below the month's keys
        Assert.Contains("href=\"#day-2026-12-28\"", month); Assert.Contains("id=\"day-2026-12-28\"", month);

        // addresses of the calendar before this one still open
        foreach (var view in new[] { "day", "week", "month" }) Assert.Contains("class=\"rk", await Page($"/calendar?view={view}&form=list&d_cal=c"));
        Assert.Contains("Nichts in dieser Woche", await Page("/calendar?view=week&day=2026-11-02"));

        // everything, and one medium
        Assert.Contains("Not On The List", await Page("/calendar?view=week&list=all"));
        var films = await Page("/calendar/filme?view=week");
        Assert.Contains("Example Film", films); Assert.DoesNotContain("Example Anime", films); Assert.Contains("Kalender · Filme", films);
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/calendar/nonsense", member)).Status);

        // nonsense is today's week, and a day beyond the calendar is not found
        Assert.Contains("21. bis 27. Dezember", await Page("/calendar?view=nonsense&day=nonsense"));
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/calendar?day=2090-01-01", member)).Status);

        // the person's own zone moves a time over midnight to the next day, and today with it
        await db.ExecAsync("INSERT INTO base.user_settings (user_id, key, value) SELECT id, 'zone', '\"Pacific/Auckland\"'::jsonb FROM base.users");
        var there = await Page("/calendar?view=day&day=2026-12-26");
        Assert.Contains("05:30", there); Assert.Contains("Example Anime", there);
        Assert.Matches("data-key=\"2026-12-26\".*Example Anime", there); Assert.DoesNotMatch("Example Anime.*data-key=\"2026-12-26\"", there);
        Assert.Contains("Heute, Donnerstag, 24. Dezember", await Page("/calendar?view=day"));

        // a person nobody maps to a Jularr account gets the no-account answer and no calendar
        var stranger = await app.Services.GetRequiredService<UserStore>().CreateAsync("stranger", "", "made-up-secret", true, [], ["member"], false, noTotp: true);
        var token = await app.Services.GetRequiredService<SessionStore>().CreateAsync(stranger.Id, "192.0.2.7", "test");
        var (refused, body) = await DownloadsPageTests.GetAsync(app, "/calendar", token);
        Assert.NotEqual(HttpStatusCode.OK, refused);
        Assert.DoesNotContain("rk-card", body);
        await app.StopAsync();
    }

    [Fact]
    public async Task ASearchByTitleStaysThroughEveryViewAndSaysWhenItFindsNothing()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db, b => b.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new Noon())));
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        await db.ExecAsync(Seed);
        async Task<string> Page(string path)
        {
            var (status, body) = await DownloadsPageTests.GetAsync(app, path, member);
            Assert.True(status == HttpStatusCode.OK, path + ": " + status);
            return WebUtility.HtmlDecode(body);
        }

        foreach (var view in new[] { "week", "day", "month" })
        {
            var found = await Page("/calendar?view=" + view + "&q=anime");
            Assert.Contains("Example Anime", found);
            Assert.DoesNotContain("Example Film", found);
            Assert.DoesNotContain("Kein Titel gefunden", found);
            // the arrows and the other views keep the words
            Assert.True(Regex.Matches(found, "href=\"/calendar\\?view=[^\"]*&q=anime\"").Count >= 4, view);
            var none = await Page("/calendar?view=" + view + "&q=nowhere");
            Assert.Contains("Kein Titel gefunden", none);
            Assert.Contains("Suche löschen", none);
        }
        Assert.Contains("q=anime", await Page("/calendar-days?list=mine&q=anime"));
        await app.StopAsync();
    }
}
