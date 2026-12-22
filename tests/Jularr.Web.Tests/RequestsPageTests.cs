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
        Assert.Equal([RequestListFilterType.Awaiting, RequestListFilterType.Active], RequestsPage.Filters(null));
        Assert.Equal([RequestListFilterType.Awaiting, RequestListFilterType.Active], RequestsPage.Filters("open"));
        Assert.Equal([RequestListFilterType.Available], RequestsPage.Filters("done"));
        Assert.Equal([RequestListFilterType.All], RequestsPage.Filters("all"));
        Assert.Equal([RequestListFilterType.Awaiting, RequestListFilterType.Active], RequestsPage.Filters("nonsense"));
    }
}
