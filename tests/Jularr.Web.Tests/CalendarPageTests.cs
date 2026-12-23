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
            (4, 7003, NULL, 1, 1, NULL, NULL), (5, 7003, 4, 2, 1, '2026-12-24', NULL);
        INSERT INTO "WatchlistEntries" ("ProfileId", "WorkId") SELECT "Id", unnest(ARRAY[7001, 7002]) FROM "Profiles";
        INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (1, 7003);
        INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 7003, 1);
        INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (1, 7003, 1, 5, 1);
        """;

    [Fact]
    public void AViewStartsAtItsFirstDayAndStepsByItself()
    {
        var day = new DateOnly(2026, 12, 27);
        Assert.Equal(new DateOnly(2026, 12, 21), CalendarStep.First(CalendarView.Week, day));
        Assert.Equal(day, CalendarStep.First(CalendarView.Day, day));
        Assert.Equal(new DateOnly(2026, 12, 1), CalendarStep.First(CalendarView.Month, day));
        Assert.Equal(day.AddDays(1), CalendarStep.Move(CalendarView.Day, day, 1));
        Assert.Equal(29, CalendarStep.Days(CalendarView.Month, new DateOnly(2028, 2, 1)));
        // a day is read with the rest of its week
        Assert.Equal(1, CalendarStep.Days(CalendarView.Day, day)); Assert.Equal(5, CalendarStep.Days(CalendarView.Day, new DateOnly(2026, 12, 23)));
    }

    [Fact]
    public void TheAddressKeepsTheViewTheFormTheDayAndTheListAndTheMediumIsItsPath()
    {
        var anime = LibraryKind.All.Single(k => k.Key == "anime");
        var query = new CalendarQuery(CalendarView.Month, new DateOnly(2026, 12, 1), null, true, true);
        Assert.Equal("/calendar?view=month&form=list&list=all&day=2026-12-01", query.Href);
        Assert.Equal("/calendar/anime?view=month&form=list&list=all&day=2026-12-01", (query with { Kind = anime }).Href);
        Assert.Equal("/calendar/anime?view=day&form=list&list=all&day=2026-12-24", (query with { Kind = anime }).DayHref(new DateOnly(2026, 12, 24)));
        Assert.Equal("/calendar-stretch?view=week&form=tiles&list=mine&kind=anime&side=before", new CalendarQuery(CalendarView.Week, null, anime, false, false).Part(before: true));
    }

    [Fact]
    public async Task DayWeekAndMonthShowThePersonsReleasesInEveryLookAndForm()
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

        // every look has every view in both forms, with the person's own titles only
        foreach (var look in "abc")
            foreach (var form in new[] { "tiles", "list" })
            {
                var week = await Page($"/calendar?view=week&form={form}&d_cal={look}");
                Assert.Equal(7, Regex.Count(week, "<section class=\"rb-day")); Assert.Contains("rb-day today\" id=\"d-2026-12-23\"", week);
                // the person of the test has told no zone, so a time is the installation's: UTC
                Assert.Contains("Example Film", week); Assert.Contains("Example Anime", week); Assert.Contains("S1 · F5", week); Assert.Contains("16:30", week); Assert.DoesNotContain("Not On The List", week);
                Assert.Contains("data-axis=\"x\"", week); Assert.Contains("21.–27. Dezember 2026", week);
                Assert.Contains("href=\"/calendar?view=day&amp;form=" + form + "&amp;list=mine&amp;day=2026-12-25\"", week);     // the head of a day leads to that day
                var month = await Page($"/calendar?view=month&form={form}&d_cal={look}");
                Assert.Equal(2, Regex.Count(month, "class=\"rb-cover\"")); Assert.Contains("Dezember 2026", month);
                var day = await Page($"/calendar?view=day&form={form}&d_cal={look}");
                Assert.Equal(5, Regex.Count(day, "rb-stretch rb-one")); Assert.Contains("Mittwoch, 23. Dezember 2026", day); Assert.Contains("class=\"wstrip\"", day); Assert.Contains("Example Film", day);
            }

        // what is not the person's own comes with "all", and with it the hearts; the medium is the place
        var all = await Page("/calendar?view=week&form=tiles&list=all&d_cal=c");
        Assert.Contains("Not On The List", all); Assert.Contains("media-heart", all); Assert.DoesNotContain("media-heart", await Page("/calendar?list=mine&view=week&form=tiles&d_cal=c"));
        var films = await Page("/calendar/filme?view=week");
        Assert.Contains("Example Film", films); Assert.DoesNotContain("Example Anime", films); Assert.Contains("Kalender · Filme", films);
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/calendar/nonsense", member)).Status);

        // the part beside it is the next week alone and names only the one behind it
        var next = await Page("/calendar-stretch?view=week&day=2026-12-21&side=after");
        Assert.Contains("data-key=\"2026-12-28\"", next); Assert.Contains("S1 · F6", next);
        Assert.Contains("side=after\"", next); Assert.DoesNotContain("data-before", next);
        // before a day come the days of its week the page left out, without the strip that is there already; then whole weeks with theirs
        var monday = await Page("/calendar-stretch?view=day&day=2026-12-23&side=before");
        Assert.Equal(2, Regex.Count(monday, "rb-stretch rb-one")); Assert.DoesNotContain("wstrip", monday); Assert.Contains("day=2026-12-21&amp;side=before", monday);
        var earlier = await Page("/calendar-stretch?view=day&day=2026-12-21&side=before");
        Assert.Equal(7, Regex.Count(earlier, "rb-stretch rb-one")); Assert.Contains("wstrip", earlier); Assert.DoesNotContain("ws-day on", earlier);
        // and the calendar ends two years away
        Assert.DoesNotContain("data-after", await Page("/calendar-stretch?view=week&day=2028-12-18&side=after"));

        // nonsense is today's week, and a day beyond the calendar is not found
        Assert.Contains("21.–27. Dezember 2026", await Page("/calendar?view=nonsense&day=nonsense&form=nonsense"));
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/calendar?day=2090-01-01", member)).Status);

        // a person nobody maps to a Jularr account gets the no-account answer and no calendar
        var stranger = await app.Services.GetRequiredService<UserStore>().CreateAsync("stranger", "", "made-up-secret", true, [], ["member"], false, noTotp: true);
        var token = await app.Services.GetRequiredService<SessionStore>().CreateAsync(stranger.Id, "192.0.2.7", "test");
        var (refused, body) = await DownloadsPageTests.GetAsync(app, "/calendar", token);
        Assert.NotEqual(HttpStatusCode.OK, refused);
        Assert.DoesNotContain("rb-day", body);
        await app.StopAsync();
    }
}
