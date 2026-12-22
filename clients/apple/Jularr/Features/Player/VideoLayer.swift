import AVKit
import SwiftUI

@MainActor
final class PictureInPicture {
    fileprivate var controller: AVPictureInPictureController?
    func start() { controller?.startPictureInPicture() }
}

struct VideoLayer: UIViewRepresentable {
    let player: AVPlayer
    let pictureInPicture: PictureInPicture

    final class LayerView: UIView {
        override static var layerClass: AnyClass { AVPlayerLayer.self }
        var playerLayer: AVPlayerLayer { layer as! AVPlayerLayer }
    }

    func makeUIView(context: Context) -> LayerView {
        let view = LayerView()
        view.playerLayer.player = player
        pictureInPicture.controller = AVPictureInPictureController(playerLayer: view.playerLayer)
        return view
    }

    func updateUIView(_ view: LayerView, context: Context) {}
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
