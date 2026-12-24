import Testing
@testable import Jularr

struct PlayerSwipeTests {
    private func swipe(from startY: Double, _ moveY: Double, sideways: Double = 0, open: Bool = false,
                       chapters: Bool = true) -> PlayerSwipe? {
        PlayerSwipe.of(startY: startY, height: 800, moveX: sideways, moveY: moveY, chaptersOpen: open, hasChapters: chapters)
    }

    @Test func upInTheLowerHalfOpensTheChapters() {
        #expect(swipe(from: 600, -150) == .openChapters)
        #expect(swipe(from: 200, -150) == nil)
        #expect(swipe(from: 600, -150, chapters: false) == nil)
    }

    @Test func downFromTheUpperHalfClosesThePlayer() {
        #expect(swipe(from: 200, 150) == .closePlayer)
        #expect(swipe(from: 600, 150) == nil)
    }

    @Test(arguments: [200.0, 600.0]) func downClosesOnlyOpenChapters(startY: Double) {
        #expect(swipe(from: startY, 150, open: true) == .closeChapters)
        #expect(swipe(from: startY, -150, open: true) == nil)
    }

    @Test func shortAndSlantedMovesDoNothing() {
        #expect(swipe(from: 200, 60) == nil)
        #expect(swipe(from: 600, -40) == nil)
        #expect(swipe(from: 200, 150, sideways: 120) == nil)
    }
}

struct PlayerButtonTests {
    @Test func aSeriesHasEverything() {
        #expect(PlayerButton.shown(episodes: true, chapters: true, audio: true, subtitles: true, next: true)
            == [.episodes, .chapters, .audio, .subtitles, .speed, .quality, .next])
    }

    @Test func aFilmHasNoEpisodes() {
        #expect(PlayerButton.shown(episodes: false, chapters: true, audio: true, subtitles: true, next: false)
            == [.chapters, .audio, .subtitles, .speed, .quality])
    }

    @Test func aFileWithoutChaptersOrTracksKeepsSpeedAndQuality() {
        #expect(PlayerButton.shown(episodes: false, chapters: false, audio: false, subtitles: false, next: false)
            == [.speed, .quality])
    }
}

struct PanelPlaceTests {
    @Test func besideThePictureWhereThereIsRoom() {
        // An iPad, and a phone held sideways, which is narrow or wide by its size.
        #expect(PanelPlace.of(compactWidth: false, compactHeight: false) == .side)
        #expect(PanelPlace.of(compactWidth: true, compactHeight: true) == .side)
        #expect(PanelPlace.of(compactWidth: false, compactHeight: true) == .side)
    }

    @Test func fromBelowOnAnUprightPhoneAndInANarrowWindow() {
        #expect(PanelPlace.of(compactWidth: true, compactHeight: false) == .bottom)
    }
}

struct ChapterMathTests {
    private let chapters = [PlaybackChapter(startMs: 0), PlaybackChapter(startMs: 100_000), PlaybackChapter(startMs: 108_000)]

    @Test func theRunningOneAndHowFarItIs() {
        #expect(ChapterMath.running(chapters, atMs: 50_000) == 0)
        #expect(ChapterMath.running(chapters, atMs: 100_000) == 1)
        #expect(ChapterMath.progress(of: 0, in: chapters, atMs: 25_000, durationMs: 200_000) == 0.25)
        #expect(ChapterMath.progress(of: 2, in: chapters, atMs: 500_000, durationMs: 200_000) == 1)
    }

    @Test func thePictureIsFromALittleIntoTheChapter() {
        #expect(ChapterMath.picture(of: 0, in: chapters, durationMs: 200_000) == 10_000)
        #expect(ChapterMath.picture(of: 1, in: chapters, durationMs: 200_000) == 104_000)
    }
}

struct RunningEpisodeTests {
    private let seasons = [Season(number: 2, episodes: [Episode(id: "a", season: 2, number: 4, assetID: 1),
                                                        Episode(id: "b", season: 2, number: 5, assetID: 2)])]

    @Test func byItsFileElseBySeasonAndNumber() {
        #expect(RunningEpisode.find(in: seasons, asset: 2, season: 2, number: 4)?.id == "b")
        #expect(RunningEpisode.find(in: seasons, asset: 9, season: 2, number: 4)?.id == "a")
        #expect(RunningEpisode.find(in: seasons, asset: 9, season: nil, number: nil) == nil)
    }
}

struct TwoPointSyncTests {
    private func point(_ video: Int64, _ offset: Int) -> SyncPoint {
        SyncPoint(videoMs: video, sync: AudioSync(offsetMs: offset))
    }

    @Test func twoPlacesGiveShiftAndTempo() {
        guard case .matched(let sync) = TwoPointSync.of(point(60_000, 200), point(660_000, 800)) else {
            Issue.record("no match")
            return
        }
        #expect(abs(sync.tempo - 0.999) < 0.000_01)
        #expect(abs(sync.offsetMs - 140) <= 1)
    }

    @Test func tooCloseOrNotFitting() {
        #expect(TwoPointSync.of(point(60_000, 0), point(90_000, 500)) == .tooClose)
        #expect(TwoPointSync.of(point(60_000, -9_000), point(130_000, 9_000)) == .doesNotFit)
    }
}

struct RowMathTests {
    private func offset(_ button: ClosedRange<Double>, viewport: Double = 300, content: Double = 900) -> Double {
        RowMath.offset(centring: button, viewport: viewport, content: content)
    }

    @Test func theFirstButtonStaysAtTheLeftEnd() {
        #expect(offset(0...100) == 0)
    }

    @Test func aMiddleButtonComesIntoTheMiddle() {
        #expect(offset(400...500) == 300)
    }

    @Test func theLastButtonStopsAtTheRightEnd() {
        #expect(offset(800...900) == 600)
    }

    @Test func aRowThatFitsNeverMoves() {
        #expect(offset(200...280, viewport: 700, content: 500) == 0)
    }

    private func marked(_ offset: Double, viewport: Double = 300, content: Double = 900) -> [Bool] {
        let hidden = RowMath.hidden(offset: offset, viewport: viewport, content: content)
        return [hidden.before, hidden.after]
    }

    @Test func onlyTheSideWithMoreBehindItIsMarked() {
        #expect(marked(0) == [false, true])
        #expect(marked(300) == [true, true])
        #expect(marked(600) == [true, false])
        #expect(marked(0, viewport: 700, content: 500) == [false, false])
    }
}

struct SubtitlePlaceTests {
    @Test(arguments: [false, true], [false, true])
    func anUprightScreenHasThemAtTheBottom(controls: Bool, chapters: Bool) {
        #expect(SubtitlePlace.of(compactHeight: false, controlsShown: controls, chaptersShown: chapters) == .bottom)
    }

    @Test func aPhoneHeldSidewaysHasThemAtTheTopOnlyWhileTheControlsShow() {
        #expect(SubtitlePlace.of(compactHeight: true, controlsShown: true, chaptersShown: false) == .top)
        #expect(SubtitlePlace.of(compactHeight: true, controlsShown: false, chaptersShown: false) == .bottom)
        #expect(SubtitlePlace.of(compactHeight: true, controlsShown: true, chaptersShown: true) == .bottom)
        #expect(SubtitlePlace.of(compactHeight: true, controlsShown: false, chaptersShown: true) == .bottom)
    }
}
