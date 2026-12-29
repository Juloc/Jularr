import SwiftUI
import UIKit

/// The video's touches. UIKit's recognizers, because they tell a hold, a pinch and a swipe apart reliably.
struct GestureLayer: UIViewRepresentable {
    struct Actions {
        var tap: (_ x: Double, _ width: Double) -> Void
        var hold: (Bool) -> Void
        var pinch: (_ scale: Double) -> Void
        /// A finger moved and lifted: where it started and how far it went.
        var swipe: (_ startY: Double, _ height: Double, _ moveX: Double, _ moveY: Double) -> Void
    }

    let actions: Actions

    @MainActor
    final class Coordinator: NSObject {
        var actions: Actions

        init(actions: Actions) { self.actions = actions }

        @objc func tapped(_ recognizer: UITapGestureRecognizer) {
            guard let view = recognizer.view else { return }
            actions.tap(Double(recognizer.location(in: view).x), Double(view.bounds.width))
        }

        @objc func held(_ recognizer: UILongPressGestureRecognizer) {
            switch recognizer.state {
            case .began: actions.hold(true)
            case .ended, .cancelled, .failed: actions.hold(false)
            default: break
            }
        }

        @objc func pinched(_ recognizer: UIPinchGestureRecognizer) {
            if recognizer.state == .ended { actions.pinch(Double(recognizer.scale)) }
        }

        @objc func panned(_ recognizer: UIPanGestureRecognizer) {
            guard recognizer.state == .ended, let view = recognizer.view else { return }
            let move = recognizer.translation(in: view)
            let start = Double(recognizer.location(in: view).y - move.y)
            actions.swipe(start, Double(view.bounds.height), Double(move.x), Double(move.y))
        }
    }

    func makeCoordinator() -> Coordinator { Coordinator(actions: actions) }

    func makeUIView(context: Context) -> UIView {
        let view = UIView()
        view.isMultipleTouchEnabled = true
        let coordinator = context.coordinator
        view.addGestureRecognizer(UITapGestureRecognizer(target: coordinator, action: #selector(Coordinator.tapped(_:))))
        let hold = UILongPressGestureRecognizer(target: coordinator, action: #selector(Coordinator.held(_:)))
        hold.minimumPressDuration = 0.4
        view.addGestureRecognizer(hold)
        view.addGestureRecognizer(UIPinchGestureRecognizer(target: coordinator, action: #selector(Coordinator.pinched(_:))))
        let pan = UIPanGestureRecognizer(target: coordinator, action: #selector(Coordinator.panned(_:)))
        pan.maximumNumberOfTouches = 1
        view.addGestureRecognizer(pan)
        return view
    }

    func updateUIView(_ view: UIView, context: Context) {
        context.coordinator.actions = actions
    }
}
