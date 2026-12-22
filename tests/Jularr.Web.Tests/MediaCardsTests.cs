using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Web.Pages;

namespace Jularr.Web.Tests;

public sealed class MediaCardsTests
{
    private static readonly TextSet De = Texts.Load(typeof(Html).Assembly, typeof(MediaCards).Assembly)["de"];

    [Theory]
    [InlineData(MediaAvailabilityState.Available, MediaAvailability.Have)]
    [InlineData(MediaAvailabilityState.ProfileAudio, MediaAvailability.Have)]
    [InlineData(MediaAvailabilityState.OtherAudio, MediaAvailability.Have)]
    [InlineData(MediaAvailabilityState.PreferredSubtitles, MediaAvailability.Have)]
    [InlineData(MediaAvailabilityState.Partial, MediaAvailability.Partial)]
    [InlineData(MediaAvailabilityState.PartialOtherAudio, MediaAvailability.Partial)]
    [InlineData(MediaAvailabilityState.PartialPreferredSubtitles, MediaAvailability.Partial)]
    [InlineData(MediaAvailabilityState.Downloading, MediaAvailability.Downloading)]
    [InlineData(MediaAvailabilityState.Searching, MediaAvailability.Searching)]
    [InlineData(MediaAvailabilityState.Requested, MediaAvailability.Requested)]
    [InlineData(MediaAvailabilityState.Missing, MediaAvailability.Missing)]
    [InlineData(MediaAvailabilityState.Paused, MediaAvailability.Missing)]
    public void EveryStateHasATag(MediaAvailabilityState state, MediaAvailability expected)
        => Assert.Equal(expected, MediaCards.Availability(state, MediaStateType.Requested, 1, 4).Availability);

    [Fact]
    public void EveryStateOfTheDataIsCovered()
    {
        foreach (var state in Enum.GetValues<MediaAvailabilityState>())
            Assert.NotEqual(MediaAvailability.None, MediaCards.Availability(state, MediaStateType.Available, 0, 0).Availability);
    }

    [Fact]
    public void AMissingTitleNobodyRequestedCanBeRequested()
    {
        Assert.Equal(MediaAvailability.Requestable, MediaCards.Availability(MediaAvailabilityState.Missing, MediaStateType.NotRequested, 0, 0).Availability);
        Assert.Equal(MediaAvailability.Requestable, MediaCards.Availability(MediaAvailabilityState.Paused, MediaStateType.NotRequested, 0, 0).Availability);
        Assert.Equal(MediaAvailability.Missing, MediaCards.Availability(MediaAvailabilityState.Missing, null, 0, 0).Availability);
        Assert.Equal(MediaAvailability.Have, MediaCards.Availability(MediaAvailabilityState.Available, MediaStateType.NotRequested, 0, 0).Availability);
    }

    [Fact]
    public void PartialGivesShareAndCountOnlyForMoreThanOneUnit()
    {
        Assert.Equal((MediaAvailability.Partial, 66, (8, 12)), MediaCards.Availability(MediaAvailabilityState.Partial, null, 8, 12));
        Assert.Equal((MediaAvailability.Partial, null, null), MediaCards.Availability(MediaAvailabilityState.Partial, null, 1, 1));
        Assert.Equal((MediaAvailability.Partial, 100, (4, 4)), MediaCards.Availability(MediaAvailabilityState.PartialOtherAudio, null, 9, 4));
    }

    [Fact]
    public void OnlyTheOwnLanguagesShowAtMostTwo()
    {
        // not the person's: ja stays out; own languages first, then second
        Assert.Equal([new LanguageFlag("de"), new LanguageFlag("en")], MediaCards.Languages(["ja", "en", "de"], [], "de", "en"));
        Assert.Empty(MediaCards.Languages(["ja"], ["fr"], "de", "en"));
        Assert.Empty(MediaCards.Languages(["de"], [], null, " "));
        Assert.Equal([new LanguageFlag("de")], MediaCards.Languages(["de"], [], "de", "de"));
        Assert.Equal(2, MediaCards.Languages(["de", "en", "fr"], [], "de", "en").Length);
    }

    [Fact]
    public void ALanguageOnlyInSubtitlesIsTheClosedCaptionFlag()
    {
        Assert.Equal([new LanguageFlag("de", false), new LanguageFlag("en")], MediaCards.Languages(["en"], ["de"], "de", "en"));
        // the codes are lower-case, two letters; a tag and upper case read the same
        Assert.Equal([new LanguageFlag("pt")], MediaCards.Languages(["PT-br"], [], "pt_BR", null));
    }

    [Fact]
    public void ImageKeepsStoredCoversProxiesProviderAddressesAndDropsTheRest()
    {
        Assert.Equal("/api/v1/covers/7/poster-250?v=ab", MediaCards.Image("/api/v1/covers/7/poster-250?v=ab"));
        Assert.Equal(CoverPaths.External("https://image.example.com/p.jpg"), MediaCards.Image("https://image.example.com/p.jpg"));
        Assert.Equal(CoverPaths.External("http://image.example.com/p.jpg"), MediaCards.Image("http://image.example.com/p.jpg"));
        Assert.Equal("/api/v1/covers/7/poster-500?v=ab", MediaCards.Image("/api/v1/covers/7/poster?v=ab", 500));                  // a card asks for the smaller copy
        Assert.Equal(CoverPaths.External("https://image.example.com/p.jpg", 500), MediaCards.Image("https://image.example.com/p.jpg", 500));
        Assert.Null(MediaCards.Image("javascript:alert(1)"));
        Assert.Null(MediaCards.Image("//image.example.com/p.jpg"));
        Assert.Null(MediaCards.Image("/other/p.jpg"));
        Assert.Null(MediaCards.Image(""));
        Assert.Null(MediaCards.Image(null));
    }

    private static ContinueItemV1 Item(MediaType type, MediaAssetType asset, WorkUnitType? unit, decimal? number, decimal? season, long position, long? duration, decimal? progression) =>
        new(1, 9, type, null, "Title", 2020, null, unit, number, season, position, duration, progression, asset, null, false);

    [Fact]
    public void TheLineOverAStartedTitleInGerman()
    {
        // an episode: season, episode, what is left (50 of 61 minutes played: 11 left)
        Assert.Equal("S1 · F5 · noch 11 Min.", MediaCards.ContinueText(Item(MediaType.Series, MediaAssetType.Video, WorkUnitType.Episode, 5, 1, 50 * 60000, 61 * 60000, null), De));
        // a film
        Assert.Equal("noch 44 Min.", MediaCards.ContinueText(Item(MediaType.Movie, MediaAssetType.Video, null, null, null, 56 * 60000, 100 * 60000, null), De));
        // a book with a volume, and one with only a share
        Assert.Equal("Band 16", MediaCards.ContinueText(Item(MediaType.Book, MediaAssetType.Comic, WorkUnitType.Volume, 16, null, 0, null, 0.3m), De));
        Assert.Equal("57 %", MediaCards.ContinueText(Item(MediaType.Book, MediaAssetType.Ebook, null, null, null, 0, null, 0.57m), De));
        // audio
        Assert.Equal("noch 3 Min.", MediaCards.ContinueText(Item(MediaType.Music, MediaAssetType.Audio, WorkUnitType.Track, 4, null, 60000, 4 * 60000, null), De));
        // nothing known
        Assert.Null(MediaCards.ContinueText(Item(MediaType.Movie, MediaAssetType.Video, null, null, null, 0, null, null), De));
    }

    [Fact]
    public void ThePercentIsThePlayedShareOrTheShareRead()
    {
        Assert.Equal(50, MediaCards.ContinuePercent(Item(MediaType.Movie, MediaAssetType.Video, null, null, null, 30, 60, null)));
        Assert.Equal(57, MediaCards.ContinuePercent(Item(MediaType.Book, MediaAssetType.Ebook, null, null, null, 0, null, 0.57m)));
        Assert.Null(MediaCards.ContinuePercent(Item(MediaType.Movie, MediaAssetType.Video, null, null, null, 0, null, null)));
    }

    [Fact]
    public void AContinueCardPlaysOrReadsAndTheDetailsHrefIsOnePlace()
    {
        Assert.Equal("/Details/12", MediaCards.DetailsHref(12));
        var play = MediaCards.Card(Item(MediaType.Movie, MediaAssetType.Video, null, null, null, 10, 100, null), De, false, MediaCards.DetailsHref(1));
        Assert.Equal("/Player/9", play.CoverHref);
        Assert.Equal("play", play.OverlayIcon);
        Assert.Equal(10, play.Progress);
        var read = MediaCards.Card(Item(MediaType.Book, MediaAssetType.Ebook, null, null, null, 0, null, 0.5m), De, true, MediaCards.DetailsHref(1));
        Assert.Equal("/Read/9", read.CoverHref);
        Assert.Equal("book", read.OverlayIcon);
        Assert.True(read.KindAsIcon);
        Assert.Null(read.Genre);
    }

    [Fact]
    public void ItemFactsUseThePluralUnitWord()
    {
        LibraryItemV1 Lib(MediaType type, int monitored) => new(1, type, null, "T", 2020, null, 7.84m, MediaStateType.Available, false, MediaAvailabilityState.Available, monitored, monitored, [], [], ProgressStateType.NotStarted, 0);
        Assert.Equal(["12 Folgen"], MediaCards.Item(Lib(MediaType.Series, 12), De, false, "/Details/1", null).Facts);
        Assert.Equal(["8 Bände"], MediaCards.Item(Lib(MediaType.Book, 8), De, false, "/Details/1", null).Facts);
        Assert.Empty(MediaCards.Item(Lib(MediaType.Movie, 1), De, false, "/Details/1", null).Facts);
        Assert.Equal("7.8", MediaCards.Item(Lib(MediaType.Movie, 1), De, false, "/Details/1", null).Rating);
    }
}
