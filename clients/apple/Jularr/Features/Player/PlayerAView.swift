import AVKit
import SwiftUI

/// Variant A: Apple's own player, presented like Apple does it, with only two buttons of ours on top.
struct PlayerAView: View {
    @State private var model: PlayerModel
    @Environment(\.dismiss) private var dismiss

    init(title: Title) {
        _model = State(initialValue: PlayerModel(title: title))
    }

    var body: some View {
        SystemPlayer(model: model) {
            model.stop()
            dismiss()
        }
        .ignoresSafeArea()
        .background(.black)
    }
}

/// AVKit has no public place for own buttons on iOS (`contentOverlayView` takes no touches, `contextualActions`
/// is for TV), so they sit in a view on the player's view and do not fade with the system's controls. They are
/// stacked high enough to leave the system's own buttons above the time bar free.
private struct PlayerExtras: View {
    let model: PlayerModel

    var body: some View {
        VStack(alignment: .trailing, spacing: 8) {
            Button(Texts.skipIntro) { model.seek(to: model.position + 85) }
            Button(Texts.nextEpisode, systemImage: "forward.end.fill") { model.seek(to: 0) }
        }
        .buttonStyle(.glass)
        .controlSize(.large)
        .tint(.white)
        .environment(\.colorScheme, .dark)
        .overlay(alignment: .topLeading) { ImageStatus() }
    }
}

private struct SystemPlayer: UIViewControllerRepresentable {
    let model: PlayerModel
    let onClose: () -> Void

    func makeUIViewController(context: Context) -> Host { Host(model: model, onClose: onClose) }

    func updateUIViewController(_ controller: Host, context: Context) {}

    /// Presents the player full screen, which gives it Apple's close button; coming back means it was closed.
    final class Host: UIViewController, AVPlayerViewControllerDelegate {
        private let model: PlayerModel
        private let onClose: () -> Void
        private var shown = false

        init(model: PlayerModel, onClose: @escaping () -> Void) {
            self.model = model
            self.onClose = onClose
            super.init(nibName: nil, bundle: nil)
        }

        @available(*, unavailable)
        required init?(coder: NSCoder) { fatalError("not used") }

        override func viewDidAppear(_ animated: Bool) {
            super.viewDidAppear(animated)
            if shown {
                onClose()
                return
            }
            shown = true
            let player = AVPlayerViewController()
            player.player = model.player
            player.delegate = self
            player.allowsPictureInPicturePlayback = true
            player.speeds = AVPlaybackSpeed.systemDefaultSpeeds
            present(player, animated: false) { [model] in
                Self.addExtras(to: player, model: model)
                model.start()
            }
        }

        private static func addExtras(to player: AVPlayerViewController, model: PlayerModel) {
            let extras = UIHostingController(rootView: PlayerExtras(model: model))
            extras.sizingOptions = .intrinsicContentSize
            extras.view.backgroundColor = .clear
            extras.view.translatesAutoresizingMaskIntoConstraints = false
            player.addChild(extras)
            player.view.addSubview(extras.view)
            NSLayoutConstraint.activate([
                extras.view.trailingAnchor.constraint(equalTo: player.view.safeAreaLayoutGuide.trailingAnchor, constant: -16),
                extras.view.bottomAnchor.constraint(equalTo: player.view.safeAreaLayoutGuide.bottomAnchor, constant: -112),
            ])
            extras.didMove(toParent: player)
        }

        /// Picture in Picture keeps the player, so closing it later still comes back here.
        nonisolated func playerViewControllerShouldAutomaticallyDismissAtPictureInPictureStart(
            _ playerViewController: AVPlayerViewController) -> Bool {
            false
        }
    }
}
