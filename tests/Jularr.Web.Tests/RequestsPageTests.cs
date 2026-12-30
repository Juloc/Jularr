using System.Net;
using Base.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Web.Pages;

namespace Jularr.Web.Tests;

public sealed class RequestsPageTests
{
    [Fact]
    public async Task APersonWithoutAJularrAccountGetsTheNoAccountAnswer()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        // a base person that no old account maps to
        var person = await app.Services.GetRequiredService<UserStore>().CreateAsync("nobody", "", "made-up-secret", true, [], ["member"], false, noTotp: true);
        var token = await app.Services.GetRequiredService<SessionStore>().CreateAsync(person.Id, "192.0.2.7", "test");

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/requests", token);
        Assert.Equal(HttpStatusCode.Forbidden, status);
        // a plain request gets base's short refusal, never the list
        Assert.DoesNotContain("requests.tab", body);
        Assert.DoesNotContain("Offen", body);
        await app.StopAsync();
    }

    [Fact]
    public void TheListQueryMapsToTheFilters()
    {
        Assert.Equal([RequestListFilterType.Awaiting, RequestListFilterType.Active], RequestList.Filters(null));
        Assert.Equal([RequestListFilterType.Awaiting, RequestListFilterType.Active], RequestList.Filters("open"));
        Assert.Equal([RequestListFilterType.Available], RequestList.Filters("done"));
        Assert.Equal([RequestListFilterType.All], RequestList.Filters("all"));
        Assert.Equal([RequestListFilterType.Awaiting, RequestListFilterType.Active], RequestList.Filters("nonsense"));
    }

    [Fact]
    public async Task AMediumHasAnAddressOfItsOwnAndARowLeadsToTheTitle()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync("""
            UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'Requests');
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (801, 1, 'A Made-Up Film'), (802, 2, 'A Made-Up Series');
            INSERT INTO "WorkTitles" ("WorkId", "Title", "IsManual") SELECT "Id", "CanonicalTitle", TRUE FROM "Works";
            """);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        foreach (var work in new[] { 801, 802 }) await FavoritesPagesTests.PostAsync(app, TitleRequest.Door(work), member, ("back", "/requests"));

        var (status, all) = await DownloadsPageTests.GetAsync(app, "/requests?list=all", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("A Made-Up Film", all);
        Assert.Contains("A Made-Up Series", all);
        Assert.Contains("href=\"/title/801\"", all);
        Assert.Contains("Verfügbar", WebUtility.HtmlDecode(all));
        Assert.DoesNotContain(">Da<", all);
        var (_, films) = await DownloadsPageTests.GetAsync(app, "/requests/filme?list=all", member);
        Assert.Contains("A Made-Up Film", films);
        Assert.DoesNotContain("A Made-Up Series", films);
        // the list stays when the medium changes, and the medium when the list does
        Assert.Contains("href=\"/requests/serien?list=all\"", films);
        Assert.Contains("href=\"/requests/filme?list=done\"", films);
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/requests/nothing", member)).Status);
        await app.StopAsync();
    }

    [Fact]
    public async Task EveryOrderPagesEachOpenRequestOnceAndInItsPlace()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        // thirty open requests: every second one waits for approval, the others are being fetched
        await db.ExecAsync("""
            UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'Requests');
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") SELECT 900 + n, 1, 'Wanted ' || to_char(n, 'FM00') FROM generate_series(1, 30) AS n;
            INSERT INTO "WorkTitles" ("WorkId", "Title", "IsManual") SELECT "Id", "CanonicalTitle", TRUE FROM "Works";
            """);
        // written as they stand: a member may not ask for this many at once
        await db.ExecAsync("""
            INSERT INTO "AcquisitionRequests" ("WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId", "AcquisitionRequestStatusTypeId", "DecidedByAccountId", "DecidedAt", "CreatedAt")
            SELECT work."Id", own."ProfileId", own."AccountId", (SELECT min("Id") FROM "UiLocales"), 1 + work."Id" % 2, own."AccountId", now(), timestamptz '2026-01-01' + work."Id" * interval '1 hour'
            FROM "Works" AS work CROSS JOIN "AccountProfiles" AS own JOIN "Accounts" AS account ON account."Id" = own."AccountId" WHERE account."Username" = 'ulrich';
            """);

        async Task<string[]> Shown(string path)
        {
            var (status, body) = await DownloadsPageTests.GetAsync(app, path, member);
            Assert.True(status == HttpStatusCode.OK, path + ": " + status);
            return [.. System.Text.RegularExpressions.Regex.Matches(body, ">(Wanted [0-9]{2})<").Select(m => m.Groups[1].Value)];
        }
        var names = Enumerable.Range(1, 30).Select(n => "Wanted " + n.ToString("00", System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        foreach (var (sort, expected) in new[] { ("", names.Reverse().ToArray()), ("&sort=oldest", names), ("&sort=title", names) })
            Assert.Equal(expected, (string[])[.. await Shown("/requests?page=1" + sort), .. await Shown("/requests?page=2" + sort)]);
        // by state: what waits for approval (even numbers) first, the newest of each first
        string[] byState = [.. names.Where((_, i) => i % 2 == 1).Reverse(), .. names.Where((_, i) => i % 2 == 0).Reverse()];
        Assert.Equal(byState, (string[])[.. await Shown("/requests?sort=status"), .. await Shown("/requests?sort=status&page=2")]);

        Assert.Equal(15, (await Shown("/requests?list=awaiting")).Length);
        Assert.Equal(15, (await Shown("/requests?list=active&sort=title")).Length);
        Assert.Empty(await Shown("/requests?list=problems"));
        Assert.Empty(await Shown("/requests?list=history"));
        // unknown words are the page as it opens
        Assert.Equal(await Shown("/requests"), await Shown("/requests?list=nonsense&sort=nonsense"));
        var (_, first) = await DownloadsPageTests.GetAsync(app, "/requests?sort=title", member);
        Assert.Contains("data-part=\"/requests-rows?list=open&amp;sort=title&amp;page=2\"", first);
        await app.StopAsync();
    }
}
