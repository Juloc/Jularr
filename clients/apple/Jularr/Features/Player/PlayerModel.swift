import AVFoundation
import SwiftUI

/// One player for both variants. Demo data plays Apple's public HLS example stream.
@MainActor @Observable
final class PlayerModel {
    static let stream = URL(string: "https://devstreaming-cdn.apple.com/videos/streaming/examples/img_bipbop_adv_example_fmp4/master.m3u8")!
    private static let startAt = 252.0

    let player: AVPlayer
    var position = PlayerModel.startAt
    var duration = 600.0
    var playing = true
    @ObservationIgnored private var observer: Any?
    @ObservationIgnored private var waiting = false

    init(title: Title) {
        let item = AVPlayerItem(url: Self.stream)
        item.externalMetadata = [
            Self.metadata(.commonIdentifierTitle, title.name),
            Self.metadata(.iTunesMetadataTrackSubTitle, title.resume?.label ?? String(title.year)),
        ]
        player = AVPlayer(playerItem: item)
    }

    func start() {
        guard observer == nil else { return }
        waiting = true
        LoadCounter.shared.pending += 1
        try? AVAudioSession.sharedInstance().setCategory(.playback, mode: .moviePlayback)
        try? AVAudioSession.sharedInstance().setActive(true)
        player.seek(to: CMTime(seconds: Self.startAt, preferredTimescale: 600))
        observer = player.addPeriodicTimeObserver(forInterval: CMTime(seconds: 0.5, preferredTimescale: 600), queue: .main) { [weak self] time in
            MainActor.assumeIsolated { self?.tick(time.seconds) }
        }
        player.play()
    }

    func stop() {
        if let observer { player.removeTimeObserver(observer) }
        observer = nil
        player.pause()
        ready()
    }

    func toggle() {
        playing.toggle()
        if playing { player.play() } else { player.pause() }
    }

    func seek(to seconds: Double) {
        position = min(max(0, seconds), duration)
        player.seek(to: CMTime(seconds: position, preferredTimescale: 600))
    }

    private func tick(_ seconds: Double) {
        position = seconds
        if let total = player.currentItem?.duration.seconds, total.isFinite, total > 0 { duration = total }
        if player.timeControlStatus == .playing, seconds > Self.startAt + 0.5 { ready() }
    }

    private func ready() {
        guard waiting else { return }
        waiting = false
        LoadCounter.shared.pending -= 1
    }

    private static func metadata(_ identifier: AVMetadataIdentifier, _ value: String) -> AVMetadataItem {
        let item = AVMutableMetadataItem()
        item.identifier = identifier
        item.value = value as NSString
        item.extendedLanguageTag = "und"
        return item
    }
}
