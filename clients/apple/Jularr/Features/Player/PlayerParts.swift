import SwiftUI

/// Our own subtitle lines; they are not part of the small window or AirPlay. A second language stands above, smaller.
struct SubtitleOverlay: View {
    let first: String?
    let second: String?
    let style: SubtitleStyle

    var body: some View {
        VStack(spacing: 4) {
            if let second { line(second, secondFont).accessibilityIdentifier("subtitles-second") }
            if let first { line(first, firstFont).accessibilityIdentifier("subtitles") }
        }
        .padding(.horizontal, 24)
        .allowsHitTesting(false)
    }

    private var firstFont: Font {
        switch style.size {
        case .small: .body
        case .medium: .title3
        case .large: .title
        }
    }

    private var secondFont: Font {
        switch style.size {
        case .small: .footnote
        case .medium: .subheadline
        case .large: .title3
        }
    }

    private func line(_ text: String, _ font: Font) -> some View {
        Text(verbatim: text)
            .font(font.weight(.semibold))
            .foregroundStyle(style.colour == .yellow ? Color.yellow : Color.white)
            // Without a box the letters need an edge to stand out on a bright picture.
            .shadow(color: style.background ? .clear : .black, radius: 2)
            .multilineTextAlignment(.center)
            .padding(.horizontal, 12)
            .padding(.vertical, 4)
            .background(.black.opacity(style.background ? 0.55 : 0), in: Theme.rowShape)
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
            // A third of an iPad is too narrow for both at full size.
            .lineLimit(1)
            .minimumScaleFactor(0.8)
        }
        .padding(16)
        .glassOverVideo(in: Theme.cardShape)
    }
}

extension View {
    /// Glass for what also stands over the bare video, without the controls' shade: clear glass turns light over a
    /// bright scene, where the player's white words cannot be read.
    func glassOverVideo(in shape: some Shape, interactive: Bool = false) -> some View {
        glassEffect(.regular.tint(.black.opacity(0.5)).interactive(interactive), in: shape)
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
