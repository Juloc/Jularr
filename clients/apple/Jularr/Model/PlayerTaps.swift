/// Tells single, double and further taps apart. A single tap is acted on only after `firstWindow`, so a double
/// tap never shows and hides the controls first.
struct TapCounter: Sendable, Equatable {
    enum Zone: Sendable {
        case left, middle, right

        init(x: Double, width: Double) {
            self = x < width / 3 ? .left : x > width * 2 / 3 ? .right : .middle
        }
    }

    enum Outcome: Equatable {
        /// Maybe a single tap: act when `firstWindow` passed without another one.
        case wait
        case format
        /// Seek by `step` seconds; `total` is what these taps added up to.
        case seek(step: Int, total: Int)
    }

    /// Seconds in which a second tap belongs to the first.
    static let firstWindow = 0.3
    /// Seconds in which more taps add to a double tap.
    static let moreWindow = 0.6
    static let seekSeconds = 10

    private var zone = Zone.middle
    private var count = 0
    private var last = 0.0

    mutating func tap(_ tapped: Zone, at time: Double) -> Outcome {
        let window = count > 1 ? TapCounter.moreWindow : TapCounter.firstWindow
        count = count > 0 && tapped == zone && time - last <= window ? count + 1 : 1
        zone = tapped
        last = time
        guard count > 1 else { return .wait }
        if tapped == .middle {
            count = 0
            return .format
        }
        let step = tapped == .left ? -TapCounter.seekSeconds : TapCounter.seekSeconds
        return .seek(step: step, total: step * (count - 1))
    }
}
