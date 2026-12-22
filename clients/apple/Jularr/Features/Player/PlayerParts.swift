import SwiftUI

/// Our own subtitle lines; they are not part of the small window or AirPlay.
struct SubtitleOverlay: View {
    let text: String

    var body: some View {
        Text(verbatim: text)
            .font(.title3.weight(.semibold))
            .multilineTextAlignment(.center)
            .padding(.horizontal, 12)
            .padding(.vertical, 4)
            .background(.black.opacity(0.55), in: Theme.rowShape)
            .padding(.horizontal, 24)
            .accessibilityIdentifier("subtitles")
            .allowsHitTesting(false)
    }
}

/// Where the chapters start, under the slider's track.
struct ChapterMarks: View {
    /// Shares of the whole length.
    let marks: [Double]
    /// The knob's middle stops half a knob before the track's ends.
    private let inset = 18.5

    var body: some View {
        GeometryReader { space in
            ForEach(marks, id: \.self) { mark in
                Circle()
                    .fill(.white.opacity(0.7))
                    .frame(width: 4, height: 4)
                    .position(x: inset + (space.size.width - 2 * inset) * mark, y: space.size.height / 2 + 11)
            }
        }
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}

/// Offers the next episode; counts down when it plays by itself.
struct NextEpisodeCard: View {
    let line: String
    let secondsLeft: Double?
    let cancel: () -> Void
    let play: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            VStack(alignment: .leading, spacing: 2) {
                Text(secondsLeft.map { Texts.nextEpisodeIn(Int($0.rounded(.up))) } ?? Texts.nextEpisode)
                    .font(.headline)
                if !line.isEmpty { Text(verbatim: line).font(.subheadline).foregroundStyle(.secondary).lineLimit(1) }
            }
            HStack(spacing: 10) {
                Button(Texts.cancel, action: cancel)
                    .buttonStyle(.glass)
                Button(action: play) {
                    Label(Texts.nextEpisode, systemImage: "forward.end.fill").foregroundStyle(.black)
                }
                .buttonStyle(.glassProminent)
            }
            .controlSize(.large)
        }
        .padding(16)
        .glassEffect(.regular, in: Theme.cardShape)
    }
}

struct PlayerFailure: View {
    let text: String
    let retry: () -> Void

    var body: some View {
        // Apple's own empty page leaves no room between its parts on a phone held sideways.
        VStack(spacing: 20) {
            Image(systemName: "exclamationmark.triangle").font(.largeTitle).foregroundStyle(.secondary)
            Text(text).font(.headline).multilineTextAlignment(.center)
            Button(Texts.tryAgain, action: retry)
                .buttonStyle(.glass)
                .controlSize(.large)
        }
        .padding(.horizontal, 24)
    }
}
