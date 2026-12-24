import Foundation
import Synchronization

/// The device token of one account. The server may renew it with any answer.
final class SessionToken: Sendable {
    private let stored: Mutex<String>
    private let onRenew: @Sendable (_ previous: String, _ renewed: String) -> Void

    init(_ token: String, onRenew: @escaping @Sendable (_ previous: String, _ renewed: String) -> Void = { _, _ in }) {
        stored = Mutex(token)
        self.onRenew = onRenew
    }

    var value: String { stored.withLock { $0 } }

    func renew(_ token: String) {
        let previous: String? = stored.withLock { current in
            if current == token { return nil }
            let previous = current
            current = token
            return previous
        }
        if let previous { onRenew(previous, token) }
    }
}

/// Redirects are never followed, so a token cannot travel on to another place.
final class NoRedirects: NSObject, URLSessionTaskDelegate, Sendable {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest) async -> URLRequest? {
        nil
    }
}

/// Talks to one server. The token is sent to that origin only.
struct APIClient: Sendable {
    static let tokenHeader = "Jularr-Device-Token"

    let origin: ServerOrigin
    let token: SessionToken?
    private let session: URLSession

    init(origin: ServerOrigin, token: SessionToken? = nil, session: URLSession = APIClient.makeSession()) {
        self.origin = origin
        self.token = token
        self.session = session
    }

    /// No cookies, no cache on disk, short timeouts.
    static func makeSession(protocols: [AnyClass]? = nil) -> URLSession {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 15
        configuration.timeoutIntervalForResource = 60
        configuration.httpCookieStorage = nil
        configuration.httpShouldSetCookies = false
        configuration.urlCache = nil
        configuration.waitsForConnectivity = false
        if let protocols { configuration.protocolClasses = protocols }
        return URLSession(configuration: configuration, delegate: NoRedirects(), delegateQueue: nil)
    }

    /// A request for a server-relative or absolute address; only our own origin gets the token.
    func request(_ reference: String, method: String = "GET", body: Data? = nil,
                 accept: String = "application/json") throws -> URLRequest {
        guard let base = URL(string: origin.string + "/"), let url = URL(string: reference, relativeTo: base)?.absoluteURL else {
            throw APIError.invalidResponse
        }
        var request = URLRequest(url: url)
        request.httpMethod = method
        request.setValue(accept, forHTTPHeaderField: "Accept")
        if let body {
            request.httpBody = body
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        }
        if let token, origin.matches(url) {
            request.setValue("Bearer \(token.value)", forHTTPHeaderField: "Authorization")
        }
        return request
    }

    /// The body of a successful answer. A request refused because the token was renewed meanwhile is tried once more; the
    /// server checks the token before it does anything, so nothing happens twice.
    func send(_ reference: String, method: String = "GET", body: Data? = nil,
              accept: String = "application/json", timeout: TimeInterval? = nil) async throws -> (data: Data, response: HTTPURLResponse) {
        for attempt in 1... {
            var urlRequest = try request(reference, method: method, body: body, accept: accept)
            if let timeout { urlRequest.timeoutInterval = timeout }
            let sent = urlRequest.value(forHTTPHeaderField: "Authorization")
            let data: Data
            let response: URLResponse
            do {
                (data, response) = try await session.data(for: urlRequest)
            } catch let error as URLError {
                if error.code == .cancelled { throw CancellationError() }
                throw APIError(error)
            }
            guard let http = response as? HTTPURLResponse else { throw APIError.invalidResponse }

            let ours = urlRequest.url.map { origin.matches($0) } ?? false
            if ours, let renewed = http.value(forHTTPHeaderField: Self.tokenHeader), !renewed.isEmpty {
                token?.renew(renewed)
            }
            if (200..<300).contains(http.statusCode) { return (data, http) }

            if http.statusCode == 401, attempt == 1, let token, sent != "Bearer \(token.value)" { continue }
            throw APIError(status: http.statusCode, retryAfter: http.value(forHTTPHeaderField: "Retry-After"), body: data)
        }
        throw APIError.invalidResponse
    }

    func decode<Value: Decodable>(_ type: Value.Type, from data: Data) throws -> Value {
        do {
            return try APIDate.decoder().decode(type, from: data)
        } catch {
            throw APIError.invalidResponse
        }
    }

    func get<Value: Decodable>(_ type: Value.Type, _ reference: String) async throws -> Value {
        try decode(type, from: try await send(reference).data)
    }
}
