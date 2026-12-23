import SwiftUI

/// What the touches on the video do, and the small marks that answer them. It lies under the controls, so it
/// takes no touch from them.
struct TouchLayer: View {
    let model: PlayerModel
    let toggleControls: () -> Void
    let close: () -> Void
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
                swipeDown: close))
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

    private func tap(_ x: Double, _ width: Double) {
        let zone = TapCounter.Zone(x: x, width: width)
        switch taps.tap(zone, at: ProcessInfo.processInfo.systemUptime) {
        case .wait:
            single = Task {
                do { try await Task.sleep(for: .seconds(TapCounter.firstWindow)) } catch { return }
                toggleControls()
            }
        case .format:
            single?.cancel()
            model.format = model.format.doubleTapped
        case .seek(let step, let total):
            single?.cancel()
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
