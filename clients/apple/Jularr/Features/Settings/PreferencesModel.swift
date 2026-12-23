import Foundation
import Observation

/// The profile's playback choices while the settings are open.
@MainActor @Observable
final class PreferencesModel {
    private(set) var preferences: PlaybackPreferences?
    private(set) var failure: APIError?
    /// A change the server did not take.
    var notice: String?
    @ObservationIgnored var onUnauthorized: () -> Void = {}
    /// The last save on its way; the next one waits for it.
    @ObservationIgnored private(set) var saving: Task<Void, Never>?
    private let source: any SettingsSource

    init(source: any SettingsSource) {
        self.source = source
    }

    func loadIfNeeded() async {
        if preferences == nil { await load() }
    }

    func load() async {
        failure = nil
        do {
            preferences = try await source.preferences()
        } catch is CancellationError {
        } catch {
            let error = error as? APIError ?? .invalidResponse
            if error == .unauthorized { onUnauthorized() }
            failure = error
        }
    }

    /// Shows the choice at once. The whole set is read first, so what was changed elsewhere stays.
    func change(_ edit: @escaping @Sendable (inout PlaybackPreferences) -> Void) {
        guard var shown = preferences else { return }
        edit(&shown)
        preferences = shown
        let source = source
        let previous = saving
        saving = Task {
            await previous?.value
            do {
                var stored = try await source.preferences()
                edit(&stored)
                try await source.savePreferences(stored)
            } catch is CancellationError {
            } catch {
                if error as? APIError == .unauthorized { return onUnauthorized() }
                notice = Texts.saveFailed
                if let stored = try? await source.preferences() { preferences = stored }
            }
        }
    }
}
