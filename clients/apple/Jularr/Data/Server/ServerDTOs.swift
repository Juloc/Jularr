import Foundation

/// The shapes of the server's API, as far as the app reads them. Ids of enums are numbers.
enum DTO {
    struct Page<Item: Decodable>: Decodable { let items: [Item] }

    struct WorkCard: Decodable {
        let id: Int64
        let mediaTypeId: Int
        let mediaSubtypeId: Int?
        let title: String
        let releaseYear: Int?
        let posterUrl: String?
        let rating: Double?
        let isWatchlisted: Bool?
        let availabilityStateId: Int?
        let availableUnits: Int?
        let monitoredUnits: Int?
        let audioLanguages: [String]?
        let subtitleLanguages: [String]?
    }

    struct Continue: Decodable {
        let workId: Int64
        let mediaAssetId: Int64
        let mediaAssetTypeId: Int
        let mediaTypeId: Int
        let mediaSubtypeId: Int?
        let title: String
        let releaseYear: Int?
        let posterUrl: String?
        let unitNumber: Decimal?
        let parentUnitNumber: Decimal?
        let positionMs: Int64
        let durationMs: Int64?
        let isWatchlisted: Bool?
    }

    struct Discover: Decodable {
        let mediaTypeId: Int
        let workId: Int64
        let title: String
        let releaseYear: Int?
        let overview: String?
        let posterUrl: String?
        let backdropUrl: String?
        let mediaStateTypeId: Int?
        let rating: Double?
    }

    struct Catalog: Decodable {
        let namespace: String
        let externalId: String
        let title: String
        let releaseYear: Int?
        let workId: Int64
        let posterUrl: String?
        let rating: Double?
        let mediaStateTypeId: Int?
    }

    struct HomeRow: Decodable {
        let kind: String
        let title: String
        let scopeSlug: String?
        let discoverFeedTypeId: Int?
    }

    struct HomeShelf: Decodable {
        let homeShelfTypeId: Int
        let isHidden: Bool
    }

    struct Scope: Decodable {
        let slug: String
        let mediaTypeId: Int
        let mediaSubtypeId: Int?
        let isCatalog: Bool
        let feeds: [Int]
    }

    struct Shelf: Decodable {
        let scopeSlug: String
        let discoverFeedTypeId: Int
        let items: [Discover]
        let catalogItems: [Catalog]
    }

    struct TasteShelf: Decodable {
        let genreId: Int?
        let scopeSlug: String
        let items: [Discover]
        let catalogItems: [Catalog]
    }

    struct OwnRequest: Decodable {
        let id: Int64
        let workId: Int64
        let canonicalTitle: String
        let acquisitionRequestStatusTypeId: Int
        let mediaTypeId: Int
        let mediaSubtypeId: Int?
        let posterUrl: String?
        let createdAt: Date
        let latestStepAt: Date?
    }

    struct RequestState: Decodable {
        let id: Int64
        let requestStateTypeId: Int
        let progressPercent: Int?
        let searchLanguage: String?
        let foundLanguages: [String]?
    }

    struct Work: Decodable {
        let id: Int64
        let mediaTypeId: Int
        let mediaSubtypeId: Int?
        let canonicalTitle: String
        let isWatchlisted: Bool
        let releaseYear: Int?
        let overview: String?
        let posterUrl: String?
        let backdropUrl: String?
        let isRequestable: Bool?
        let requestStatusTypeId: Int?
        let runtimeMinutes: Int?
        let availabilityStateId: Int?
        let availableUnits: Int?
        let monitoredUnits: Int?
        let rating: Double?
    }

    struct Season: Decodable { let seasonNumber: Int }

    struct Episode: Decodable {
        let id: Int64
        let seasonNumber: Int
        let number: Decimal
        let title: String?
        let imageUrl: String?
        let runtimeMinutes: Int?
        let mediaAssetId: Int64?
        let resumePositionMs: Int64?
        let durationMs: Int64?
        let isCompleted: Bool
    }

    struct Version: Decodable {
        /// The file, as playback names it.
        let id: Int64?
        let mediaAssetTypeId: Int
        let fileCount: Int64
        let isAvailable: Bool
        let audioLanguages: [String]?
        let subtitleLanguages: [String]?
    }

    struct Credit: Decodable {
        let personId: Int64
        let name: String
        let personRoleId: Int?
        let credit: String?
        let imageUrl: String?
    }

    struct Relation: Decodable {
        let relatedWorkId: Int64
        let mediaTypeId: Int
        let mediaSubtypeId: Int?
        let title: String
        let releaseYear: Int?
        let posterUrl: String?
        let availabilityStateId: Int?
        let availableUnits: Int?
        let monitoredUnits: Int?
    }

    struct Availability: Decodable {
        let id: Int64
        let availabilityStateId: Int?
        let availableUnits: Int?
        let monitoredUnits: Int?
        /// Newer servers only.
        let isWatchlisted: Bool?
    }

    struct Capabilities: Decodable {
        let permissions: [String]
        let modules: [String]
    }

    struct Locale: Decodable {
        let id: Int64
        let locale: String
    }

    struct Preferences: Decodable {
        let audioLanguage: String?
        let profileLanguage: String?
    }

    struct Suggestion: Decodable {
        let scopeSlug: String
        let title: String
        let releaseYear: Int?
        let posterUrl: String?
        let workId: Int64
        let mediaStateTypeId: Int?
        let rating: Double?
    }

    struct FilterOptions: Decodable {
        let genres: [String]
        let audioLanguages: [String]
    }

    struct Success: Decodable { let success: Bool }
    struct Opened: Decodable { let areDetailsUnavailable: Bool? }
    struct Created: Decodable { let id: Int64 }
}
