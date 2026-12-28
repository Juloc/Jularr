import Foundation
import Testing
@testable import Jularr

private func ip(_ text: String) -> UInt32 {
    text.split(separator: ".").reduce(0) { $0 << 8 | (UInt32($1) ?? 0) }
}

struct DiscoveryRangeTests {
    private func targets(_ address: String, _ mask: String) -> [String] {
        Discovery.targets(address: ip(address), mask: ip(mask)).map(Discovery.text)
    }

    @Test func asksTheNeighboursButNotItself() {
        let asked = targets("192.168.1.20", "255.255.255.0")
        #expect(asked.count == 253)
        #expect(asked.first == "192.168.1.1")
        #expect(asked.last == "192.168.1.254")
        #expect(!asked.contains("192.168.1.0"))
        #expect(!asked.contains("192.168.1.20"))
        #expect(!asked.contains("192.168.1.255"))
    }

    @Test func aWideNetworkIsCutToTheOwn24() {
        let asked = targets("10.1.2.3", "255.255.0.0")
        #expect(asked.count == 253)
        #expect(asked.allSatisfy { $0.hasPrefix("10.1.2.") })
    }

    @Test func aSmallNetworkStaysAsItIs() {
        #expect(targets("172.16.5.18", "255.255.255.240") == (17...30).filter { $0 != 18 }.map { "172.16.5.\($0)" })
    }

    @Test(arguments: ["192.0.2.10", "8.8.8.8", "100.64.0.1", "169.254.3.4", "172.32.0.1", "127.0.0.1"])
    func nobodyOutsideAHomeNetworkIsAsked(address: String) {
        #expect(targets(address, "255.255.255.0").isEmpty)
    }

    @Test(arguments: ["255.255.255.254", "255.255.255.255"])
    func aNetworkWithoutNeighboursAsksNobody(mask: String) {
        #expect(targets("192.168.1.20", mask).isEmpty)
    }
}

struct DiscoveryReplyTests {
    private let asked: Set<UInt32> = [ip("192.168.1.5")]

    private func server(_ body: String, from sender: String = "192.168.1.5", port: Int = 37812) -> FoundServer? {
        Discovery.server(reply: Data(body.utf8), from: ip(sender), port: port, asked: asked)
    }

    private func reply(service: String = "jularr", port: Int = 8097, https: Bool = false, name: String = "Wohnzimmer") -> String {
        #"{"service":"\#(service)","port":\#(port),"https":\#(https),"name":"\#(name)","version":"1"}"#
    }

    @Test func takesTheAnswerOfAJularr() {
        #expect(server(reply()) == FoundServer(origin: ServerOrigin(scheme: "http", host: "192.168.1.5", port: 8097), name: "Wohnzimmer"))
        #expect(server(reply(https: true))?.origin.string == "https://192.168.1.5:8097")
    }

    @Test func refusesWhatWasNotAskedFor() {
        #expect(server(reply(service: "other")) == nil)
        #expect(server(reply(), from: "192.168.1.6") == nil)
        #expect(server(reply(), port: 40000) == nil)
    }

    @Test(arguments: ["", "{", "[]", #"{"service":"jularr"}"#, #"{"service":"jularr","port":"8097"}"#])
    func refusesBrokenAnswers(body: String) {
        #expect(server(body) == nil)
    }

    @Test(arguments: [0, -1, 70000])
    func refusesImpossiblePorts(port: Int) {
        #expect(server(reply(port: port)) == nil)
    }

    @Test func refusesAnAnswerThatIsTooLong() {
        #expect(server(reply() + String(repeating: " ", count: 2048)) == nil)
    }

    @Test func cleansTheName() {
        #expect(server(reply(name: #"  Wohn\u0007zimmer\n "#))?.name == "Wohnzimmer")
        #expect(server(reply(name: "   "))?.name == "Jularr")
        #expect(server(reply(name: String(repeating: "a", count: 64)))?.name.count == 64)
        #expect(server(reply(name: String(repeating: "a", count: 65)))?.name == "Jularr")
    }
}

struct ServerDisplayTests {
    @Test(arguments: [
        (ServerOrigin(scheme: "https", host: "jularr.example.com", port: 443), "jularr.example.com"),
        (ServerOrigin(scheme: "http", host: "192.0.2.10", port: 8097), "192.0.2.10:8097"),
        (ServerOrigin(scheme: "https", host: "fd00::1", port: 8443), "[fd00::1]:8443")
    ])
    func leavesOutTheSchemeAndItsPort(origin: ServerOrigin, shown: String) {
        #expect(origin.display == shown)
    }
}

struct PublicAddressTests {
    private let home = ServerOrigin(scheme: "http", host: "10.0.0.5", port: 8097)
    private let homeText = "http://10.0.0.5:8097"
    private let domain = "https://jularr.example.com"

    /// Each known server names the address given for it; the others do not answer.
    private func find(_ servers: [String: String?], from found: ServerOrigin? = nil) async -> String? {
        await PublicAddress.of(found ?? home) { origin in
            guard let named = servers[origin.string] else { throw APIError.unreachable }
            return named
        }?.string
    }

    @Test func isTakenWhenTheServerThereNamesItself() async {
        #expect(await find([homeText: "\(domain)/", domain: "\(domain)/"]) == domain)
    }

    @Test func theHomeAddressStaysWithoutAUsableOne() async {
        #expect(await find([homeText: nil]) == nil)
        #expect(await find([homeText: domain]) == nil)
        #expect(await find([homeText: domain, domain: "https://other.example.com"]) == nil)
        #expect(await find([:]) == nil)
        #expect(await find([homeText: "\(domain)/jularr"]) == nil)
        #expect(await find([homeText: "jularr.example.com"]) == nil)
    }

    @Test func neverPlainHttpToAPublicName() async {
        let plain = "http://jularr.example.com"
        #expect(await find([homeText: plain, plain: plain]) == nil)
        #expect(await find([homeText: "http://media.local", "http://media.local": "http://media.local"]) == "http://media.local")
    }

    @Test func anAddressFromOutsideIsNotAsked() async {
        let other = "https://other.example.com"
        #expect(await find([domain: other, other: other], from: ServerOrigin(scheme: "https", host: "jularr.example.com")) == nil)
    }
}
