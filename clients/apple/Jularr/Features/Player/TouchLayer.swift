import SwiftUI

/// What the touches on the video do, and the small marks that answer them. It lies under the controls, so it
/// takes no touch from them.
struct TouchLayer: View {
    let model: PlayerModel
    @Binding var controls: Bool
    /// True while a tap that showed the controls may still become a double tap.
    @Binding var settling: Bool
    /// Closes what lies open over the video; a tap that did so does nothing else.
    let interrupt: () -> Bool
    let swipe: (_ startY: Double, _ height: Double, _ moveX: Double, _ moveY: Double) -> Void
    @State private var taps = TapCounter()
    /// A single tap waiting to see whether a second one follows.
    @State private var single: Task<Void, Never>?
    /// Seconds the taps added up to, while the mark shows.
    @State private var seeked: Int?
    @State private var markTask: Task<Void, Never>?

    var body: some View {
        ZStack {
            GestureLayer(actions: GestureLayer.Actions(
                tap: { x, width in tap(x, width) },
                hold: { model.holdFast($0) },
                pinch: { model.format = model.format.pinched($0) },
                swipe: swipe))
                .ignoresSafeArea()
            marks.allowsHitTesting(false)
        }
    }

    private var marks: some View {
        ZStack {
            if let seeked {
                mark(seeked > 0 ? "+\(seeked)" : "\u{2212}\(-seeked)")
                    .frame(maxWidth: .infinity, alignment: seeked > 0 ? .trailing : .leading)
                    .padding(.horizontal, 48)
            }
            if model.isHolding {
                mark("2×")
                    .frame(maxHeight: .infinity, alignment: .top)
                    .padding(.top, 64)
            }
        }
    }

    private func mark(_ text: String) -> some View {
        Text(verbatim: text)
            .font(.headline.monospacedDigit())
            .padding(.horizontal, 16)
            .padding(.vertical, 8)
            .glassEffect(.regular, in: Capsule())
    }

    /// The first tap was half of a double tap: controls it brought go again.
    private func takeBack() {
        single?.cancel()
        if settling { (controls, settling) = (false, false) }
    }

    private func tap(_ x: Double, _ width: Double) {
        if interrupt() {
            single?.cancel()
            return
        }
        let zone = TapCounter.Zone(x: x, width: width)
        switch taps.tap(zone, at: ProcessInfo.processInfo.systemUptime) {
        case .first:
            single?.cancel()
            // They come at once; only hiding waits, so a double tap does not take them away.
            let hides = controls && !settling
            if !hides { (controls, settling) = (true, true) }
            single = Task {
                do { try await Task.sleep(for: .seconds(TapCounter.firstWindow)) } catch { return }
                settling = false
                if hides { controls = false }
            }
        case .format:
            takeBack()
            model.format = model.format.doubleTapped
        case .seek(let step, let total):
            takeBack()
            guard model.duration > 0 else { return }
            model.seek(to: model.position + Double(step))
            seeked = total
            markTask?.cancel()
            markTask = Task {
                do { try await Task.sleep(for: .seconds(TapCounter.moreWindow)) } catch { return }
                seeked = nil
            }
        }
    }
}
