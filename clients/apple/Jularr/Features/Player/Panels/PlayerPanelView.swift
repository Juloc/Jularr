import SwiftUI

/// One panel with its sub-pages, the same beside the picture and in the sheet.
struct PlayerPanelView: View {
    let panel: PlayerPanel
    let model: PlayerModel
    let close: () -> Void

    var body: some View {
        NavigationStack {
            content
                .navigationTitle(title)
                .navigationBarTitleDisplayMode(.inline)
                .toolbar {
                    // Not the confirming place: its filled button would be white on white.
                    ToolbarItem(placement: .cancellationAction) {
                        Button(Texts.close, systemImage: "xmark", action: close)
                            .accessibilityIdentifier("panel-close")
                    }
                }
                .panelList()
                .navigationDestination(for: PanelPage.self) { page in
                    destination(page).panelList().navigationBarTitleDisplayMode(.inline)
                }
        }
        // Another panel starts on its first page.
        .id(panel)
    }

    private var title: String {
        switch panel {
        case .episodes: Texts.episodes
        case .audio: Texts.audio
        case .subtitles: Texts.subtitles
        case .speed: Texts.speed
        case .quality: Texts.pictureQuality
        case .settings: Texts.settings
        }
    }

    @ViewBuilder private var content: some View {
        switch panel {
        case .episodes: EpisodePanel(model: model)
        case .audio: AudioPanel(model: model)
        case .subtitles: SubtitlePanel(model: model)
        case .speed: SpeedPanel(model: model)
        case .quality: QualityPanel(model: model)
        case .settings: SettingsPanel(model: model)
        }
    }

    @ViewBuilder private func destination(_ page: PanelPage) -> some View {
        switch page {
        case .adjust: AudioSyncPage(model: model)
        case .style:
            SubtitleStylePage(style: Binding(get: { model.subtitleStyle }, set: { model.subtitleStyle = $0 }),
                              rowFill: PanelStyle.row)
        case .shift: SubtitleTimingPage(model: model)
        }
    }
}
