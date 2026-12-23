/// The file as the server read it and what the session does with it.
struct PlaybackFacts: Sendable, Equatable, Decodable {
    /// 1 as it is, 2 repackaged, 3 converted.
    var playbackModeTypeId: Int
    var container: String?
    var bitRate: Int64?
    var videoCodec: String?
    var videoWidth: Int?
    var videoHeight: Int?
    var bitDepth: Int?
    var dynamicRange: String?
    var audioCodec: String?
    var audioChannels: Int?
    var audioLanguage: String?
    var copyVideo: Bool?
    var copyAudio: Bool?
    var targetHeight: Int?
    var videoKilobits: Int?
    var audioKilobits: Int?
    var encoder: String?
}
