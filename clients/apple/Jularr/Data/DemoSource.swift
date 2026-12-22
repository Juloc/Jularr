import Foundation

struct DemoSource: TitleSource {
    func catalog() throws -> Catalog {
        guard let url = Bundle.main.url(forResource: "demo", withExtension: "json") else {
            throw CocoaError(.fileNoSuchFile)
        }
        return try Catalog.parse(Data(contentsOf: url))
    }
}
