import Foundation
import Testing
import UIKit
@testable import Jularr

/// A one pixel PNG is enough; the stub sends text, so the store only has to ask.
extension ServerStubTests {
    @Test(arguments: [
        ("https://jularr.example.com/api/v1/covers/1/poster", "Bearer test-token" as String?),
        ("https://pictures.example.com/api/v1/covers/1/poster", nil)
    ])
    func pictureCarriesTheTokenOnlyToItsOwnServer(address: String, authorization: String?) async throws {
        let store = ImageStore(client: ServerStub.client(["/api/v1/covers/1/poster": .init(body: "not a picture")]))
        _ = await store.load(try #require(URL(string: address)), size: CGSize(width: 64, height: 64))
        #expect(ServerStub.sent.withLock { $0.map(\.authorization) } == [authorization])
    }
}

@MainActor
struct PictureCacheTests {
    private let root = URL.temporaryDirectory.appending(path: UUID().uuidString)

    @Test func removingAnAccountEmptiesItsCache() async throws {
        let root = root
        let store = AccountStore(secrets: MemorySecrets(), defaults: nil, onRemove: { AccountCache.remove($0, in: root) })
        let account = try store.add(server: testOrigin, remoteID: 1, name: "A", token: "t")
        let disk = PictureDiskCache(directory: AccountCache.directory(account.id, in: root).appending(path: "pictures"))
        let url = try #require(URL(string: "https://jularr.example.com/p"))
        await disk.store(Data([1, 2, 3]), for: url)
        #expect(await disk.data(for: url) == Data([1, 2, 3]))

        store.remove(account.id)

        #expect(await disk.data(for: url) == nil)
    }

    @Test func theOldestPicturesGoWhenFull() async throws {
        let disk = PictureDiskCache(directory: root, limit: 25)
        let urls = try (1...3).map { try #require(URL(string: "https://jularr.example.com/\($0)")) }
        for url in urls {
            await disk.store(Data(count: 10), for: url)
            try await Task.sleep(for: .milliseconds(20))
        }
        #expect(await disk.data(for: urls[0]) == nil)
        #expect(await disk.data(for: urls[2]) != nil)
    }
}
