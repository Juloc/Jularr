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
    public void AViewStartsOnMondayTheFirstOrTheQuarterAndStepsByItself()
    {
        var day = new DateOnly(2026, 12, 27);
        Assert.Equal(new DateOnly(2026, 12, 21), CalendarStep.First(CalendarView.Week, day));
        Assert.Equal(new DateOnly(2026, 12, 28), CalendarStep.First(CalendarView.List, day.AddDays(1)));
        Assert.Equal(new DateOnly(2026, 12, 1), CalendarStep.First(CalendarView.Month, day));
        // the year's quarters are the seasons: 31 December is autumn, 1 January winter
        Assert.Equal(new DateOnly(2026, 10, 1), CalendarStep.First(CalendarView.Season, new DateOnly(2026, 12, 31)));
        Assert.Equal(new DateOnly(2027, 1, 1), CalendarStep.First(CalendarView.Season, new DateOnly(2027, 1, 1)));
        Assert.Equal(new DateOnly(2027, 1, 1), CalendarStep.Move(CalendarView.Season, new DateOnly(2026, 10, 1), 1));
        Assert.Equal(92, CalendarStep.Days(CalendarView.Season, new DateOnly(2026, 10, 1)));
        Assert.Equal(29, CalendarStep.Days(CalendarView.Month, new DateOnly(2028, 2, 1)));
    }

    [Fact]
    public void TheAddressKeepsTheViewTheDayTheMediaAndTheList()
    {
        var anime = LibraryKind.All.Single(k => k.Key == "anime");
        var query = new CalendarQuery(CalendarView.Month, new DateOnly(2026, 12, 1), [], true);
        Assert.Equal("/calendar?view=month&day=2026-12-01&list=all", query.Href);
        Assert.Equal("/calendar?view=month&day=2026-12-01&kind=anime&list=all", query.Flip(anime).Href);
        Assert.Equal(query.Href, query.Flip(anime).Flip(anime).Href);
        Assert.Equal("/calendar", new CalendarQuery(CalendarView.Week, null, [], false).Href);
        Assert.Equal("/calendar-stretch?view=list&side=before", new CalendarQuery(CalendarView.List, null, [], false).Part(before: true));
    }

    [Fact]
    public async Task TheFourViewsShowThePersonsReleasesAndTheirTimes()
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

        // the week: seven days, the film without a time in the all-day line, the episode in its hour of the person's zone, one place for every key
        var week = await Page("/calendar");
        Assert.Equal(7, Regex.Count(week, "<section class=\"rw-day"));
        Assert.Contains("21.–27. Dezember 2026", week);
        var at = Regex.Match(week, "<span class=\"rl-at\">(\\d\\d):30</span>");
        Assert.True(at.Success);
        Assert.Contains("rh-" + int.Parse(at.Groups[1].Value) + " on", week);
        Assert.Matches("class=\"rw-all\">(?:(?!</section>).)*Example Film", week);
        Assert.Contains("href=\"/title/7001\"", week);
        Assert.Contains("src=\"/api/v1/covers/", week);
        Assert.DoesNotContain("images.example.com/film.jpg\"", week);
        Assert.Contains("action=\"/title/7002/request\"", week);
        Assert.Contains("media-state soon", week); Assert.Contains("media-state gone", week);        // the episode comes, the film is out and not here
        Assert.Contains("rl-plate cat-1", week); Assert.Contains("rl-plate cat-3", week);            // a film and an anime, each in the colour of its medium
        Assert.Matches("popovertarget=\"(w-c-[0-9-]+)\".*<div class=\"rl-window\" id=\"\\1\" popover=\"auto\"", week);
        Assert.DoesNotContain("Not On The List", week);
        Assert.Contains("data-before=\"/calendar-stretch?day=2026-12-21&amp;side=before\"", week);
        Assert.Contains("Not On The List", await Page("/calendar?list=all"));
        // the media narrow it, several at once
        var films = await Page("/calendar?kind=filme");
        Assert.Contains("Example Film", films); Assert.DoesNotContain("Example Anime", films);
        Assert.Contains("Example Anime", await Page("/calendar?kind=filme,anime"));

        // the part beside it is the next week alone and names only the one behind it
        var next = await Page("/calendar-stretch?day=2026-12-21&side=after");
        Assert.Contains("data-key=\"2026-12-28\"", next); Assert.Contains("S1 · F6", next);
        Assert.Contains("data-after=\"/calendar-stretch?day=2026-12-28&amp;side=after\"", next); Assert.DoesNotContain("data-before", next);
        // and the calendar ends two years away
        Assert.DoesNotContain("data-after", await Page("/calendar-stretch?day=2028-12-11&side=after"));

        // the two other drafts of the week: trays with the library's cards, and a programme that runs down; each keeps itself in every address
        var shelf = await Page("/calendar?look=b");
        Assert.Equal(7, Regex.Count(shelf, "<section class=\"shelf-day")); Assert.Contains("class=\"shelf-time\"", shelf); Assert.Contains("data-axis=\"x\"", shelf);
        Assert.Contains("data-before=\"/calendar-stretch?look=b&amp;day=2026-12-21&amp;side=before\"", shelf);
        var program = await Page("/calendar?look=c");
        Assert.Equal(7, Regex.Count(program, "<section class=\"prog-day")); Assert.Equal(2, Regex.Count(program, "<section class=\"rl-tile")); Assert.Contains("data-axis=\"y\"", program);
        Assert.Contains("href=\"/calendar?look=c&amp;view=month\"", program);

        var month = await Page("/calendar?view=month");
        Assert.Contains("Dezember 2026", month); Assert.Equal(2, Regex.Count(month, "class=\"mg-chip cat-"));
        Assert.Equal(2, Regex.Count(await Page("/calendar?look=b&view=month"), "class=\"mg-cover\""));
        Assert.Contains("href=\"/calendar/day?view=month&amp;day=2026-12-23\" data-dialog", month);
        var day = await Page("/calendar/day?view=month&day=2026-12-23");
        Assert.Contains("Mittwoch, 23. Dezember", day); Assert.Contains("Example Film", day); Assert.DoesNotContain("Example Anime", day);

        var list = await Page("/calendar?view=list");
        Assert.Equal(2, Regex.Count(list, "class=\"srow\""));
        Assert.Contains("Example Film", list); Assert.Contains("Example Anime", list);

        // the season: a title once, under the weekday of its next episode; a film is not a series
        var season = await Page("/calendar?view=season");
        Assert.Contains("Herbst 2026", season); Assert.Contains("Freitag", season); Assert.Equal(1, Regex.Count(season, "id=\"t-7002\"")); Assert.DoesNotContain("Example Film", season);
        Assert.Contains("In dieser Saison läuft nichts", await Page("/calendar?view=season&day=2027-04-01"));

        // nonsense is today's week, and a day beyond the calendar is not found
        Assert.Contains("21.–27. Dezember 2026", await Page("/calendar?view=nonsense&day=nonsense&kind=nonsense"));
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/calendar?day=2090-01-01", member)).Status);

        // a person nobody maps to a Jularr account gets the no-account answer and no calendar
        var stranger = await app.Services.GetRequiredService<UserStore>().CreateAsync("stranger", "", "made-up-secret", true, [], ["member"], false, noTotp: true);
        var token = await app.Services.GetRequiredService<SessionStore>().CreateAsync(stranger.Id, "192.0.2.7", "test");
        var (refused, body) = await DownloadsPageTests.GetAsync(app, "/calendar", token);
        Assert.NotEqual(HttpStatusCode.OK, refused);
        Assert.DoesNotContain("rw-day", body);
        await app.StopAsync();
    }
}
