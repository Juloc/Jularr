import Foundation

/// The few kinds of failure the app tells apart.
enum APIError: Error, Equatable {
    case unreachable
    /// The certificate is not trusted, or App Transport Security refused.
    case insecure
    /// TLS could not be spoken at all, as with a plain http port.
    case noTLS
    case unauthorized
    case forbidden
    case notFound
    /// 429 or 503; the server may say how long to wait.
    case busy(retryAfter: Int?)
    /// Not an answer a Jularr server gives.
    case invalidResponse
    case server(status: Int, code: String?)

    init(_ error: URLError) {
        switch error.code {
        case .secureConnectionFailed:
            self = .noTLS
        case .serverCertificateHasBadDate, .serverCertificateUntrusted, .serverCertificateHasUnknownRoot,
             .serverCertificateNotYetValid, .clientCertificateRejected, .clientCertificateRequired, .appTransportSecurityRequiresSecureConnection:
            self = .insecure
        default:
            self = .unreachable
        }
    }

    /// RFC 7807, as the server writes it.
    private struct Problem: Decodable { let code: String? }

    init(status: Int, retryAfter: String?, body: Data) {
        let code = (try? JSONDecoder().decode(Problem.self, from: body))?.code
        switch status {
        // Playback tells its refusals apart: the disk wakes, the disk is away, the server cannot convert.
        case 503 where code?.hasPrefix("storage_") == true || code?.hasPrefix("playback_") == true:
            self = .server(status: status, code: code)
        case 401: self = .unauthorized
        case 403: self = .forbidden
        case 404: self = .notFound
        case 429, 503: self = .busy(retryAfter: retryAfter.flatMap { Int($0) })
        case 300..<400: self = .invalidResponse
        default: self = .server(status: status, code: code)
        }
    }
}
