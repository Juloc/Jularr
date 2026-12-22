import Foundation

extension DTO {
    struct PlaybackItem: Decodable {
        let mediaAssetId: Int64
        let unitNumber: Decimal?
        let parentUnitNumber: Decimal?
        let unitTitle: String?
        let nextMediaAssetId: Int64?
    }

    struct PlaybackPlan: Decodable {
        let playbackSessionId: String
        let playbackModeTypeId: Int
        let resumePositionMs: Int64
        let durationMs: Int64?
        let audioStreamIndex: Int?
    }

    struct Address: Decodable { let url: String }

    struct Track: Decodable {
        let key: String
        let mediaTrackTypeId: Int
        let language: String?
        let languageCode: String?
        let title: String?
        let isForced: Bool?
        let isSupported: Bool
        let isSelected: Bool?
        let isSecond: Bool?
        let isPicture: Bool?
        let offsetMs: Int64?
        let tempo: Double?
    }

    struct Marker: Decodable {
        let mediaMarkerKindTypeId: Int
        let startMs: Int64
        let endMs: Int64
    }

    struct Chapter: Decodable {
        let startMs: Int64
        let title: String?
    }

    struct Trickplay: Decodable {
        let intervalSeconds: Int
        let frames: Int
        let columns: Int
        let rows: Int
        let tileWidth: Int
        let tileHeight: Int
    }

    struct PlaybackPreferences: Decodable {
        let speed: Double
        let autoplayNext: Bool
        let introSkipModeTypeId: Int
        let outroSkipModeTypeId: Int
    }
}
