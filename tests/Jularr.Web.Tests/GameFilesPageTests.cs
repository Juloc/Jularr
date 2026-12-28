using System.Net;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Web.Pages;

namespace Jularr.Web.Tests;

public sealed class GameFilesPageTests
{
    [Fact]
    public void PlayLeadsToTheGameOrTheFileOrNowhere()
    {
        Assert.Equal("/play/7", GameFilesPage.PlayHref(new GameLibraryFileV1(3, "a.sfc", 10, "SNES", "snes9x", false, 7, 1, "A")));
        Assert.Equal("/Game/Files/3", GameFilesPage.PlayHref(new GameLibraryFileV1(3, "a.sfc", 10, "SNES", "snes9x", false, null, null, null)));
        Assert.Null(GameFilesPage.PlayHref(new GameLibraryFileV1(3, "a.iso", 10, "PS2", null, true, null, null, null)));
    }

    [Fact]
    public async Task AMemberSeesTheEmptyListAndTheModuleCanBeOff()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'Emulation');""");
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/games/files", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Noch keine Spieldateien", body);
        Assert.Contains("Return.js", body);      // the way back from a game to this list (decision 1061 of base)
        Assert.DoesNotContain("<style", body);

        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = FALSE WHERE "Key" = 'Emulation';""");
        var (offStatus, offBody) = await DownloadsPageTests.GetAsync(app, "/games/files", member);
        Assert.Equal(HttpStatusCode.OK, offStatus);
        Assert.Contains("Spiele sind aus", offBody);
        await app.StopAsync();
    }
}
