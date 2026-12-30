using System.Net;

namespace Jularr.Web.Tests;

// "Aus Weiter entfernen" of a started title: the progress stays, the card goes, and a refused call changes nothing.
public sealed class ContinueHideTests
{
    private const string Started = """INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "ProgressPositionTypeId", "PositionMs", "DurationMs") SELECT profile."Id", work."Id", 1, 600000, 3600000 FROM "Profiles" AS profile CROSS JOIN "Works" AS work;""";
    private const string Hidden = """SELECT count(*)::text FROM "MediaProgress" WHERE "ContinueHiddenAt" IS NOT NULL AND "PositionMs" = 600000""";

    [Fact]
    public async Task ATitleLeavesTheRowAndKeepsItsProgress()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await LibraryPageTests.StartAsync(db);
        await using var owner = app;
        await db.ExecAsync(Started);
        foreach (var path in new[] { "/library", "/library/filme?view=liste", "/discover" })
        {
            var (_, body) = await DownloadsPageTests.GetAsync(app, path, member);
            Assert.Contains("data-swap=\"continue\"", body);
            Assert.Contains("id=\"continue-hide\"", body);
            Assert.Contains("Aus „Weiter“ entfernen", System.Net.WebUtility.HtmlDecode(body));
        }

        var taken = await DownloadsPageTests.PostAsync(app, "/continue/hide", member, ("work", "801"), ("back", "/library/filme"));
        Assert.Equal(HttpStatusCode.SeeOther, taken.Status);
        Assert.Equal("/library/filme", taken.Location);
        Assert.Equal(["1"], await db.ColumnAsync(Hidden));
        var (_, films) = await DownloadsPageTests.GetAsync(app, "/library/filme", member);
        Assert.DoesNotContain("Weiterschauen", films);
        // the empty part stays, so that the answer of the last removal has something to put in place
        Assert.Contains("data-swap=\"continue\"", films);

        // never another host
        var foreign = await DownloadsPageTests.PostAsync(app, "/continue/hide", member, ("work", "802"), ("back", "//example.com/x"));
        Assert.Equal("/favorites", foreign.Location);
        await app.StopAsync();
    }

    [Fact]
    public async Task AWrongOrRefusedCallChangesNothing()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await LibraryPageTests.StartAsync(db);
        await using var owner = app;
        await db.ExecAsync(Started);

        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.PostAsync(app, "/continue/hide", member, ("work", "999999"))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await DownloadsPageTests.PostAsync(app, "/continue/hide", member, ("work", "abc"))).Status);
        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = FALSE WHERE "Key" = 'Library'""");
        Assert.Equal(HttpStatusCode.Forbidden, (await DownloadsPageTests.PostAsync(app, "/continue/hide", member, ("work", "801"))).Status);
        Assert.Equal(["0"], await db.ColumnAsync(Hidden));
        await app.StopAsync();
    }
}
