import Foundation
import Synchronization
@testable import Jularr

let testOrigin = ServerOrigin(scheme: "https", host: "jularr.example.com")

/// Answers by path, so loads that run side by side get their own answers. Unknown paths are 404.
final class ServerStub: URLProtocol, @unchecked Sendable {
    struct Answer: Sendable {
        var status = 200
        var body = "{}"
        /// Seconds until it comes.
        var delay = 0.0
    }

    struct Sent: Sendable {
        let method: String
        let url: String
        let authorization: String?
        var body = ""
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

    /// Inside a protocol the body only comes as a stream.
    private static func body(of request: URLRequest) -> String {
        guard let stream = request.httpBodyStream else { return "" }
        stream.open()
        defer { stream.close() }
        var data = Data()
        var buffer = [UInt8](repeating: 0, count: 4096)
        while stream.hasBytesAvailable {
            let count = stream.read(&buffer, maxLength: buffer.count)
            if count <= 0 { break }
            data.append(contentsOf: buffer[0..<count])
        }
        return String(decoding: data, as: UTF8.self)
    }

    override func startLoading() {
        guard let url = request.url else { return }
        let entry = Sent(method: request.httpMethod ?? "GET", url: url.absoluteString,
                         authorization: request.value(forHTTPHeaderField: "Authorization"), body: ServerStub.body(of: request))
        ServerStub.sent.withLock { $0.append(entry) }
        let answer = ServerStub.answers.withLock { $0[url.path(percentEncoded: false)] ?? Answer(status: 404) }
        guard let response = HTTPURLResponse(url: url, statusCode: answer.status, httpVersion: "HTTP/1.1", headerFields: [:]) else { return }
        // On this thread the delay would hold up the other requests too.
        guard answer.delay == 0 else {
            DispatchQueue.global().asyncAfter(deadline: .now() + answer.delay) { self.give(response, answer.body) }
            return
        }
        give(response, answer.body)
    }

    private func give(_ response: HTTPURLResponse, _ body: String) {
        client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: Data(body.utf8))
        client?.urlProtocolDidFinishLoading(self)
    }
}
