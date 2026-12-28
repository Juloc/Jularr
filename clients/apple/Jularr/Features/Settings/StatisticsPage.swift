import Charts
import SwiftUI

/// What was watched in a week, a month or a year.
struct StatisticsPage: View {
    @Environment(AppModel.self) private var model
    @State private var range = StatisticsRange.week
    /// Nil while the chosen range is on its way.
    @State private var statistics: ViewingStatistics?
    @State private var failure: APIError?
    @State private var attempt = 0

    private struct Wanted: Equatable {
        let range: StatisticsRange
        let attempt: Int
    }

    var body: some View {
        Form {
            Section {
                Picker(Texts.statistics, selection: $range) {
                    ForEach(StatisticsRange.allCases, id: \.self) { Text(Texts.rangeName($0)).tag($0) }
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                .listRowInsets(EdgeInsets())
                .listRowBackground(Color.clear)
            }
            if let statistics {
                content(statistics)
            } else if let failure {
                Section {
                    EmptyPage(text: failure == .forbidden ? Texts.notAllowed : Texts.statisticsUnreachable,
                              image: "wifi.exclamationmark", action: Texts.tryAgain) { attempt += 1 }
                        .listRowBackground(Color.clear)
                }
            } else {
                Section {
                    ProgressView()
                        .frame(maxWidth: .infinity)
                        .listRowBackground(Color.clear)
                }
            }
        }
        .navigationTitle(Texts.statistics)
        .task(id: Wanted(range: range, attempt: attempt)) { await load() }
    }

    @ViewBuilder private func content(_ statistics: ViewingStatistics) -> some View {
        if statistics.isEmpty {
            Section {
                EmptyPage(text: Texts.nothingWatched, image: "chart.bar")
                    .listRowBackground(Color.clear)
            }
        } else {
            Section {
                HStack(spacing: 10) {
                    tile(Texts.watchTime(WatchTime(milliseconds: statistics.watchedMs)), Texts.statsWatched)
                    tile("\(statistics.episodes)", Texts.statsEpisodes)
                    tile("\(statistics.films)", Texts.statsFilms)
                }
                .listRowInsets(EdgeInsets())
                .listRowBackground(Color.clear)
            }
            if !statistics.top.isEmpty {
                Section(Texts.mostWatched) { chart(statistics.top) }
            }
        }
    }

    private func tile(_ value: String, _ label: String) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(verbatim: value)
                .font(.title2.weight(.semibold))
                .lineLimit(1)
                .minimumScaleFactor(0.6)
            Text(label)
                .font(.caption)
                .foregroundStyle(.secondary)
                .lineLimit(2, reservesSpace: true)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(14)
        .background(Color(.secondarySystemGroupedBackground), in: Theme.rowShape)
        .accessibilityElement(children: .combine)
    }

    /// The server counts time per title, not per day.
    private func chart(_ top: [ViewingStatistics.Watched]) -> some View {
        Chart(top) { work in
            BarMark(x: .value(Texts.statsWatched, Double(work.durationMs)), y: .value(Texts.titles, String(work.id)), height: .fixed(10))
                .cornerRadius(5)
                .foregroundStyle(.tint)
                .annotation(position: .top, alignment: .leading, spacing: 4,
                            overflowResolution: .init(x: .fit(to: .chart), y: .disabled)) {
                    HStack(spacing: 6) {
                        Text(verbatim: work.title).lineLimit(1)
                        Text(verbatim: Texts.watchTime(WatchTime(milliseconds: work.durationMs))).foregroundStyle(.secondary)
                    }
                    .font(.footnote)
                }
                .accessibilityLabel(work.title)
                .accessibilityValue(Texts.watchTime(WatchTime(milliseconds: work.durationMs)))
        }
        .chartXAxis(.hidden)
        .chartYAxis(.hidden)
        .frame(height: CGFloat(top.count) * 48)
        .padding(.vertical, 8)
    }

    private func load() async {
        (statistics, failure) = (nil, nil)
        do {
            statistics = try await model.source.settings.statistics(range)
        } catch is CancellationError {
        } catch {
            if Task.isCancelled { return }
            let error = error as? APIError ?? .invalidResponse
            if error == .unauthorized { model.onUnauthorized() }
            failure = error
        }
    }
}
