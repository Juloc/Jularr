using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Web.Pages;

namespace Jularr.Web.Tests;

public sealed class TitleHeadTests
{
    private static WorkSeasonV1 Season(int number, int episodes, int here, int watched) => new(number, null, null, null, episodes, here, 100 + number, watched);

    private static WorkEpisodeV1 Episode(int number, long? asset, bool done = false, long? position = null) =>
        new(number, 1, number, "Made-Up " + number, null, null, 24, null, asset, position, 24 * 60000, done, asset is null ? MediaStateType.NotRequested : MediaStateType.Available, false, null);

    [Fact]
    public void TheCurrentSeasonIsTheOneInProgressOrTheNextWithSomethingHere()
    {
        Assert.Null(TitleHead.CurrentSeason([]));
        Assert.Equal(1, TitleHead.CurrentSeason([Season(1, 12, 12, 0), Season(2, 12, 12, 0), Season(0, 3, 3, 3)]));
        Assert.Equal(2, TitleHead.CurrentSeason([Season(1, 12, 12, 12), Season(2, 12, 12, 4), Season(3, 12, 12, 0)]));
        Assert.Equal(2, TitleHead.CurrentSeason([Season(1, 12, 12, 12), Season(2, 12, 1, 0)]));
        // the next season is not here yet, or there is none
        Assert.Equal(1, TitleHead.CurrentSeason([Season(1, 12, 12, 12), Season(2, 12, 0, 0)]));
        Assert.Equal(1, TitleHead.CurrentSeason([Season(1, 12, 12, 12)]));
        // only specials
        Assert.Equal(0, TitleHead.CurrentSeason([Season(0, 3, 3, 0)]));
    }

    [Fact]
    public void TheNextEpisodeIsTheStartedOneThenTheOneAfterTheLastFinishedThenAnyOpenOne()
    {
        Assert.Null(TitleHead.NextEpisode([Episode(1, null)]));
        var started = TitleHead.NextEpisode([Episode(1, 11, done: true), Episode(2, 12), Episode(3, 13, position: 60000)])!;
        Assert.Equal((13, true, false), (started.AssetId, started.Started, started.Done));
        // 1 was skipped, 2 is finished: 3 comes next, not 1; the missing 3 is passed over
        Assert.Equal(13, TitleHead.NextEpisode([Episode(1, 11), Episode(2, 12, done: true), Episode(3, 13)])!.AssetId);
        Assert.Equal(14, TitleHead.NextEpisode([Episode(1, 11), Episode(2, 12, done: true), Episode(3, null), Episode(4, 14)])!.AssetId);
        // nothing after the last finished one: the skipped one
        Assert.Equal(11, TitleHead.NextEpisode([Episode(1, 11), Episode(2, 12, done: true)])!.AssetId);
        // all finished: from the start again
        var again = TitleHead.NextEpisode([Episode(1, 11, done: true), Episode(2, 12, done: true)])!;
        Assert.Equal((11, false, true), (again.AssetId, again.Started, again.Done));
    }

    [Theory]
    [InlineData(MediaAssetType.Video, "/watch/7")]
    [InlineData(MediaAssetType.Audio, "/listen?file=7")]
    [InlineData(MediaAssetType.Ebook, "/reader/7")]
    [InlineData(MediaAssetType.Comic, "/reader/7")]
    [InlineData(MediaAssetType.Game, "/play/7")]
    public void EveryKindOfFileOpensWhereItIsPlayed(MediaAssetType asset, string address)
        => Assert.Equal(address, new TitleNext(7, asset, null, null, null, null, null, null, false, false).Href);

    [Theory]
    [InlineData("A made-up story.\n\n(Source: Example Press)", "A made-up story.")]
    [InlineData("A made-up story. [Written by Example Rewrite]", "A made-up story.")]
    [InlineData("The source (of the river) is far.", "The source (of the river) is far.")]
    [InlineData("  ", "")]
    [InlineData(null, "")]
    public void TheSummaryLosesOnlyTheClosingNoteOfItsCatalog(string? overview, string expected) => Assert.Equal(expected, TitleHead.Synopsis(overview));

    [Theory]
    [InlineData("ger", "Deutsch")]
    [InlineData("deu", "Deutsch")]
    [InlineData("de", "Deutsch")]
    [InlineData("eng", "Englisch")]
    [InlineData("jpn", "Japanisch")]
    public void ALanguageIsNamedTheSameWhetherAFileOrACatalogSaysIt(string code, string expected) =>
        Assert.Equal(expected, TitleHead.Language(Texts.Load(typeof(Html).Assembly, typeof(MediaCards).Assembly)["de"], code));
}
