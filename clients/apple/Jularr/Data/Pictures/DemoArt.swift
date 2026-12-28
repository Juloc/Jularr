import UIKit

/// The demo titles' pictures: drawn here, so the demo shows nobody else's artwork and needs no network.
enum DemoArt {
    enum Motif: String, Decodable, CaseIterable, Sendable { case mountains, sea, city, forest, space, dunes, lanterns, boats }

    static let scheme = "demo-art"

    /// Everything a drawing needs is in its address, so the picture store can keep it like any other picture.
    static func url(_ motif: Motif, hue: Double, title: String?) -> URL? {
        var parts = URLComponents()
        parts.scheme = scheme
        parts.host = title == nil ? "wide" : "poster"
        parts.queryItems = [URLQueryItem(name: "motif", value: motif.rawValue), URLQueryItem(name: "hue", value: "\(hue)")]
            + (title.map { [URLQueryItem(name: "title", value: $0)] } ?? [])
        return parts.url
    }

    /// Big enough to fill `target` pixels. Nil for an address that is none of ours.
    static func draw(_ url: URL, filling target: CGSize) -> UIImage? {
        guard url.scheme == scheme, let items = URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems else { return nil }
        func value(_ name: String) -> String? { items.first { $0.name == name }?.value }
        guard let motif = value("motif").flatMap(Motif.init(rawValue:)), let hue = value("hue").flatMap({ Double($0) }) else { return nil }
        let title = value("title")
        let base = title == nil ? CGSize(width: 1280, height: 720) : CGSize(width: 500, height: 750)
        let scale = min(1, max(target.width / base.width, target.height / base.height))
        guard scale > 0 else { return nil }
        let format = UIGraphicsImageRendererFormat()
        format.scale = 1
        format.opaque = true
        let size = CGSize(width: (base.width * scale).rounded(.up), height: (base.height * scale).rounded(.up))
        return UIGraphicsImageRenderer(size: size, format: format).image { context in
            context.cgContext.scaleBy(x: scale, y: scale)
            var scene = Scene(context: context.cgContext, size: base, hue: hue, dice: Dice(state: UInt64(max(0, hue)) + 7))
            scene.draw(motif)
            if let title { scene.write(title) }
        }
    }
}

/// The same numbers every time, so a title keeps its picture.
private struct Dice: RandomNumberGenerator {
    var state: UInt64

    mutating func next() -> UInt64 {
        state = state &* 6_364_136_223_846_793_005 &+ 1_442_695_040_888_963_407
        return state ^ (state >> 31)
    }
}

private struct Scene {
    let context: CGContext
    let size: CGSize
    /// 0 to 360.
    let hue: Double
    var dice: Dice

    private var ground: CGFloat { size.height * 0.62 }

    private func color(_ saturation: Double, _ brightness: Double, turn: Double = 0, alpha: Double = 1) -> UIColor {
        UIColor(hue: ((hue + turn) / 360).truncatingRemainder(dividingBy: 1), saturation: saturation, brightness: brightness, alpha: alpha)
    }

    private mutating func random(_ range: ClosedRange<CGFloat>) -> CGFloat { CGFloat.random(in: range, using: &dice) }

    private func fill(_ color: UIColor, _ path: UIBezierPath) {
        context.setFillColor(color.cgColor)
        context.addPath(path.cgPath)
        context.fillPath()
    }

    private func circle(_ center: CGPoint, _ radius: CGFloat) -> UIBezierPath {
        UIBezierPath(ovalIn: CGRect(x: center.x - radius, y: center.y - radius, width: radius * 2, height: radius * 2))
    }

    mutating func draw(_ motif: DemoArt.Motif) {
        sky(dark: motif == .space || motif == .lanterns || motif == .city)
        switch motif {
        case .mountains:
            sun(at: 0.7)
            for layer in 0..<3 { ridge(layer) }
        case .sea:
            sun(at: 0.5)
            waves()
            lighthouse()
        case .city: skyline()
        case .forest:
            sun(at: 0.3)
            trees()
        case .space:
            stars()
            planet()
        case .dunes:
            sun(at: 0.65)
            for layer in 0..<4 { swell(layer) }
        case .lanterns:
            stars()
            for layer in 0..<2 { swell(layer + 2) }
            lanterns()
        case .boats:
            sun(at: 0.75)
            waves()
            boats()
        }
    }

    private func sky(dark: Bool) {
        let colors = dark ? [color(0.7, 0.14), color(0.6, 0.42, turn: 25)] : [color(0.6, 0.45), color(0.4, 0.92, turn: 35)]
        guard let gradient = CGGradient(colorsSpace: CGColorSpaceCreateDeviceRGB(), colors: colors.map(\.cgColor) as CFArray,
                                        locations: [0, 1]) else { return }
        context.drawLinearGradient(gradient, start: .zero, end: CGPoint(x: 0, y: size.height * 0.75), options: .drawsAfterEndLocation)
    }

    private func sun(at x: CGFloat) {
        let center = CGPoint(x: size.width * x, y: ground - size.height * 0.16)
        fill(color(0.2, 1, turn: 40, alpha: 0.25), circle(center, size.height * 0.16))
        fill(color(0.15, 1, turn: 40), circle(center, size.height * 0.1))
    }

    /// Darker the nearer it is.
    private func layerColor(_ layer: Int) -> UIColor { color(0.55, 0.5 - Double(layer) * 0.12, turn: 10) }

    private mutating func ridge(_ layer: Int) {
        let base = ground + CGFloat(layer) * size.height * 0.1
        let path = UIBezierPath()
        path.move(to: CGPoint(x: 0, y: size.height))
        var x: CGFloat = -size.width * 0.05
        var isPeak = layer.isMultiple(of: 2)
        while x < size.width * 1.1 {
            path.addLine(to: CGPoint(x: x, y: base - (isPeak ? random(0.12...0.26) : random(0...0.06)) * size.height))
            x += random(0.08...0.16) * size.width
            isPeak.toggle()
        }
        path.addLine(to: CGPoint(x: size.width * 1.1, y: size.height))
        path.close()
        fill(layerColor(layer), path)
    }

    private mutating func swell(_ layer: Int) {
        let base = ground + CGFloat(layer) * size.height * 0.09 - size.height * 0.04
        let bend = random(0.06...0.14) * size.height * (layer.isMultiple(of: 2) ? 1 : -1)
        let path = UIBezierPath()
        path.move(to: CGPoint(x: 0, y: base))
        path.addCurve(to: CGPoint(x: size.width, y: base), controlPoint1: CGPoint(x: size.width * 0.35, y: base - bend),
                      controlPoint2: CGPoint(x: size.width * 0.65, y: base + bend))
        path.addLine(to: CGPoint(x: size.width, y: size.height))
        path.addLine(to: CGPoint(x: 0, y: size.height))
        path.close()
        fill(layerColor(layer), path)
    }

    private mutating func waves() {
        fill(color(0.6, 0.4), UIBezierPath(rect: CGRect(x: 0, y: ground, width: size.width, height: size.height - ground)))
        for _ in 0..<26 {
            let width = random(0.08...0.3) * size.width
            let line = CGRect(x: random(-0.1...0.95) * size.width, y: random(0.01...0.36) * size.height + ground, width: width, height: 4)
            fill(color(0.3, 0.9, turn: 30, alpha: 0.3), UIBezierPath(roundedRect: line, cornerRadius: 2))
        }
    }

    private func lighthouse() {
        let foot = CGPoint(x: size.width * 0.22, y: ground + size.height * 0.03)
        let height = size.height * 0.3
        let dark = color(0.6, 0.16)
        let beam = UIBezierPath()
        beam.move(to: CGPoint(x: foot.x, y: foot.y - height))
        beam.addLine(to: CGPoint(x: size.width, y: foot.y - height * 1.35))
        beam.addLine(to: CGPoint(x: size.width, y: foot.y - height * 0.8))
        beam.close()
        fill(color(0.1, 1, turn: 40, alpha: 0.35), beam)
        let tower = UIBezierPath()
        tower.move(to: CGPoint(x: foot.x - height * 0.11, y: foot.y))
        tower.addLine(to: CGPoint(x: foot.x - height * 0.06, y: foot.y - height))
        tower.addLine(to: CGPoint(x: foot.x + height * 0.06, y: foot.y - height))
        tower.addLine(to: CGPoint(x: foot.x + height * 0.11, y: foot.y))
        tower.close()
        fill(dark, tower)
        fill(dark, UIBezierPath(ovalIn: CGRect(x: foot.x - height * 0.5, y: foot.y - height * 0.08, width: height, height: height * 0.22)))
    }

    private mutating func skyline() {
        for layer in 0..<2 {
            var x: CGFloat = 0
            while x < size.width {
                let width = random(0.07...0.14) * size.height
                let top = ground - random(0.02...0.34) * size.height + CGFloat(layer) * size.height * 0.16
                fill(color(0.6, layer == 0 ? 0.26 : 0.12), UIBezierPath(rect: CGRect(x: x, y: top, width: width, height: size.height - top)))
                if layer == 1 { windows(CGRect(x: x, y: top, width: width, height: size.height - top)) }
                x += width + 3
            }
        }
    }

    private mutating func windows(_ house: CGRect) {
        for row in 0..<Int(house.height / 26) {
            for column in 0..<Int(house.width / 20) where random(0...1) > 0.6 {
                let window = CGRect(x: house.minX + 7 + CGFloat(column) * 20, y: house.minY + 12 + CGFloat(row) * 26, width: 8, height: 12)
                fill(color(0.45, 1, turn: 60, alpha: 0.85), UIBezierPath(rect: window))
            }
        }
    }

    private mutating func trees() {
        for layer in 0..<3 {
            let base = ground + CGFloat(layer + 1) * size.height * 0.1
            var x: CGFloat = -20
            while x < size.width + 20 {
                let height = random(0.18...0.34) * size.height
                let tree = UIBezierPath()
                tree.move(to: CGPoint(x: x, y: base - height))
                tree.addLine(to: CGPoint(x: x - height * 0.2, y: base))
                tree.addLine(to: CGPoint(x: x + height * 0.2, y: base))
                tree.close()
                fill(layerColor(layer), tree)
                x += random(0.05...0.11) * size.height
            }
            fill(layerColor(layer), UIBezierPath(rect: CGRect(x: 0, y: base - 1, width: size.width, height: size.height - base + 1)))
        }
    }

    private mutating func stars() {
        for _ in 0..<90 {
            let place = CGPoint(x: random(0...1) * size.width, y: random(0...0.8) * size.height)
            let radius = random(1...3)
            let light = random(0.3...0.9)
            fill(UIColor(white: 1, alpha: light), circle(place, radius))
        }
    }

    private func planet() {
        let center = CGPoint(x: size.width * 0.64, y: size.height * 0.4)
        let radius = size.height * 0.2
        fill(color(0.55, 0.85, turn: 40), circle(center, radius))
        context.saveGState()
        context.addPath(circle(center, radius).cgPath)
        context.clip()
        fill(color(0.7, 0.3, alpha: 0.55), circle(CGPoint(x: center.x + radius * 0.5, y: center.y + radius * 0.35), radius * 1.05))
        context.restoreGState()
        context.setStrokeColor(color(0.2, 1, turn: 60, alpha: 0.8).cgColor)
        context.setLineWidth(7)
        context.strokeEllipse(in: CGRect(x: center.x - radius * 1.6, y: center.y - radius * 0.3, width: radius * 3.2, height: radius * 0.6))
    }

    private mutating func lanterns() {
        for _ in 0..<9 {
            let place = CGPoint(x: random(0.06...0.94) * size.width, y: random(0.1...0.62) * size.height)
            let radius = random(0.018...0.045) * size.height
            fill(color(0.6, 1, turn: 50, alpha: 0.2), circle(place, radius * 2.2))
            fill(color(0.5, 1, turn: 50), circle(place, radius))
        }
    }

    private mutating func boats() {
        for (x, y, length) in [(0.28, 0.12, 0.2), (0.62, 0.2, 0.3), (0.85, 0.07, 0.12)] as [(CGFloat, CGFloat, CGFloat)] {
            let place = CGPoint(x: size.width * x, y: ground + size.height * y)
            let width = size.height * length
            let hull = UIBezierPath()
            hull.move(to: CGPoint(x: place.x - width / 2, y: place.y - width * 0.18))
            hull.addLine(to: CGPoint(x: place.x + width / 2, y: place.y - width * 0.18))
            hull.addLine(to: CGPoint(x: place.x + width * 0.3, y: place.y + width * 0.06))
            hull.addLine(to: CGPoint(x: place.x - width * 0.3, y: place.y + width * 0.06))
            hull.close()
            fill(color(0.1, 0.98, turn: 30), hull)
            let sail = UIBezierPath()
            sail.move(to: CGPoint(x: place.x, y: place.y - width * 0.6))
            sail.addLine(to: CGPoint(x: place.x + width * 0.26, y: place.y - width * 0.2))
            sail.addLine(to: CGPoint(x: place.x - width * 0.26, y: place.y - width * 0.2))
            sail.close()
            fill(color(0.18, 0.88, turn: 30), sail)
        }
    }

    /// The name at the foot of a poster, on a darker ground.
    func write(_ title: String) {
        let clear = [UIColor(white: 0, alpha: 0).cgColor, UIColor(white: 0, alpha: 0.65).cgColor] as CFArray
        if let gradient = CGGradient(colorsSpace: CGColorSpaceCreateDeviceRGB(), colors: clear, locations: [0, 1]) {
            context.drawLinearGradient(gradient, start: CGPoint(x: 0, y: size.height * 0.5), end: CGPoint(x: 0, y: size.height), options: [])
        }
        let style = NSMutableParagraphStyle()
        style.alignment = .center
        let text = NSAttributedString(string: title, attributes: [
            .font: UIFont.systemFont(ofSize: title.count > 24 ? 44 : 56, weight: .heavy), .foregroundColor: UIColor.white,
            .paragraphStyle: style
        ])
        let width = size.width - 60
        let height = text.boundingRect(with: CGSize(width: width, height: size.height), options: .usesLineFragmentOrigin, context: nil).height
        text.draw(with: CGRect(x: 30, y: size.height - 48 - height, width: width, height: height), options: .usesLineFragmentOrigin, context: nil)
    }
}
