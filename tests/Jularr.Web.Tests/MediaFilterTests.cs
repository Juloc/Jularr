using System.Net;
using Base.Ui;
using Jularr.Web.Pages;

namespace Jularr.Web.Tests;

public sealed class MediaFilterTests
{
    private static readonly TextSet De = Texts.Load(typeof(Html).Assembly, typeof(MediaCards).Assembly)["de"];

    private static readonly MediaFilter Full = new()
    {
        Parts = MediaFilterParts.All, Have = "mine", Genres = ["Drama", "Crime"], NotGenres = ["Comedy"], Sound = ["de"], Subtitles = ["en"],
        YearFrom = 2000, YearTo = 2010, RatingFrom = 7, Progress = "angefangen",
    };

    private static string Address(MediaFilter filter) => string.Join('&', filter.Pairs().Select(p => p.Name + "=" + p.Value));

    [Fact]
    public void EachChipTakesOffItsOwnChoiceOnly()
    {
        var all = Address(Full).Split('&');
        var chips = Full.Chips(De, Address);

        // one chip for each pair of the address, then the one that takes all off
        Assert.Equal(all.Length, Full.Count);
        Assert.Equal(all.Length + 1, chips.Length);
        for (var i = 0; i < all.Length; i++) Assert.Equal(all.Where((_, at) => at != i), chips[i].Href.Split('&'));
        Assert.Equal("", chips[^1].Href);
        Assert.Equal("Ohne Komödie", chips[3].Text);
        Assert.Empty(Full.Cleared.Chips(De, Address));
    }

    [Fact]
    public async Task TheLibraryShowsWhatTheAddressAsksForAndKeepsItInItsLinks()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await LibraryPageTests.StartAsync(db);
        await using var owner = app;
        await db.ExecAsync("""INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "Value", "IsManual") VALUES (801, 'Genres', 'Drama', TRUE), (802, 'Genres', 'Comedy', TRUE)""");

        // what is not known is ignored: no chip, nothing narrowed
        var (status, body) = await DownloadsPageTests.GetAsync(app, "/library?genre=Drama&have=nonsense&yfrom=abc&rmin=99&progress=half&view=liste", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("A Made-Up Film", body);
        Assert.DoesNotContain("A Made-Up Series", body);
        // (the draft's own links repeat the whole address; they go with the draft)
        var links = System.Text.RegularExpressions.Regex.Replace(body, "href=\"[^\"]*d_medium=[^\"]*\"", "");
        Assert.DoesNotContain("nonsense", links);
        Assert.DoesNotContain("abc", links);
        // the chip takes the genre off and keeps the view; the views, the sorts and the sheet's form keep the genre
        Assert.Contains("href=\"/library?view=liste\"", body);
        Assert.Contains("view=liste&amp;genre=Drama", body);
        Assert.Contains("sort=title&amp;view=liste&amp;genre=Drama", body);
        Assert.Contains("name=\"genre\" value=\"Drama\"", body);

        var (_, without) = await DownloadsPageTests.GetAsync(app, "/library?genre_not=Drama", member);
        Assert.DoesNotContain("A Made-Up Film", without);
        Assert.Contains("A Made-Up Series", without);

        // nothing fits: the bar and the chips stay, with the way out
        var (_, none) = await DownloadsPageTests.GetAsync(app, "/library?yfrom=2050", member);
        Assert.DoesNotContain("A Made-Up", none);
        Assert.Contains("media-bar-filter", none);
        Assert.Contains("yfrom", none);
        await app.StopAsync();
    }

    [Fact]
    public async Task ASliderAtItsEndIsNoLimitAndLeavesTheAddress()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await LibraryPageTests.StartAsync(db);
        await using var owner = app;

        // what the sheet's form sends with the sliders untouched
        var (ends, _) = await DownloadsPageTests.GetAsync(app, "/library?yfrom=1960&yto=" + DateTime.UtcNow.Year + "&rmin=0", member);
        Assert.Equal(HttpStatusCode.SeeOther, ends);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/library", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("name=\"yfrom\"", body);
        Assert.Contains("name=\"rmin\"", body);
        // the quick picks lead to the list with that preset
        Assert.Contains("href=\"/library?yfrom=2020\"", body);
        Assert.Contains("href=\"/library?yfrom=2010&amp;yto=2019\"", body);
        Assert.Contains("href=\"/library?yto=1989\"", body);
        Assert.Contains("href=\"/library?rmin=8\"", body);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheNextPageKeepsTheFilter()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await LibraryPageTests.StartAsync(db);
        await using var owner = app;
        await db.ExecAsync("""
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear") SELECT id, 1, 'More ' || id, 2001 FROM generate_series(901, 960) AS id;
            INSERT INTO "WorkEditions" ("WorkId") SELECT "Id" FROM "Works" WHERE "Id" >= 901;
            INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT "WorkId", "WorkId", "Id" FROM "WorkEditions" WHERE "WorkId" >= 901;
            INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") SELECT "Id", "Id", "Id", 1 FROM "Works" WHERE "Id" >= 901;
            INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") SELECT 1, "Id" || '.mkv', 100, now(), now(), "Id" FROM "MediaAssets" WHERE "Id" >= 901;
            """);

        var (_, body) = await DownloadsPageTests.GetAsync(app, "/library?yfrom=2000", member);
        Assert.Contains("/library?yfrom=2000&amp;p=2", body);
        Assert.Contains("/library-rows?yfrom=2000&amp;p=2", body);
        var (_, rows) = await DownloadsPageTests.GetAsync(app, "/library-rows?yfrom=2000&p=2", member);
        Assert.Contains("More ", rows);
        Assert.DoesNotContain("A Made-Up", rows);
        await app.StopAsync();
    }

    // the data holds a genre in the words of the catalog it came from: one entry finds both
    [Fact]
    public void AGenreInTwoLanguagesIsOneGenre()
    {
        Assert.Equal("Comedy", GenreWords.Canonical("Komödie"));
        Assert.Equal(["Comedy", "Drama"], GenreWords.Order(Base.Ui.TextSet.Empty, ["Komödie", "Drama", "Comedy"]));
        Assert.Contains("Komödie", GenreWords.Stored(["Comedy"]));
        Assert.Contains("Comedy", GenreWords.Stored(["Komödie"]));
        Assert.Equal(["Unknown Word"], GenreWords.Stored(["Unknown Word"]));
        Assert.Equal(GenreWords.TextKey("Comedy"), GenreWords.TextKey("Komödie"));
    }
}
