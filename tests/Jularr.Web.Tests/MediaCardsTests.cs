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

    private static LibraryItemV1 Title(MediaType type, ProgressStateType progress, string? overview = null, string[]? genres = null, int? runtime = null, int? seasons = null, int? units = null,
        long? asset = null, MediaAssetType? assetType = null, long? position = null, long? duration = null, DateTime? added = null) =>
        new(7, type, null, "Made Up", 2020, null, null, MediaStateType.Available, false, MediaAvailabilityState.Available, 1, 1, [], [], progress, 10,
            overview, genres, runtime, seasons, units, added, asset, assetType, assetType is null || seasons is null ? null : WorkUnitType.Episode, seasons is null ? null : 5, seasons, position, duration, null);

    [Fact]
    public void ARowShowsWhatIsKnownAndTheKeyThatGoesOn()
    {
        var film = MediaCards.Item(Title(MediaType.Movie, ProgressStateType.NotStarted, "About it", ["Drama", "Crime", "Thriller"], 101, asset: 9, assetType: MediaAssetType.Video), De, false, "/title/7", null);
        Assert.Equal(("About it", "Drama, Krimi"), (film.Text, film.Genre));
        Assert.Equal(["1 Std. 41 Min."], film.Facts);
        Assert.NotNull(film.Primary);
        // the day it came helps nobody to choose: it is an order, not a fact
        var dated = Title(MediaType.Movie, ProgressStateType.NotStarted, added: new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc));
        Assert.Empty(MediaCards.Item(dated, De, false, "/title/7", null).Facts);

        var series = MediaCards.Item(Title(MediaType.Series, ProgressStateType.InProgress, runtime: 24, seasons: 1, units: 24, asset: 9, assetType: MediaAssetType.Video, position: 780_000, duration: 1_440_000), De, false, "/title/7", null);
        Assert.Equal(["24 Folgen"], series.Facts);
        var half = new LibraryItemV1(7, MediaType.Series, null, "Made Up", 2020, null, null, MediaStateType.Available, false, MediaAvailabilityState.Partial, 6, 12, [], [], [], ProgressStateType.NotStarted, 0);
        Assert.Equal((6, 12), MediaCards.Item(half, De, false, "/title/7", null).AvailabilityCount);
        Assert.Empty(MediaCards.Item(half, De, false, "/title/7", null).Facts);     // "6 / 12" has said it
        Assert.Equal("S1 · F5 · noch 11 Min.", series.ProgressText);
        Assert.NotNull(series.Primary);

        var book = MediaCards.Item(Title(MediaType.Book, ProgressStateType.NotStarted, units: 8, asset: 9, assetType: MediaAssetType.Ebook), De, false, "/title/7", null);
        Assert.Equal(["8 Bände"], book.Facts);
        Assert.NotNull(book.Primary);

        // an audio book of one volume: its length
        Assert.Equal(["40 Min."], MediaCards.Item(Title(MediaType.Book, ProgressStateType.NotStarted, runtime: 40, units: 1), De, false, "/title/7", null).Facts);

        // nothing known: no description, no genre, no fact and no key
        var bare = MediaCards.Item(Title(MediaType.Movie, ProgressStateType.NotStarted), De, false, "/title/7", null);
        Assert.Equal((null, null, null), (bare.Text, bare.Genre, bare.ProgressText));
        Assert.Empty(bare.Facts);
        Assert.Null(bare.Primary);
    }

    [Fact]
    public void TheBannerTellsWhatItIsAndHasTheKeyThatFitsBesideDetails()
    {
        DiscoverStoredItemV1 Trend(MediaAvailabilityState state, MediaStateType request, long? asset) => new(7, MediaType.Movie, null, "Made Up", 2020, null, 7.84m, request, false, state, 0, 1, [], [], ProgressStateType.NotStarted, 0,
            "A made-up story. (Source: Somewhere)", null, 101, null, null, null, asset, asset is null ? null : MediaAssetType.Video, null, null, null, null, null, null, null, [Genre.Drama, Genre.Crime, Genre.Thriller]);
        var here = MediaCards.Hero(Trend(MediaAvailabilityState.Available, MediaStateType.Available, 9), De, "/title/7", "/discover");
        Assert.Equal(["Film", "2020", "Drama", "Krimi"], here.Facts);
        Assert.Equal("7,8", here.Rating);
        Assert.NotNull(here.Secondary);
        // requested already: nothing to do but look, so "Details" is the one key
        Assert.Null(MediaCards.Hero(Trend(MediaAvailabilityState.Requested, MediaStateType.Requested, null), De, "/title/7", "/discover").Secondary);
        Assert.NotNull(MediaCards.Hero(Trend(MediaAvailabilityState.Missing, MediaStateType.NotRequested, null), De, "/title/7", "/discover").PrimaryPost);
        Assert.NotNull(MediaCards.Hero(Trend(MediaAvailabilityState.Missing, MediaStateType.NotRequested, null), De, "/title/7", "/discover").Secondary);
    }

    [Fact]
    public void ACoverHasItsSmallCopiesAndAMissingTitleTheKeyThatRequestsIt()
    {
        Assert.Equal([250, 500], MediaCards.Sources("https://image.tmdb.org/t/p/original/7.jpg", 500).Select(s => s.Width));
        Assert.Empty(MediaCards.Sources(null, 500));
        DiscoverStoredItemV1 missing = new(7, MediaType.Movie, null, "Made Up", 2020, null, null, MediaStateType.NotRequested, false, MediaAvailabilityState.Missing, 0, 1, [], [], ProgressStateType.NotStarted, 0,
            null, null, 101, null, null, null, null, null, null, null, null, null, null, null, null, []);
        Assert.Equal("/title/7/request", MediaCards.Item(missing, De, false, "/title/7", null, back: "/discover").PrimaryPost?.Action);
        Assert.Null(MediaCards.Item(missing, De, false, "/title/7", null).PrimaryPost);
    }

    [Fact]
    public void ALongDescriptionEndsAtASentenceOrAWholeWord()
    {
        Assert.Equal("One two.", MediaCards.Short(" One\ntwo. ", 20));
        Assert.Equal("The first sentence is here.", MediaCards.Short("The first sentence is here. The second one goes on and on.", 38));
        Assert.Equal("Words without an end that go…", MediaCards.Short("Words without an end that go, on and on", 31));
        Assert.Equal("A version 2.5 of the thing with…", MediaCards.Short("A version 2.5 of the thing with more words", 34));
    }

    [Fact]
    public void ASelectedCardHasItsBoxAndNoAvailabilityTag()
    {
        var card = MediaCards.Card(Title(MediaType.Movie, ProgressStateType.NotStarted), De, false, "/title/7", null, selected: true);
        Assert.Equal(("id", "7", true, MediaAvailability.None), (card.SelectName, card.Value, card.Selected, card.Availability));
    }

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
        // files name a language with three letters
        Assert.Equal([new LanguageFlag("de"), new LanguageFlag("en")], MediaCards.Languages(["eng", "ger"], [], "de", "en"));
    }

    [Fact]
    public void AnEpisodeWithoutTheOwnLanguageShowsTheOneItHas()
    {
        Assert.Equal([new LanguageFlag("de")], MediaCards.Spoken(["ger", "jpn"], [], null, null, "de"));
        Assert.Equal([new LanguageFlag("ja"), new LanguageFlag("de", false)], MediaCards.Spoken(["jpn"], ["ger"], "de", null, "en"));
        Assert.Equal([new LanguageFlag("ja")], MediaCards.Spoken(["jpn"], [], null, null, "de"));
        Assert.Empty(MediaCards.Spoken([], [], "de", "en", "de"));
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
        // on a narrow cover the bar says that the time is what is left; alone it keeps its word
        Assert.Equal("S1 · F5 · 11 Min.", MediaCards.ContinueText(Item(MediaType.Series, MediaAssetType.Video, WorkUnitType.Episode, 5, 1, 50 * 60000, 61 * 60000, null), De, brief: true));
        Assert.Equal("noch 44 Min.", MediaCards.ContinueText(Item(MediaType.Movie, MediaAssetType.Video, null, null, null, 56 * 60000, 100 * 60000, null), De, brief: true));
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
        Assert.Equal("/title/12", MediaCards.DetailsHref(12));
        var play = MediaCards.Started(Item(MediaType.Movie, MediaAssetType.Video, null, null, null, 10, 100, null), De, false, MediaCards.DetailsHref(1), null);
        Assert.Equal("/watch/9", play.CoverHref);
        Assert.Equal("play", play.OverlayIcon);
        Assert.Equal(10, play.Progress);
        Assert.NotNull(MediaCards.Item(Item(MediaType.Movie, MediaAssetType.Video, null, null, null, 10, 100, null), De, false, "/title/1").Primary);
        var read = MediaCards.Started(Item(MediaType.Book, MediaAssetType.Ebook, null, null, null, 0, null, 0.5m), De, true, MediaCards.DetailsHref(1), null);
        Assert.Equal("/reader/9", read.CoverHref);
        Assert.Equal("book", read.OverlayIcon);
        Assert.True(read.KindAsIcon);
        Assert.Null(read.Genre);
    }

    [Fact]
    public void ItemFactsUseThePluralUnitWord()
    {
        LibraryItemV1 Lib(MediaType type, int monitored) => new(1, type, null, "T", 2020, null, 7.84m, MediaStateType.Available, false, MediaAvailabilityState.Available, monitored, monitored, [], [], ProgressStateType.NotStarted, 0);
        Assert.Equal(["12 Folgen"], MediaCards.Item(Lib(MediaType.Series, 12), De, false, "/title/1", null).Facts);
        Assert.Equal(["8 Bände"], MediaCards.Item(Lib(MediaType.Book, 8), De, false, "/title/1", null).Facts);
        Assert.Empty(MediaCards.Item(Lib(MediaType.Movie, 1), De, false, "/title/1", null).Facts);
        Assert.Equal("7,8", MediaCards.Item(Lib(MediaType.Movie, 1), De, false, "/title/1", null).Rating);
    }
}
