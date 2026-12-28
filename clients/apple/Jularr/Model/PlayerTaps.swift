/// Tells single, double and further taps apart.
struct TapCounter: Sendable, Equatable {
    enum Zone: Sendable {
        case left, middle, right

        init(x: Double, width: Double) {
            self = x < width / 3 ? .left : x > width * 2 / 3 ? .right : .middle
        }
    }

    enum Outcome: Equatable {
        /// A first tap; until `firstWindow` has passed it may become a double tap.
        case first
        case format
        /// Seek by `step` seconds; `total` is what these taps added up to.
        case seek(step: Int, total: Int)
    }

    /// Seconds in which a second tap belongs to the first.
    static let firstWindow = 0.3
    /// Seconds in which more taps add to a double tap.
    static let moreWindow = 0.6
    static let backSeconds = 10
    static let forwardSeconds = 30

    private var zone = Zone.middle
    private var count = 0
    private var last = 0.0

    mutating func tap(_ tapped: Zone, at time: Double) -> Outcome {
        let window = count > 1 ? TapCounter.moreWindow : TapCounter.firstWindow
        count = count > 0 && tapped == zone && time - last <= window ? count + 1 : 1
        zone = tapped
        last = time
        guard count > 1 else { return .first }
        if tapped == .middle {
            count = 0
            return .format
        }
        let step = tapped == .left ? -TapCounter.backSeconds : TapCounter.forwardSeconds
        return .seek(step: step, total: step * (count - 1))
    }
}
