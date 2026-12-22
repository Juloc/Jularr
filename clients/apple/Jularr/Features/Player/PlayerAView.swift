import AVKit
import SwiftUI

/// Variant A: Apple's own player with its own controls; only two buttons of ours on top.
struct PlayerAView: View {
    @State private var model: PlayerModel
    @Environment(\.dismiss) private var dismiss

    init(title: Title) {
        _model = State(initialValue: PlayerModel(title: title))
    }

    var body: some View {
        SystemPlayer(player: model.player) { dismiss() }
            .ignoresSafeArea()
            .overlay(alignment: .bottomTrailing) {
                HStack(spacing: 10) {
                    Button(Texts.skipIntro) { model.seek(to: model.position + 85) }
                    Button(Texts.nextEpisode, systemImage: "forward.end.fill") { model.seek(to: 0) }
                }
                .buttonStyle(.glass)
                .controlSize(.large)
                .padding(.trailing, 24)
                .padding(.bottom, 96)
            }
            .background(.black)
            .environment(\.colorScheme, .dark)
            .onAppear { model.start() }
            .onDisappear { model.stop() }
    }
}

private struct SystemPlayer: UIViewControllerRepresentable {
    let player: AVPlayer
    let onClose: () -> Void

    func makeCoordinator() -> Coordinator { Coordinator(onClose: onClose) }

    func makeUIViewController(context: Context) -> AVPlayerViewController {
        let controller = AVPlayerViewController()
        controller.player = player
        controller.delegate = context.coordinator
        controller.allowsPictureInPicturePlayback = true
        controller.canStartPictureInPictureAutomaticallyFromInline = true
        controller.speeds = AVPlaybackSpeed.systemDefaultSpeeds
        return controller
    }

    func updateUIViewController(_ controller: AVPlayerViewController, context: Context) {}

    @MainActor
    final class Coordinator: NSObject, AVPlayerViewControllerDelegate {
        let onClose: () -> Void

        init(onClose: @escaping () -> Void) { self.onClose = onClose }

        nonisolated func playerViewController(_ playerViewController: AVPlayerViewController,
                                              willEndFullScreenPresentationWithAnimationCoordinator coordinator: any UIViewControllerTransitionCoordinator) {
            MainActor.assumeIsolated { onClose() }
        }
    }
}
