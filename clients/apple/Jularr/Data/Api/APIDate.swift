import Foundation

/// The server writes .NET date times: up to seven digits of a second, with `Z` or an offset.
enum APIDate {
    static func parse(_ text: String) -> Date? {
        let pattern = /(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})(\.\d+)?(Z|[+\-]\d{2}:\d{2})?/
        guard let match = text.wholeMatch(of: pattern) else { return nil }
        // Without a zone it is UTC.
        let zone = match.3.map { String($0) } ?? "Z"
        guard let date = ISO8601DateFormatter().date(from: String(match.1) + zone) else { return nil }
        let fraction = match.2.flatMap { Double("0" + String($0)) } ?? 0
        return date.addingTimeInterval(fraction)
    }

    static func decoder() -> JSONDecoder {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .custom { decoder in
            let container = try decoder.singleValueContainer()
            let text = try container.decode(String.self)
            guard let date = parse(text) else {
                throw DecodingError.dataCorruptedError(in: container, debugDescription: "Not a date")
            }
            return date
        }
        return decoder
    }
}
