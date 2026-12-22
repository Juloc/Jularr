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
        ContentUnavailableView {
            Label(text, systemImage: "exclamationmark.triangle")
        } actions: {
            Button(Texts.tryAgain, action: retry)
                .buttonStyle(.glass)
                .controlSize(.large)
        }
    }
}
