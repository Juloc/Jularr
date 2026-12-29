using System.Net;
using Jularr.Web.Pages;
using Microsoft.AspNetCore.Builder;

namespace Jularr.Web.Tests;

public sealed class PlaylistAddPageTests
{
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'Playback');
        """;

    private static async Task<(WebApplication App, string Admin, string Member)> StartAsync(TestDatabase db)
    {
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        return (app, admin, member);
    }

    [Fact]
    public async Task TheWindowListsOnlyThePersonsOwnPlaylistsAlsoNotTheSharedOnesOfOthers()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, _, member) = await StartAsync(db);
        await using var _app = app;
        // the member is the second account
        await db.ExecAsync("""
            INSERT INTO "MusicPlaylists" ("ProfileId", "Name", "IsShared")
            SELECT p."Id", CASE WHEN p."Id" = (SELECT max("Id") FROM "Profiles") THEN 'My Made-Up Mix' ELSE 'Their Made-Up Mix' END, TRUE FROM "Profiles" AS p;
            """);

        var (status, body) = await DownloadsPageTests.GetAsync(app, PlaylistAddPage.Path + "?song=1&back=/", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("My Made-Up Mix", body);
        Assert.DoesNotContain("Their Made-Up Mix", body);

        var (away, _) = await DownloadsPageTests.GetAsync(app, PlaylistAddPage.Path + "?song=1", "nobody");
        Assert.NotEqual(HttpStatusCode.OK, away);
    }
}
