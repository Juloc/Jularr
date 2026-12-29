import Foundation
import Synchronization
import Testing
@testable import Jularr

/// Holds a start back until told to let it answer.
private actor StartGate {
    private var waiting: CheckedContinuation<Void, Never>?
    private var isOpen = false
    private(set) var isAsked = false

    func wait() async {
        isAsked = true
        if !isOpen { await withCheckedContinuation { waiting = $0 } }
    }

    func open() {
        isOpen = true
        waiting?.resume()
        waiting = nil
    }
}

private final class Calls: Sendable {
    let starts = Mutex<[[String]]>([])
    let reports = Mutex<[(session: String, progress: PlaybackProgress)]>([])

    var ended: [String] { reports.withLock { $0.filter(\.progress.isEnded).map(\.session) } }
}

private struct FakePlayback: PlaybackSource {
    let calls = Calls()
    var isDirect = false
    var signsDirect = true
    /// How many starts find the disk asleep.
    var waking = 0
    var gate: StartGate?
    var reportFailure: APIError?
    private let demo = DemoPlayback()

    var memoryKey: String { "fake" }

    func start(_ asset: Int64, _ request: StartRequest) async throws -> PlaybackPlan {
        let containers = request.containers
        let number = calls.starts.withLock { starts -> Int in
            starts.append(containers)
            return starts.count
        }
        await gate?.wait()
        if number <= waking { throw APIError.server(status: 503, code: "storage_waking") }
        return PlaybackPlan(sessionID: "s\(number)", isDirect: isDirect && containers.contains("mp4"), resumeMs: 1000)
    }

    func address(of plan: PlaybackPlan) async throws -> URL {
        if plan.isDirect && !signsDirect { throw APIError.notFound }
        return DemoPlayback.stream
    }

    func report(_ session: String, _ progress: PlaybackProgress) async throws {
        calls.reports.withLock { $0.append((session, progress)) }
        if let reportFailure { throw reportFailure }
    }

    func asset(for title: Title) async throws -> Int64 { 1 }
    func item(_ asset: Int64) async throws -> PlaybackItem { try await demo.item(asset) }
    func tracks(_ asset: Int64) async throws -> PlaybackTracks { try await demo.tracks(asset) }
    func markers(_ asset: Int64) async throws -> [PlaybackMarker] { [] }
    func chapters(_ asset: Int64) async throws -> [PlaybackChapter] { [] }
    func preview(_ asset: Int64) async -> PlaybackPreview { .none }
    func sheet(_ asset: Int64, _ number: Int) async throws -> Data { throw APIError.notFound }
    func subtitle(_ asset: Int64, key: String, atMs position: Int64) async throws -> SubtitleText { SubtitleText(vtt: "") }
    func chooseSubtitle(_ asset: Int64, key: String?, second: String?) async throws {}
    func preferences() async throws -> PlaybackPreferences { PlaybackPreferences() }
    func savePreferences(_ preferences: PlaybackPreferences) async throws {}
    func saveSpeed(_ speed: Double) async throws {}
    func facts(_ session: String) async throws -> PlaybackFacts { PlaybackFacts(playbackModeTypeId: 1) }
    func resetAudioSync(_ asset: Int64) async throws {}
    func saveSubtitleSync(_ asset: Int64, key: String, offsetMs: Int64, tempo: Double) async throws {}
    func resetSubtitleSync(_ asset: Int64, key: String) async throws {}
}

@MainActor
struct PlaybackSessionTests {
    private func sessions(_ source: FakePlayback, _ memory: PlaybackMemory = PlaybackMemory()) -> PlaybackSessions {
        PlaybackSessions(source: source, memory: memory, pause: { _ in })
    }

    @Test func aServerWithoutDirectAddressGetsHlsAndIsRemembered() async throws {
        var source = FakePlayback()
        source.isDirect = true
        source.signsDirect = false
        let memory = PlaybackMemory()
        let player = sessions(source, memory)
        let opened = try await player.open(7, StartRequest())
        #expect(opened?.plan.sessionID == "s2")
        #expect(source.calls.ended == ["s1"])
        _ = try await sessions(source, memory).open(8, StartRequest())
        #expect(source.calls.starts.withLock { $0 } == [["mp4", "hls", "hls-fmp4"], ["hls"], ["hls"]])
    }

    @Test func aFileThatFailedIsConvertedFromThenOn() async throws {
        let source = FakePlayback()
        let memory = PlaybackMemory()
        sessions(source, memory).convert(7)
        _ = try await sessions(source, memory).open(7, StartRequest())
        _ = try await sessions(source, memory).open(8, StartRequest())
        #expect(source.calls.starts.withLock { $0 } == [["hls"], ["mp4", "hls", "hls-fmp4"]])
    }

    @Test func everySessionIsEndedExactlyOnce() async throws {
        let source = FakePlayback()
        let player = sessions(source)
        _ = try await player.open(7, StartRequest())
        _ = try await player.open(7, StartRequest())
        await player.end()
        await player.close()
        #expect(source.calls.ended == ["s1", "s2"])
    }

    @Test func aStartAnsweringAfterCloseIsEndedAndNotPlayed() async throws {
        var source = FakePlayback()
        let gate = StartGate()
        source.gate = gate
        let player = sessions(source)
        let start = Task { try await player.open(7, StartRequest()) }
        while await !gate.isAsked { await Task.yield() }
        await player.close()
        await gate.open()
        #expect(try await start.value == nil)
        #expect(player.current == nil)
        #expect(source.calls.ended == ["s1"])
    }

    @Test func aSleepingDiskIsTriedAgain() async throws {
        var source = FakePlayback()
        source.waking = 2
        var attempts: [Int] = []
        let opened = try await sessions(source).open(7, StartRequest()) { attempt, _ in attempts.append(attempt) }
        #expect(opened?.plan.sessionID == "s3")
        #expect(attempts == [1, 2])
    }

    @Test func aDiskThatStaysAsleepFails() async {
        var source = FakePlayback()
        source.waking = 100
        let player = sessions(source)
        await #expect(throws: APIError.server(status: 503, code: "storage_waking")) {
            _ = try await player.open(7, StartRequest())
        }
        #expect(source.calls.starts.withLock { $0.count } == PlaybackRules.storageAttempts)
        #expect(source.calls.ended.isEmpty)
    }

    @Test func progressCarriesThePlaceAndCompletionOnlyAtTheEnd() async throws {
        let source = FakePlayback()
        let player = sessions(source)
        _ = try await player.open(7, StartRequest())
        player.update(positionMs: 5000, durationMs: 9000)
        #expect(await player.report() == .sent)
        await player.close(completed: true)
        let sent = source.calls.reports.withLock { $0.map(\.progress) }
        #expect(sent == [PlaybackProgress(positionMs: 5000, durationMs: 9000, isEnded: false, isCompleted: false),
                         PlaybackProgress(positionMs: 5000, durationMs: 9000, isEnded: true, isCompleted: true)])
    }

    @Test func aSessionTheServerNoLongerHasIsReportedLost() async throws {
        var source = FakePlayback()
        source.reportFailure = .notFound
        let player = sessions(source)
        _ = try await player.open(7, StartRequest())
        #expect(await player.report() == .lost)
    }
}

struct PlaybackRuleTests {
    @Test func anUnknownLengthIsSentAsNull() throws {
        let progress = PlaybackProgress(positionMs: 1, durationMs: nil, isEnded: false, isCompleted: false)
        let body = String(decoding: try JSONEncoder().encode(progress), as: UTF8.self)
        #expect(body.contains("\"durationMs\":null"))
    }

    @Test func completionAsTheTVCountsIt() {
        #expect(PlaybackRules.isCompleted(ended: true, nextFromCard: false))
        #expect(PlaybackRules.isCompleted(ended: false, nextFromCard: true))
        #expect(!PlaybackRules.isCompleted(ended: false, nextFromCard: false))
    }

    @Test func aFailedFileIsConvertedOnceAndALostSessionRestartedTwiceAMinute() {
        var budget = PlaybackRules.RestartBudget()
        let now = Date(timeIntervalSince1970: 1000)
        func step(lost: Bool, network: Bool = false, converted: Bool = false, after: TimeInterval = 0) -> PlaybackRules.FailureStep {
            PlaybackRules.afterFailure(lost: lost, network: network, converted: converted, budget: &budget,
                                       at: now.addingTimeInterval(after))
        }
        #expect(step(lost: false) == .convert)
        #expect(step(lost: false, converted: true) == .fail)
        #expect(step(lost: false, network: true) == .fail)
        #expect(step(lost: true) == .restart)
        #expect(step(lost: true) == .restart)
        #expect(step(lost: true) == .fail)
        #expect(step(lost: true, after: 61) == .restart)
    }

    @Test func skippingFollowsThePreferences() {
        let markers = [PlaybackMarker(kind: .intro, startMs: 1000, endMs: 2000),
                       PlaybackMarker(kind: .credits, startMs: 8000, endMs: 9000)]
        var preferences = PlaybackPreferences()
        preferences.introSkip = .automatic
        preferences.outroSkip = .off
        #expect(PlaybackRules.marker(at: 1500, in: markers, preferences)?.mode == .automatic)
        #expect(PlaybackRules.marker(at: 2000, in: markers, preferences) == nil)
        #expect(PlaybackRules.marker(at: 8500, in: markers, preferences) == nil)
        #expect(PlaybackRules.creditsStart(markers, preferences) == nil)
        preferences.outroSkip = .button
        #expect(PlaybackRules.creditsStart(markers, preferences) == 8000)
    }

    @Test func theNextEpisodeIsOfferedFromTheCreditsOrTheEnd() {
        func due(_ position: Int64, ended: Bool = false, dismissed: Bool = false, hasNext: Bool = true) -> Bool {
            PlaybackRules.nextCardDue(hasNext: hasNext, ended: ended, creditsStartMs: 8000, positionMs: position,
                                      dismissed: dismissed)
        }
        #expect(!due(7000))
        #expect(due(8000))
        #expect(!due(8500, dismissed: true))
        #expect(due(9000, ended: true, dismissed: true))
        #expect(!due(9000, ended: true, hasNext: false))
    }

    @Test func countedChapterNamesAreNotTheirOwn() {
        #expect(PlaybackRules.ownChapterName("Chapter 3") == nil)
        #expect(PlaybackRules.ownChapterName("07") == nil)
        #expect(PlaybackRules.ownChapterName("Ankunft") == "Ankunft")
    }

    @Test func subtitleLinesLoseTagsAndPositions() {
        let file = "\u{FEFF}WEBVTT\r\n\r\n1\r\n00:01.000 --> 00:04.000 line:10% align:start\r\n<i>Hallo</i> &amp; tschüss\r\n\r\n"
            + "NOTE nichts\r\n\r\n01:00:02.500 --> 01:00:03.000\r\nSpäter\r\n"
        #expect(WebVTT.parse(file) == [SubtitleCue(startMs: 1000, endMs: 4000, text: "Hallo & tschüss"),
                                       SubtitleCue(startMs: 3_602_500, endMs: 3_603_000, text: "Später")])
    }

    @Test func overlappingCuesShowTogether() {
        let cues = [SubtitleCue(startMs: 0, endMs: 5000, text: "A"), SubtitleCue(startMs: 2000, endMs: 3000, text: "B")]
        #expect(WebVTT.text(in: cues, atMs: 1000) == "A")
        #expect(WebVTT.text(in: cues, atMs: 2500) == "A\nB")
        #expect(WebVTT.text(in: cues, atMs: 5000) == nil)
    }

    @Test func aSubtitleWindowIsReadOnBeforeItRunsOut() {
        let window = SubtitleWindow(askedAtMs: 130_000, untilMs: 480_000)
        #expect(window.fromMs == 90_000)
        #expect(!window.needsReload(atMs: 200_000))
        #expect(window.needsReload(atMs: 470_000))
        #expect(window.needsReload(atMs: 10_000))
    }

    @Test func thePreviewTileOfAPosition() {
        let sheets = Trickplay(intervalSeconds: 10, frames: 30, columns: 5, rows: 5, tileWidth: 160, tileHeight: 90)
        #expect(sheets.tile(atMs: 0) == Trickplay.Tile(sheet: 1, x: 0, y: 0))
        #expect(sheets.tile(atMs: 70_000) == Trickplay.Tile(sheet: 1, x: 320, y: 90))
        #expect(sheets.tile(atMs: 260_000) == Trickplay.Tile(sheet: 2, x: 160, y: 0))
        #expect(sheets.tile(atMs: 9_000_000) == Trickplay.Tile(sheet: 2, x: 640, y: 0))
    }
}

struct PlayerSettingRuleTests {
    @Test func theSoundMovesInStepsAndStaysInTheServersRange() {
        #expect(AudioSync().shifted(1).offsetMs == 50)
        #expect(AudioSync(offsetMs: 0, tempo: 0.96).shifted(-1) == AudioSync(offsetMs: -50, tempo: 0.96))
        #expect(AudioSync(offsetMs: 9980).shifted(1).offsetMs == 10_000)
        #expect(AudioSync(offsetMs: -10_000).shifted(-1).offsetMs == -10_000)
        #expect(AudioSync.presets == [1, 0.95904, 1.04271, 1.04167, 0.96])
        #expect(AudioSync().isNeutral && !AudioSync(tempo: 0.96).isNeutral)
    }

    @Test func aSubtitleShiftMovesTheTrackAgainstTheVideo() {
        #expect(SubtitleShift.moved(0, -1) == -100)
        #expect(SubtitleShift.moved(600_000, 1) == 600_000)
        var track = PlaybackTrack(key: "s4")
        track.offsetMs = 500
        #expect(track.time(atVideoMs: 2000) == 1500)
        #expect(track.time(atVideoMs: 100) == 0)
        #expect(ShiftText.milliseconds(150) == "+150 ms")
        #expect(ShiftText.milliseconds(-50) == "\u{2212}50 ms")
        #expect(ShiftText.milliseconds(0) == "0 ms")
    }

    @Test func tapsAddUp() {
        var taps = TapCounter()
        let touches: [(TapCounter.Zone, Double)] = [(.right, 1), (.right, 1.2), (.right, 1.7), (.right, 3), (.left, 3.1),
                                                    (.left, 3.2), (.middle, 5), (.middle, 5.2), (.middle, 5.3)]
        var outcomes: [TapCounter.Outcome] = []
        for (zone, time) in touches { outcomes.append(taps.tap(zone, at: time)) }
        #expect(outcomes == [.first, .seek(step: 30, total: 30), .seek(step: 30, total: 60), .first, .first,
                             .seek(step: -10, total: -10), .first, .format, .first])
        #expect(TapCounter.Zone(x: 10, width: 300) == .left)
        #expect(TapCounter.Zone(x: 150, width: 300) == .middle)
        #expect(TapCounter.Zone(x: 290, width: 300) == .right)
    }

    @Test func theSecondLineIsAnotherTrackBesideAFirst() {
        let tracks = [PlaybackTrack(key: "s4"), PlaybackTrack(key: "s5")]
        #expect(SecondSubtitle.offered(tracks, first: "s4").map(\.key) == ["s5"])
        #expect(SecondSubtitle.offered(tracks, first: nil).isEmpty)
        #expect(SecondSubtitle.kept("s5", first: "s4") == "s5")
        #expect(SecondSubtitle.kept("s5", first: "s5") == nil)
        #expect(SecondSubtitle.kept("s5", first: nil) == nil)
    }

    @Test func savedPreferencesCarryEveryFieldAndNullForNoLanguage() throws {
        let stored = #"{"audioLanguage":null,"subtitleLanguage":"de","subtitleModeTypeId":3,"speed":1.25,"autoplayNext":true,"#
            + #""introSkipModeTypeId":3,"outroSkipModeTypeId":1,"autoplayPreviews":false,"keepScreenOn":false,"#
            + #""secondSubtitleLanguage":"en","profileLanguage":"de","deviceQuality":1}"#
        var preferences = try JSONDecoder().decode(PlaybackPreferences.self, from: Data(stored.utf8))
        preferences.introSkip = .button
        let data = try JSONEncoder().encode(preferences)
        let body = try #require(try JSONSerialization.jsonObject(with: data) as? [String: Any])
        #expect(body.count == 10)
        #expect(body["audioLanguage"] is NSNull)
        #expect(body["subtitleLanguage"] as? String == "de")
        #expect(body["subtitleModeTypeId"] as? Int == 3)
        #expect(body["speed"] as? Double == 1.25)
        #expect(body["introSkipModeTypeId"] as? Int == 2)
        #expect(body["outroSkipModeTypeId"] as? Int == 1)
        #expect(body["autoplayPreviews"] as? Bool == false)
        #expect(body["secondSubtitleLanguage"] as? String == "en")
    }

    @Test func qualityFormatAndSpeeds() {
        #expect(PictureQuality.automatic.requested == nil)
        #expect(PictureQuality.saver.requested == 4)
        #expect(VideoFormat.stretch.doubleTapped == .fit)
        #expect(VideoFormat.fit.doubleTapped == .zoom)
        #expect(VideoFormat.stretch.pinched(1.5) == .zoom)
        #expect(VideoFormat.zoom.pinched(0.5) == .fit)
        #expect(VideoFormat.zoom.pinched(1) == .zoom)
        #expect(PlayerSpeeds.offered(current: 1) == [0.75, 1, 1.25, 1.5, 2])
        #expect(PlayerSpeeds.offered(current: 0.5).first == 0.5)
    }

    @Test func theLockScreenIsToldOnlyNews() {
        let sent = NowPlayingState(title: "A", line: "", duration: 600, position: 100, rate: 1, hasNext: false)
        var later = sent
        later.position = 105
        #expect(!sent.isOutdated(by: later, after: 5))
        #expect(sent.isOutdated(by: later, after: 1))
        later.rate = 0
        #expect(sent.isOutdated(by: later, after: 5))
    }
}

extension ServerStubTests {
    @Test func aSubtitleShiftIsSavedForItsTrack() async throws {
        let source = ServerPlayback(client: ServerStub.client([
            "/api/v1/playback/assets/7/subtitles/s4/sync": .init(body: #"{"success":true}"#)
        ]))
        try await source.saveSubtitleSync(7, key: "s4", offsetMs: -200, tempo: 1)
        let sent = try #require(ServerStub.sent.withLock { $0.first })
        #expect(sent.method == "PUT")
        let body = try #require(try JSONSerialization.jsonObject(with: Data(sent.body.utf8)) as? [String: Any])
        #expect(body["offsetMs"] as? Int == -200)
        #expect(body["tempo"] as? Double == 1)
    }

    @Test func theStartCarriesQualityAndSoundShift() async throws {
        let source = ServerPlayback(client: ServerStub.client(["/api/v1/playback/assets/7/sessions": .init(body: Self.plan)]))
        _ = try await source.start(7, StartRequest(quality: 4, audioOffsetMs: 150, audioTempo: 0.95904))
        let sent = try #require(ServerStub.sent.withLock { $0.first })
        let body = try #require(try JSONSerialization.jsonObject(with: Data(sent.body.utf8)) as? [String: Any])
        #expect(body["quality"] as? Int == 4)
        #expect(body["audioOffsetMs"] as? Int == 150)
        #expect(body["audioTempo"] as? Double == 0.95904)
    }

    private static var plan: String {
        #"{"playbackSessionId":"11111111-1111-1111-1111-111111111111","playbackModeTypeId":1,"resumePositionMs":5000,"durationMs":60000}"#
    }

    @Test func theStartNamesWhatTheDevicePlays() async throws {
        let source = ServerPlayback(client: ServerStub.client(["/api/v1/playback/assets/7/sessions": .init(body: Self.plan)]))
        let plan = try await source.start(7, StartRequest(maxAudioChannels: StartRequest.channels(output: 6)))
        #expect(plan.isDirect && plan.resumeMs == 5000 && plan.durationMs == 60000)
        let sent = try #require(ServerStub.sent.withLock { $0.first })
        #expect(sent.method == "POST")
        let body = try #require(try JSONSerialization.jsonObject(with: Data(sent.body.utf8)) as? [String: Any])
        #expect(body["containers"] as? [String] == ["mp4", "hls", "hls-fmp4"])
        #expect(body["videoCodecs"] as? [String] == ["h264", "hevc"])
        #expect(body["audioCodecs"] as? [String] == ["aac", "mp3", "ac3", "eac3"])
        #expect(body["maxAudioChannels"] as? Int == 6)
        #expect(body["audioStreamIndex"] == nil)
    }

    @Test func thePlayerGetsTheSignedAddressWithoutTheToken() async throws {
        let id = "11111111-1111-1111-1111-111111111111"
        let source = ServerPlayback(client: ServerStub.client([
            "/api/v1/playback/sessions/\(id)/cast": .init(body: #"{"url":"/api/v1/cast/signed/stream"}"#)
        ]))
        let url = try await source.address(of: PlaybackPlan(sessionID: id, isDirect: true, resumeMs: 0))
        #expect(url.absoluteString == "https://jularr.example.com/api/v1/cast/signed/stream")
        let sent = ServerStub.sent.withLock { $0 }
        #expect(sent.map(\.url) == ["https://jularr.example.com/api/v1/playback/sessions/\(id)/cast"])
        #expect(!url.absoluteString.contains("test-token"))
        #expect(sent.first?.authorization == "Bearer test-token")
    }

    @Test func anAddressOnAnotherHostIsRefused() async {
        let source = ServerPlayback(client: ServerStub.client([
            "/api/v1/playback/sessions/a/cast": .init(body: #"{"url":"https://other.example.com/x"}"#)
        ]))
        await #expect(throws: APIError.invalidResponse) {
            _ = try await source.address(of: PlaybackPlan(sessionID: "a", isDirect: false, resumeMs: 0))
        }
    }
}
