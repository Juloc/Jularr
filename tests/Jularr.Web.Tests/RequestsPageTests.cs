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
}
