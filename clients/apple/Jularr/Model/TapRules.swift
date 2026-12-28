enum TapTarget: Sendable { case cover, text }
enum TapAction: Equatable, Sendable { case play, details }

enum MenuItem: Equatable, Sendable { case resume, play, load, cancelLoad, details, watchlist, removeFromContinue }

enum TapRules {
    /// The cover plays at once; a title that is not there yet opens its page, so nothing loads by accident.
    static func action(for target: TapTarget, state: TitleState) -> TapAction {
        target == .cover && state == .available ? .play : .details
    }

    static func menu(state: TitleState, inContinueWatching: Bool) -> [MenuItem] {
        switch state {
        case .available:
            return inContinueWatching ? [.resume, .details, .watchlist, .removeFromContinue] : [.play, .details, .watchlist]
        case .requested, .searching, .downloading:
            return [.cancelLoad, .details, .watchlist]
        case .missing, .notInLanguage, .nowhere:
            return [.load, .details, .watchlist]
        }
    }
}
