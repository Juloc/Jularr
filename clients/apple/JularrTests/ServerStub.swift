import Foundation
import Synchronization
@testable import Jularr

let testOrigin = ServerOrigin(scheme: "https", host: "jularr.example.com")

/// Answers by path, so loads that run side by side get their own answers. Unknown paths are 404.
final class ServerStub: URLProtocol, @unchecked Sendable {
    struct Answer: Sendable {
        var status = 200
        var body = "{}"
    }

    struct Sent: Sendable {
        let method: String
        let url: String
        let authorization: String?
    }

    static let answers = Mutex<[String: Answer]>([:])
    static let sent = Mutex<[Sent]>([])

    static func session(_ byPath: [String: Answer]) -> URLSession {
        answers.withLock { $0 = byPath }
        sent.withLock { $0 = [] }
        return APIClient.makeSession(protocols: [ServerStub.self])
    }

    static func client(_ byPath: [String: Answer]) -> APIClient {
        APIClient(origin: testOrigin, token: SessionToken("test-token"), session: session(byPath))
    }

    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }
    override func stopLoading() {}

    override func startLoading() {
        guard let url = request.url else { return }
        let entry = Sent(method: request.httpMethod ?? "GET", url: url.absoluteString,
                         authorization: request.value(forHTTPHeaderField: "Authorization"))
        ServerStub.sent.withLock { $0.append(entry) }
        let answer = ServerStub.answers.withLock { $0[url.path(percentEncoded: false)] ?? Answer(status: 404) }
        guard let response = HTTPURLResponse(url: url, statusCode: answer.status, httpVersion: "HTTP/1.1", headerFields: [:]) else { return }
        client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: Data(answer.body.utf8))
        client?.urlProtocolDidFinishLoading(self)
    }
}
