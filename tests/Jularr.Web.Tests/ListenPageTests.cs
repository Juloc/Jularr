using System.Net;
using Jularr.Web.Pages;

namespace Jularr.Web.Tests;

public sealed class ListenPageTests
{
    [Fact]
    public async Task TheBigPlayerHasAnAddressOfItsOwnForWhoIsSignedIn()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        var app = await DownloadsPageTests.StartAsync(db);
        await using var _ = app;
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, ListenPage.Path, member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-listen-page", body);
        // the bar is on the page too: it holds the sound and fills the big player
        Assert.Contains("data-listen-root", body);

        var (away, _) = await DownloadsPageTests.GetAsync(app, ListenPage.Path, "nobody");
        Assert.NotEqual(HttpStatusCode.OK, away);
    }
}
