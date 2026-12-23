import Foundation
import Testing
@testable import Jularr

struct AccentTests {
    @Test func storedChoiceElseNeutral() {
        for choice in AccentChoice.allCases { #expect(AccentChoice(stored: choice.rawValue) == choice) }
        #expect(AccentChoice(stored: nil) == .neutral)
        #expect(AccentChoice(stored: "gone") == .neutral)
        #expect(AppearanceChoice(stored: "gone") == .automatic)
    }

    @Test func neutralIsTheSystemsColour() {
        #expect(AccentChoice.neutral.colour == nil)
        #expect(AccentChoice.neutral.colourOnLight == nil)
    }

    @Test func contrastRatio() {
        let black = RGB(hex: 0x000000)
        #expect(abs(black.contrast(with: .white) - 21) < 0.01)
        #expect(abs(RGB.white.contrast(with: .white) - 1) < 0.01)
    }

    @Test(arguments: AccentChoice.allCases.filter { $0 != .neutral })
    func readableInLightAndDark(choice: AccentChoice) throws {
        let light = try #require(choice.colourOnLight)
        let dark = try #require(choice.colour)
        #expect(light.contrast(with: .white) >= 4.5)
        #expect(dark.contrast(with: RGB(hex: 0x000000)) >= 4.5)
    }
}

struct PersonRoleTests {
    @Test func roleAndPart() {
        #expect(PersonRoles.line(roleID: 1, credit: " Ryland Grace ") == PersonRoles(role: .actor, credit: "Ryland Grace"))
        #expect(PersonRoles.line(roleID: 3, credit: "") == PersonRoles(role: .director))
        #expect(PersonRoles.line(roleID: 99, credit: nil) == PersonRoles())
        #expect(PersonRoles.line(roleID: nil, credit: "  ") == PersonRoles())
    }
}

struct StatisticsTests {
    @Test func finishedByType() {
        let statistics = ViewingStatistics(completed: [.init(mediaTypeID: 2, count: 4), .init(mediaTypeID: 1, count: 2),
                                                       .init(mediaTypeID: 3, count: 9), .init(mediaTypeID: 2, count: 1)])
        #expect(statistics.episodes == 5)
        #expect(statistics.films == 2)
        #expect(!statistics.isEmpty)
        #expect(ViewingStatistics().isEmpty)
        #expect(ViewingStatistics(completed: [.init(mediaTypeID: 3, count: 9)]).isEmpty)
    }

    @Test(arguments: [(Int64(-5), 0, 0), (59_999, 0, 0), (2_700_000, 0, 45), (26_400_000, 7, 20)])
    func watchTime(milliseconds: Int64, hours: Int, minutes: Int) {
        let time = WatchTime(milliseconds: milliseconds)
        #expect(time.hours == hours)
        #expect(time.minutes == minutes)
    }
}

struct DeviceSessionTests {
    @Test func otherDevicesNewestFirst() {
        func session(_ id: String, _ day: Double, current: Bool = false) -> DeviceSession {
            DeviceSession(id: id, createdAt: Date(timeIntervalSince1970: day * 86_400), isCurrent: current)
        }
        let sessions = [session("a", 1), session("this", 3, current: true), session("b", 2)]
        #expect(sessions.others.map(\.id) == ["b", "a"])
    }
}
