import AVKit
import SwiftUI

@MainActor
final class PictureInPicture {
    fileprivate var controller: AVPictureInPictureController?
    func start() { controller?.startPictureInPicture() }

    /// Brings the video back from the small window.
    func stop() {
        if controller?.isPictureInPictureActive == true { controller?.stopPictureInPicture() }
    }
}

struct VideoLayer: UIViewRepresentable {
    let player: AVPlayer
    let pictureInPicture: PictureInPicture
    var format = VideoFormat.fit

    final class LayerView: UIView {
        override static var layerClass: AnyClass { AVPlayerLayer.self }
        var playerLayer: AVPlayerLayer { layer as! AVPlayerLayer }
    }

    func makeUIView(context: Context) -> LayerView {
        let view = LayerView()
        view.playerLayer.player = player
        let controller = AVPictureInPictureController(playerLayer: view.playerLayer)
        // Leaving the app while the video plays moves it into the small window.
        controller?.canStartPictureInPictureAutomaticallyFromInline = true
        pictureInPicture.controller = controller
        return view
    }

    func updateUIView(_ view: LayerView, context: Context) {
        view.playerLayer.videoGravity = switch format {
        case .fit: .resizeAspect
        case .zoom: .resizeAspectFill
        case .stretch: .resize
        }
    }
}

/// Apple's AirPlay button.
struct RoutePicker: UIViewRepresentable {
    func makeUIView(context: Context) -> AVRoutePickerView {
        let view = AVRoutePickerView()
        view.tintColor = .white
        view.activeTintColor = .white
        view.prioritizesVideoDevices = true
        return view
    }

    func updateUIView(_ view: AVRoutePickerView, context: Context) {}
}
