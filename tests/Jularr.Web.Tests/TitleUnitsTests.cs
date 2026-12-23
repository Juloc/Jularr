using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Web.Pages;

namespace Jularr.Web.Tests;

public sealed class TitleUnitsTests
{
    private static WorkUnitItemV1 Volume(int number, long? asset, bool done = false, decimal? share = null) =>
        new(number, WorkUnitType.Volume, number, null, null, null, null, null, null, asset, asset is null ? null : MediaAssetType.Comic, null, null, share, done, asset is null ? MediaStateType.NotRequested : MediaStateType.Available, false);

    [Fact]
    public void ALongSeasonIsShownAHundredAtATimeFromTheOneThatComesNext()
    {
        Assert.Equal(0, TitleUnits.Block(25, null, 24));
        Assert.Equal(1, TitleUnits.Block(300, null, 140));
        Assert.Equal(2, TitleUnits.Block(300, 3, 140));
        Assert.Equal(1, TitleUnits.Block(300, 4, 140));       // there is no fourth
        Assert.Equal(0, TitleUnits.Block(300, null, -1));     // another season than the one the person is in
        Assert.Empty(TitleUnits.Blocks([.. Enumerable.Range(1, 100).Select(n => ((decimal)n, false))], 0, part => "/" + part));
        var blocks = TitleUnits.Blocks([.. Enumerable.Range(1, 250).Select(n => ((decimal)n, n <= 140))], 1, part => "/" + part);
        Assert.Equal(["1\u2013100", "101\u2013200", "201\u2013250"], blocks.Select(block => block.Name));
        Assert.Equal([false, true, false], blocks.Select(block => block.Current));
        Assert.Equal([(100, 100), (40, 100), (0, 50)], blocks.Select(block => (block.Done, block.Of)));       // how far the person is in each
        Assert.Equal("/3", blocks[2].Href);
    }

    [Fact]
    public void TheNextVolumeIsTheStartedOneThenTheOneAfterTheLastRead()
    {
        Assert.Null(TitleUnits.Next([Volume(1, null)]));
        var started = TitleUnits.Next([Volume(1, 11, done: true), Volume(2, 12), Volume(3, 13, share: 0.4m)])!;
        Assert.Equal((13L, 3L, true), (started.AssetId, started.UnitId, started.Started));
        Assert.Equal(13, TitleUnits.Next([Volume(1, 11), Volume(2, 12, done: true), Volume(3, 13)])!.AssetId);
        Assert.True(TitleUnits.Next([Volume(1, 11, done: true)])!.Done);
    }

    [Theory]
    [InlineData(221000, "3:41")]
    [InlineData(5000, "0:05")]
    [InlineData(3725000, "1:02:05")]
    public void ATrackSaysItsLength(long milliseconds, string expected) => Assert.Equal(expected, TitleUnits.Clock(milliseconds));
}
