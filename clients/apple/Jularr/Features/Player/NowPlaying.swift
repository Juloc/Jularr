import MediaPlayer
import UIKit

/// The lock screen and Control Center: what plays, and their buttons.
@MainActor
final class NowPlaying {
    private var targets: [(command: MPRemoteCommand, target: Any)] = []
    private var sent: NowPlayingState?
    private var sentAt = ContinuousClock.now
    private var picture: MPMediaItemArtwork?

    func attach(_ model: PlayerModel) {
        let center = MPRemoteCommandCenter.shared()
        center.skipForwardCommand.preferredIntervals = [NSNumber(value: TapCounter.forwardSeconds)]
        center.skipBackwardCommand.preferredIntervals = [NSNumber(value: TapCounter.backSeconds)]
        on(center.playCommand, model) { model, _ in model.play() }
        on(center.pauseCommand, model) { model, _ in model.pause() }
        on(center.togglePlayPauseCommand, model) { model, _ in model.toggle() }
        on(center.skipForwardCommand, model) { model, _ in model.seek(to: model.position + Double(TapCounter.forwardSeconds)) }
        on(center.skipBackwardCommand, model) { model, _ in model.seek(to: model.position - Double(TapCounter.backSeconds)) }
        on(center.changePlaybackPositionCommand, model) { model, time in model.seek(to: time) }
        on(center.nextTrackCommand, model) { model, _ in model.playNext() }
        center.nextTrackCommand.isEnabled = false
    }

    /// The system may call from any thread.
    private func on(_ command: MPRemoteCommand, _ model: PlayerModel,
                    _ action: @escaping @MainActor @Sendable (PlayerModel, Double) -> Void) {
        command.isEnabled = true
        let target = command.addTarget { @Sendable [weak model] event in
            let time = (event as? MPChangePlaybackPositionCommandEvent)?.positionTime ?? 0
            Task { @MainActor [weak model] in
                if let model { action(model, time) }
            }
            return .success
        }
        targets.append((command, target))
    }

    func setPicture(_ image: UIImage) {
        picture = NowPlaying.artwork(image)
        sent = nil
    }

    /// Outside the main actor, because the system asks for the picture on its own queue.
    private nonisolated static func artwork(_ image: UIImage) -> MPMediaItemArtwork {
        MPMediaItemArtwork(boundsSize: image.size) { @Sendable _ in image }
    }

    func show(_ state: NowPlayingState) {
        let now = ContinuousClock.now
        if let sent, !sent.isOutdated(by: state, after: (now - sentAt) / .seconds(1)) { return }
        (sent, sentAt) = (state, now)
        var info: [String: Any] = [
            MPMediaItemPropertyTitle: state.title,
            MPMediaItemPropertyArtist: state.line,
            MPMediaItemPropertyPlaybackDuration: state.duration,
            MPNowPlayingInfoPropertyElapsedPlaybackTime: state.position,
            MPNowPlayingInfoPropertyPlaybackRate: state.rate
        ]
        if let picture { info[MPMediaItemPropertyArtwork] = picture }
        MPNowPlayingInfoCenter.default().nowPlayingInfo = info
        MPRemoteCommandCenter.shared().nextTrackCommand.isEnabled = state.hasNext
    }

    func detach() {
        for entry in targets { entry.command.removeTarget(entry.target) }
        targets = []
        sent = nil
        picture = nil
        MPNowPlayingInfoCenter.default().nowPlayingInfo = nil
    }
}
