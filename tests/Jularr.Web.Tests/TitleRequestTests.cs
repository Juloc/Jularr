using System.Net;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Web.Pages;

namespace Jularr.Web.Tests;

public sealed class TitleRequestTests
{
    [Fact]
    public async Task APersonRequestsATitleTakesItBackAndTheRulesRefuseInWords()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        await db.ExecAsync("""
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (7101, 1, 'Example Film'), (7102, 1, 'Another Example Film'), (7103, 7, 'Example Game');
            """);
        Task<List<string>> Requests(long work) => db.ColumnAsync($"SELECT \"Id\" || ':' || \"AcquisitionRequestStatusTypeId\" FROM \"AcquisitionRequests\" WHERE \"WorkId\" = {work}");
        const string page = "/calendar?week=1#c-7101";

        var (status, _, location) = await DownloadsPageTests.PostAsync(app, TitleRequest.Door(7101), member, TitleRequest.Fields(page));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal(page, location);
        var made = Assert.Single(await Requests(7101)).Split(':');
        Assert.Equal("1", made[1]);

        // the undo of the hint posts no fields: the request and the page stand in its address
        (status, _, location) = await DownloadsPageTests.PostAsync(app, TitleRequest.Door(7101) + "?undo=" + made[0] + "&back=" + Uri.EscapeDataString(page), member);
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal(page, location);
        Assert.EndsWith(":9", Assert.Single(await Requests(7101)));

        // an address of another server is never followed
        (_, _, location) = await DownloadsPageTests.PostAsync(app, TitleRequest.Door(7101), member, TitleRequest.Fields("https://other.example.com/"));
        Assert.Equal(MediaCards.DetailsHref(7101), location);

        // a game needs a platform, which its own dialog offers
        (_, _, location) = await DownloadsPageTests.PostAsync(app, TitleRequest.Door(7103), member, TitleRequest.Fields(page));
        Assert.Equal(TitleGameRequestPage.AddressOf(7103), location);
        Assert.Empty(await Requests(7103));
        Assert.Contains("keine Plattform bekannt", (await DownloadsPageTests.GetAsync(app, location!, member)).Body);
        await db.ExecAsync("""
            INSERT INTO "GamePlatforms" ("Id", "IgdbId", "Name") VALUES (71, 4, 'Example Console') ON CONFLICT DO NOTHING;
            INSERT INTO "WorkPlatforms" ("WorkId", "GamePlatformId") SELECT 7103, "Id" FROM "GamePlatforms" WHERE "IgdbId" = 4;
            """);
        var platform = Assert.Single(await db.ColumnAsync("SELECT \"Id\"::text FROM \"GamePlatforms\" WHERE \"IgdbId\" = 4"));
        Assert.Contains("value=\"" + platform + "\"", (await DownloadsPageTests.GetAsync(app, location!, member)).Body);
        (status, _, _) = await DownloadsPageTests.PostAsync(app, location!, member);                    // no platform chosen: asked again
        Assert.NotEqual(HttpStatusCode.SeeOther, status);
        (status, _, location) = await DownloadsPageTests.PostAsync(app, location!, member, ("platform", platform));
        Assert.Equal((HttpStatusCode.SeeOther, TitlePage.AddressOf(7103)), (status, location));
        Assert.Single(await Requests(7103));

        // the rules refuse: back to the page, nothing is requested
        await db.ExecAsync("UPDATE \"RequestRules\" SET \"RequestLimit\" = 1");
        (status, _, location) = await DownloadsPageTests.PostAsync(app, TitleRequest.Door(7102), member, TitleRequest.Fields(page));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal(page, location);
        Assert.Empty(await Requests(7102));

        (status, _, _) = await DownloadsPageTests.PostAsync(app, TitleRequest.Door(999999), member, TitleRequest.Fields(page));
        Assert.Equal(HttpStatusCode.NotFound, status);
        await app.StopAsync();
    }

    [Fact]
    public async Task ARequestWithWishesKeepsTheLanguageAndOnlyAQualityTheRuleOffers()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        await db.ExecAsync("INSERT INTO \"Works\" (\"Id\", \"MediaTypeId\", \"CanonicalTitle\") VALUES (7101, 1, 'Example Film'), (7102, 1, 'Another Example Film')");
        var film = Assert.Single(await db.ColumnAsync("SELECT p.\"Id\"::text FROM \"AcquisitionProfiles\" p JOIN \"AcquisitionProfileMediaKinds\" k ON k.\"AcquisitionProfileId\" = p.\"Id\" JOIN \"WorkAcquisitionKinds\" w ON w.\"AcquisitionMediaKindId\" = k.\"AcquisitionMediaKindId\" WHERE w.\"WorkId\" = 7101 ORDER BY 1 LIMIT 1"));
        var english = Assert.Single(await db.ColumnAsync("SELECT \"Id\"::text FROM \"UiLocales\" WHERE \"Locale\" = 'en'"));
        var door = TitleRequestWithPage.AddressOf(7101);

        // the rule offers no quality: the dialog has none, and one that is sent all the same is refused
        var body = (await DownloadsPageTests.GetAsync(app, door, member)).Body;
        Assert.Contains("name=\"language\"", body);
        Assert.DoesNotContain("name=\"quality\"", body);
        var (status, _, _) = await DownloadsPageTests.PostAsync(app, door, member, ("language", english), ("quality", film));
        Assert.NotEqual(HttpStatusCode.SeeOther, status);

        await db.ExecAsync($"UPDATE \"RequestRules\" SET \"AcquisitionProfileIds\" = ARRAY[{film}]::bigint[]");
        Assert.Contains("name=\"quality\"", (await DownloadsPageTests.GetAsync(app, door, member)).Body);
        (status, _, var location) = await DownloadsPageTests.PostAsync(app, door, member, ("language", english), ("quality", film));
        Assert.Equal((HttpStatusCode.SeeOther, TitlePage.AddressOf(7101)), (status, location));
        Assert.Equal(english + ":" + film, Assert.Single(await db.ColumnAsync("SELECT \"UiLocaleId\" || ':' || \"AcquisitionProfileId\" FROM \"AcquisitionRequests\" WHERE \"WorkId\" = 7101")));

        // left as it is, it is the request of the key that asks at once
        (status, _, _) = await DownloadsPageTests.PostAsync(app, TitleRequestWithPage.AddressOf(7102), member, ("language", english), ("quality", ""));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("-", Assert.Single(await db.ColumnAsync("SELECT COALESCE(\"AcquisitionProfileId\"::text, '-') FROM \"AcquisitionRequests\" WHERE \"WorkId\" = 7102")));
        await app.StopAsync();
    }

    [Fact]
    public void AnimeMangaAndLightNovelsHaveTheirOwnIcon()
    {
        string?[] icons = [MediaCards.KindIcon(MediaType.Series), MediaCards.KindIcon(MediaType.Series, MediaSubtype.Anime), MediaCards.KindIcon(MediaType.Book), MediaCards.KindIcon(MediaType.Book, MediaSubtype.Manga), MediaCards.KindIcon(MediaType.Book, MediaSubtype.LightNovel), MediaCards.KindIcon(MediaType.Movie)];
        Assert.Equal(icons.Length, icons.Distinct().Count());
    }
}
