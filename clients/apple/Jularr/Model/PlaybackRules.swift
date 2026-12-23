import Foundation

/// The player's decisions, without a player.
enum PlaybackRules {
    static let reportEvery = Duration.seconds(10)
    static let autoplaySeconds = 10.0
    static let storageAttempts = 9
    static let storageWait = Duration.seconds(8)
    /// How long after the last touch a changed sound or subtitle timing is sent.
    static let settleDelay = Duration.milliseconds(800)

    /// As the TV app counts it: the video ended, or the viewer took the next episode from the end card.
    static func isCompleted(ended: Bool, nextFromCard: Bool) -> Bool { ended || nextFromCard }

    /// A lost conversion is started again, but not for ever.
    struct RestartBudget: Sendable, Equatable {
        var used: [Date] = []

        mutating func take(at now: Date) -> Bool {
            used.removeAll { now.timeIntervalSince($0) >= 60 }
            guard used.count < 2 else { return false }
            used.append(now)
            return true
        }
    }

    enum FailureStep: Equatable {
        /// Once more, converted by the server.
        case convert
        /// A new session at the same place.
        case restart
        case fail
    }

    /// `lost`: the server no longer has the session. `network`: the file was not reached, which says nothing about it.
    static func afterFailure(lost: Bool, network: Bool, converted: Bool, budget: inout RestartBudget, at now: Date) -> FailureStep {
        if lost { return budget.take(at: now) ? .restart : .fail }
        return network || converted ? .fail : .convert
    }

    static func mode(of kind: PlaybackMarker.Kind, _ preferences: PlaybackPreferences) -> SkipMode {
        switch kind {
        case .intro, .recap: preferences.introSkip
        case .credits, .preview: preferences.outroSkip
        }
    }

    /// The marked part that runs now and may be skipped.
    static func marker(at position: Int64, in markers: [PlaybackMarker],
                       _ preferences: PlaybackPreferences) -> (marker: PlaybackMarker, mode: SkipMode)? {
        for marker in markers where position >= marker.startMs && position < marker.endMs {
            let chosen = mode(of: marker.kind, preferences)
            if chosen != .off { return (marker, chosen) }
        }
        return nil
    }

    static func creditsStart(_ markers: [PlaybackMarker], _ preferences: PlaybackPreferences) -> Int64? {
        preferences.outroSkip == .off ? nil : markers.first { $0.kind == .credits }?.startMs
    }

    /// The next episode is offered from the credits on, else once the video has ended.
    static func nextCardDue(hasNext: Bool, ended: Bool, creditsStartMs: Int64?, positionMs: Int64, dismissed: Bool) -> Bool {
        hasNext && (ended || (!dismissed && creditsStartMs.map { positionMs >= $0 } == true))
    }

    /// Files often only say "Chapter 3"; that number the app writes in the viewer's language itself.
    static func ownChapterName(_ name: String?) -> String? {
        guard let name = name?.trimmingCharacters(in: .whitespaces), !name.isEmpty else { return nil }
        let counted = "^(chapter|kapitel|chapitre|cap[ií]tulo|capitolo)?\\s*[0-9]+$"
        return name.range(of: counted, options: [.regularExpression, .caseInsensitive]) == nil ? name : nil
    }
}
