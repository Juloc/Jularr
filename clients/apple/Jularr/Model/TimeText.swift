enum TimeText {
    /// Time left of something started, rounded up to whole minutes.
    static func minutesLeft(seconds: Int) -> Int {
        max(1, (seconds + 59) / 60)
    }

    /// Position in the player: 10:32 or 1:02:03.
    static func clock(seconds: Int) -> String {
        let s = max(0, seconds)
        let tail = "\(pad(s % 60))"
        return s < 3600 ? "\(s / 60):\(tail)" : "\(s / 3600):\(pad(s / 60 % 60)):\(tail)"
    }

    private static func pad(_ value: Int) -> String { value < 10 ? "0\(value)" : "\(value)" }
}
