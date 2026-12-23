import SwiftUI

/// The candidates for showing a download, side by side, each a real Apple component.
struct DownloadPartsDemo: View {
    private enum Part: CaseIterable {
        case spinner, gauge, bar, circular

        var name: String {
            switch self {
            case .spinner: "A · ProgressView (Rädchen)"
            case .gauge: "B · Gauge (Ring)"
            case .bar: "C · ProgressView (Balken)"
            case .circular: "D · ProgressView rund mit Wert"
            }
        }

        var short: String {
            switch self {
            case .spinner: "A Rädchen"
            case .gauge: "B Gauge"
            case .bar: "C Balken"
            case .circular: "D rund"
            }
        }
    }

    private let percent = 42
    private let title = try? DemoSource().catalog().titles.first { $0.id == "godzilla" }

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    heading("Auf der Karte")
                    HStack(alignment: .top, spacing: 10) {
                        ForEach(Part.allCases, id: \.self) { part in
                            VStack(spacing: 4) {
                                RemoteImage(url: title?.posterURL)
                                    .aspectRatio(2 / 3, contentMode: .fit)
                                    .overlay { onCard(part) }
                                    .clipShape(Theme.cardShape)
                                Text(part.short).font(.caption2)
                                Text(Texts.loadingPercent(percent)).font(.caption2).foregroundStyle(.secondary).lineLimit(1).minimumScaleFactor(0.7)
                            }
                        }
                    }
                    heading("An der Stelle des Hauptknopfs")
                    ForEach(Part.allCases, id: \.self) { part in
                        VStack(alignment: .leading, spacing: 4) {
                            Text(part.name).font(.caption).foregroundStyle(.secondary)
                            HStack(spacing: 12) {
                                onButton(part)
                                Button(Texts.cancel, systemImage: "xmark") {}
                                    .labelStyle(.iconOnly)
                                    .buttonStyle(.glass)
                                    .buttonBorderShape(.circle)
                            }
                        }
                    }
                    heading("In der Liste")
                    ForEach(Part.allCases, id: \.self) { part in
                        RequestRow(posterURL: title?.posterURL, name: part.name, detail: Texts.loadingPercent(percent)) {
                            inRow(part)
                        }
                    }
                }
                .frame(maxWidth: 640)
                .padding(.horizontal, 20)
                .padding(.vertical, 8)
                .frame(maxWidth: .infinity)
            }
            .navigationTitle("Download")
            .navigationBarTitleDisplayMode(.inline)
        }
    }

    private func heading(_ text: String) -> some View {
        Text(text).font(.headline)
    }

    private var circular: some View {
        ProgressView(value: Double(percent), total: 100).progressViewStyle(.circular)
    }

    @ViewBuilder private func onCard(_ part: Part) -> some View {
        Group {
            switch part {
            case .spinner: ProgressView().onCover()
            case .gauge: LoadRing(percent: percent).small().onCover()
            case .bar:
                ProgressView(value: Double(percent), total: 100)
                    .padding(8)
                    .background(.regularMaterial, in: Capsule())
                    .padding(6)
                    .frame(maxHeight: .infinity, alignment: .bottom)
            case .circular: circular.onCover()
            }
        }
    }

    @ViewBuilder private func onButton(_ part: Part) -> some View {
        switch part {
        case .spinner: label { ProgressView() }
        case .gauge: label { LoadRing(percent: percent).small() }
        case .bar:
            ProgressView(value: Double(percent), total: 100) {
                Text(Texts.loading)
            } currentValueLabel: {
                Text(verbatim: "\(percent) %")
            }
        case .circular: label { circular }
        }
    }

    private func label(@ViewBuilder _ indicator: () -> some View) -> some View {
        HStack(spacing: 10) {
            indicator()
            Text(Texts.loadingPercent(percent))
            Spacer()
        }
    }

    @ViewBuilder private func inRow(_ part: Part) -> some View {
        switch part {
        case .spinner: ProgressView()
        case .gauge: LoadRing(percent: percent).small()
        case .bar: ProgressView(value: Double(percent), total: 100).frame(width: 70)
        case .circular: circular
        }
    }
}
