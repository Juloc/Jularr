/// When the app asks how the viewer's requests stand, and about which one. Every round is one request to the server.
enum RequestPolling {
    static let interval = Duration.seconds(10)
    static let longestPause = Duration.seconds(160)
    /// Approval takes a person, so a title waiting for it gets only every sixth round while something else is on its way.
    static let waitingEvery = 6

    /// Asked for, searched or loading.
    static func isRunning(_ state: TitleState) -> Bool {
        state == .requested || state.isInProgress
    }

    /// Only for somebody who can see it: the app in front and no player or settings over the pages.
    static func runs(active: Bool, covered: Bool, running: Int) -> Bool {
        active && !covered && running > 0
    }

    /// Twice as long after every failed round, up to the longest pause.
    static func pause(after failures: Int) -> Duration {
        let doublings: Int = min(max(failures, 0), 4)
        let factor: Int = 1 << doublings
        return min(interval * factor, longestPause)
    }

    /// The one to ask about now: the longest not asked. `asked` holds the round each title was asked in last.
    static func next(_ titles: [Title], asked: [String: Int], round: Int) -> String? {
        let moving = titles.filter { $0.state.isInProgress }
        let waiting = titles.filter { $0.state == .requested }
        let waitingTurn = round % waitingEvery == waitingEvery - 1
        let pool = moving.isEmpty || (waitingTurn && !waiting.isEmpty) ? waiting : moving
        return pool.min { (asked[$0.id] ?? -1) < (asked[$1.id] ?? -1) }?.id
    }
}
