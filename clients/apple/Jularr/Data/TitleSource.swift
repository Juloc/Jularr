/// Where titles come from. The server source comes later; today only the demo data implements it.
protocol TitleSource: Sendable {
    func catalog() throws -> Catalog
}
