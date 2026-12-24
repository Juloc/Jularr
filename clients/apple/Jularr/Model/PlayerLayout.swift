import Foundation

/// A panel of the player: beside the picture or in a sheet, the same content in both.
enum PlayerPanel: Hashable, Sendable {
    case episodes, audio, subtitles, speed, quality, settings
}

/// The buttons under the slider, in their order.
enum PlayerButton: Hashable, Sendable {
    case episodes, chapters, audio, subtitles, speed, quality, next

    /// Only what the title has; speed and quality every file has.
    static func shown(episodes: Bool, chapters: Bool, audio: Bool, subtitles: Bool, next: Bool) -> [PlayerButton] {
        let offered: [(PlayerButton, Bool)] = [(.episodes, episodes), (.chapters, chapters), (.audio, audio),
                                               (.subtitles, subtitles), (.speed, true), (.quality, true), (.next, next)]
        return offered.filter(\.1).map(\.0)
    }
}

/// Where a panel opens.
enum PanelPlace: Equatable, Sendable {
    /// Floating at the right over the running picture: an iPad, or a phone held sideways.
    case side
    /// A sheet from below: a phone held upright, or a narrow window on an iPad.
    case bottom

    static func of(compactWidth: Bool, compactHeight: Bool) -> PanelPlace {
        compactWidth && !compactHeight ? .bottom : .side
    }
}

/// What a finger that was moved up or down over the video means.
enum PlayerSwipe: Equatable, Sendable {
    case openChapters, closeChapters, closePlayer

    static func of(startY: Double, height: Double, moveX: Double, moveY: Double,
                   chaptersOpen: Bool, hasChapters: Bool) -> PlayerSwipe? {
        guard height > 0, abs(moveY) > 2 * abs(moveX) else { return nil }
        let upperHalf = startY < height / 2
        if chaptersOpen { return moveY > 60 ? .closeChapters : nil }
        if moveY > 100, upperHalf { return .closePlayer }
        if moveY < -60, !upperHalf, hasChapters { return .openChapters }
        return nil
    }
}

/// The arithmetic of the chapter pictures.
enum ChapterMath {
    /// The chapter that runs at a place; 0 before the first one.
    static func running(_ chapters: [PlaybackChapter], atMs position: Int64) -> Int {
        max(0, (chapters.lastIndex { $0.startMs <= position }) ?? 0)
    }

    /// A chapter ends where the next one starts, the last one with the video.
    static func end(of index: Int, in chapters: [PlaybackChapter], durationMs: Int64) -> Int64 {
        index + 1 < chapters.count ? chapters[index + 1].startMs : max(durationMs, chapters[index].startMs)
    }

    /// How much of the chapter has run, 0 to 1.
    static func progress(of index: Int, in chapters: [PlaybackChapter], atMs position: Int64, durationMs: Int64) -> Double {
        let start = chapters[index].startMs
        let length = end(of: index, in: chapters, durationMs: durationMs) - start
        guard length > 0 else { return 0 }
        return min(max(Double(position - start) / Double(length), 0), 1)
    }

    /// The moment a chapter's picture is taken from: a little into it, past the fade.
    static func picture(of index: Int, in chapters: [PlaybackChapter], durationMs: Int64) -> Int64 {
        let start = chapters[index].startMs
        return start + max(0, min(10_000, (end(of: index, in: chapters, durationMs: durationMs) - start) / 2))
    }
}

/// Which episode of the list is the one that plays.
enum RunningEpisode {
    /// By its file; another version of the episode is found by season and number.
    static func find(in seasons: [Season], asset: Int64?, season: Decimal?, number: Decimal?) -> Episode? {
        let episodes = seasons.flatMap(\.episodes)
        if let asset, let found = episodes.first(where: { $0.assetID == asset }) { return found }
        return episodes.first { Decimal($0.season) == season && $0.number == number }
    }
}

/// The row of choices under the slider, where it is wider than its room.
enum RowMath {
    /// The offset that puts a button's middle into the middle of what is seen, as far as the row can go.
    static func offset(centring button: ClosedRange<Double>, viewport: Double, content: Double) -> Double {
        let wanted = (button.lowerBound + button.upperBound) / 2 - viewport / 2
        return min(max(wanted, 0), max(0, content - viewport))
    }

    /// Whether buttons are out of sight before and after what is seen.
    static func hidden(offset: Double, viewport: Double, content: Double) -> (before: Bool, after: Bool) {
        (offset > 1, content - viewport - offset > 1)
    }
}

/// Where the subtitles stand.
enum SubtitlePlace: Equatable, Sendable {
    case top, bottom

    /// At the bottom, except on a phone held sideways while the controls are on screen: there the play buttons take
    /// the middle. With the chapters open the controls are gone.
    static func of(compactHeight: Bool, controlsShown: Bool, chaptersShown: Bool) -> SubtitlePlace {
        compactHeight && controlsShown && !chaptersShown ? .top : .bottom
    }
}
