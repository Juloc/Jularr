/// What the lock screen shows. The system moves the time on by itself from the rate.
struct NowPlayingState: Sendable, Equatable {
    var title: String
    var line: String
    var duration: Double
    var position: Double
    /// 0 while nothing moves.
    var rate: Double
    var hasNext: Bool

    /// Whether `next`, `elapsed` seconds after this one was sent, says something the system does not know.
    func isOutdated(by next: NowPlayingState, after elapsed: Double) -> Bool {
        var expected = next
        expected.position = position
        return expected != self || abs(next.position - (position + rate * elapsed)) > 1.5
    }
}
