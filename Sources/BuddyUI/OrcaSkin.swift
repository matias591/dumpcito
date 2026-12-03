import SwiftUI

/// A plush orca: black body, white belly, white eye patches, a dorsal fin and a blowhole that sprays when something is up.
struct OrcaPainter: CompanionPainter {
    var shadowWidth: Double { 42 }

    private let black1 = Kit.color(0x3B4258), black2 = Kit.color(0x11141C), rim = Kit.color(0x5A6482)
    private let white1 = Kit.color(0xFFFFFF), white2 = Kit.color(0xD9E0EC), ink = Kit.color(0x0E1017)
    private let water = Kit.color(0x9BD8FF)

    func paint(_ c: inout GraphicsContext, _ f: CompanionFrame) {
        let s = f.state, t = f.t, e = f.e
        let wave: Double
        switch s {
        case .finished, .sent: wave = f.motion ? sin(e * 14) * 0.55 * Kit.clamp(1.6 - e) : 0
        case .needs: wave = f.motion ? sin(e * 10) * 0.35 : 0
        case .listening: wave = 0.15 * f.level
        default: wave = 0
        }
        let up = (s == .finished || s == .sent) ? 0.7 : (s == .needs ? 0.5 : 0)

        // Tail flukes peek out at the feet.
        for sx in [-1.0, 1.0] {
            let sway = f.motion && s != .sleep ? 0.12 * sin(t * 3 + sx) * (s == .idle ? 0 : 1) : 0
            c.fill(Kit.ellipse(sx * 10.5, -1.4, 6.2, 2.8, rot: sx * (0.22 + sway)), with: .color(black2))
        }

        // Dorsal fin.
        var fin = Path()
        fin.move(to: CGPoint(x: -6.5, y: -41))
        fin.addQuadCurve(to: CGPoint(x: 2.5, y: -58), control: CGPoint(x: -4, y: -51))
        fin.addQuadCurve(to: CGPoint(x: 8, y: -41), control: CGPoint(x: 6.5, y: -50))
        fin.closeSubpath()
        c.fill(fin, with: .linearGradient(Gradient(colors: [black1, black2]), startPoint: CGPoint(x: 0, y: -58), endPoint: CGPoint(x: 0, y: -40)))

        // Body.
        let body = Kit.ellipse(0, -21, 21.5, 23)
        c.fill(body, with: .linearGradient(Gradient(colors: [black1, black2]), startPoint: CGPoint(x: 0, y: -44), endPoint: CGPoint(x: 0, y: 2)))
        c.stroke(body, with: .color(rim.opacity(0.45)), lineWidth: 0.7)
        c.fill(Kit.ellipse(-11, -37, 6, 2.4, rot: -0.5), with: .color(.white.opacity(0.18)))

        // Belly.
        do {
            var g = c; g.clip(to: body)
            let belly = Kit.ellipse(0, -9, 14.5, 17)
            g.fill(belly, with: .linearGradient(Gradient(colors: [white1, white2]), startPoint: CGPoint(x: 0, y: -26), endPoint: CGPoint(x: 0, y: 2)))
        }

        // Flippers (in front, lighter rim so they read against the body).
        for sx in [-1.0, 1.0] {
            let ang = -sx * (0.55 + up + wave)
            let flip = Kit.ellipse(0, 6.5, 3.4, 8.2).applying(CGAffineTransform(rotationAngle: ang).concatenating(CGAffineTransform(translationX: sx * 19, y: -19)))
            c.fill(flip, with: .linearGradient(Gradient(colors: [black1, black2]), startPoint: CGPoint(x: sx * 19, y: -26), endPoint: CGPoint(x: sx * 26, y: -6)))
            c.stroke(flip, with: .color(rim.opacity(0.8)), lineWidth: 0.8)
        }

        // Blowhole.
        c.fill(Kit.ellipse(-7.5, -43, 2.4, 0.9), with: .color(Kit.color(0x070810)))

        face(&c, f)
        spout(&c, f)

        switch s {
        case .finished, .sent: Kit.sparkles(&c, e: e, color: Kit.color(0x7FD3FF), spread: 1.05)
        case .needs: Kit.bang(&c, x: 22, y: -48 - (f.motion ? 2 * abs(sin(t * 5)) : 0), on: Int(e / 0.45) % 2 == 0 || !f.motion)
        case .sleep: Kit.zzz(&c, e: e, x: 14, y: -44, color: Kit.color(0x8A93A8))
        default: break
        }
    }

    private func spout(_ c: inout GraphicsContext, _ f: CompanionFrame) {
        let amount: Double
        switch f.state {
        case .needs, .meeting: amount = 1
        case .listening: amount = 0.35 + f.level * 0.65
        case .finished: amount = f.e < 1.8 ? 1 : 0
        case .sleep: amount = 0
        default: amount = f.puffAge < 2.4 ? sin(.pi * Kit.clamp(f.puffAge / 2.4)) : 0
        }
        guard amount > 0.02 else { return }
        let n = 9
        for i in 0..<n {
            let ph = (f.t * 1.25 + Double(i) / Double(n)).truncatingRemainder(dividingBy: 1)
            let side = Kit.hash(Double(i) + 3) * 2 - 1
            let x = -7.5 + side * ph * 9
            let y = -44 - (ph * (1 - ph)) * 4 * (14 + 7 * amount)
            let r = (1.9 - ph * 0.8) * (0.6 + 0.4 * amount)
            c.fill(Kit.ellipse(x, y, r, r), with: .color(water.opacity(amount * (1 - ph * 0.6))))
        }
    }

    private func face(_ c: inout GraphicsContext, _ f: CompanionFrame) {
        let s = f.state, e = f.e
        let happy = s == .finished || s == .sent
        let wide = s == .meeting || s == .needs || s == .listening

        // White eye patches, tilted up at the outer ends.
        for sx in [-1.0, 1.0] {
            let x = sx * 10.5, y = -32.0
            c.fill(Kit.ellipse(x, y, 6.4, 4.4, rot: sx * 0.35), with: .color(.white))
            let ex = f.gazeX * 1.5, ey = f.gazeY * 1.0
            if s == .error {
                var p = Path()
                p.move(to: CGPoint(x: x - 2, y: y - 2)); p.addLine(to: CGPoint(x: x + 2, y: y + 2))
                p.move(to: CGPoint(x: x + 2, y: y - 2)); p.addLine(to: CGPoint(x: x - 2, y: y + 2))
                c.stroke(p, with: .color(ink), style: StrokeStyle(lineWidth: 1.5, lineCap: .round))
            } else if happy {
                var p = Path(); p.move(to: CGPoint(x: x - 2.6, y: y + 1.3))
                p.addQuadCurve(to: CGPoint(x: x + 2.6, y: y + 1.3), control: CGPoint(x: x, y: y - 3.3))
                c.stroke(p, with: .color(ink), style: StrokeStyle(lineWidth: 1.6, lineCap: .round))
            } else if f.blink > 0.85 {
                var p = Path(); p.move(to: CGPoint(x: x - 2.4, y: y))
                p.addQuadCurve(to: CGPoint(x: x + 2.4, y: y), control: CGPoint(x: x, y: y + (s == .sleep ? 2.3 : 1.2)))
                c.stroke(p, with: .color(ink), style: StrokeStyle(lineWidth: 1.4, lineCap: .round))
            } else {
                let r = wide ? 2.7 : 2.3
                c.fill(Kit.ellipse(x + ex, y + ey, r, r * (1 - f.blink * 0.9)), with: .color(ink))
                c.fill(Kit.ellipse(x + ex - 0.8, y + ey - 0.9, 0.85, 0.85), with: .color(.white))
            }
        }
        if s == .needs {
            for sx in [-1.0, 1.0] {
                var p = Path(); p.move(to: CGPoint(x: sx * 15.5, y: -38.5)); p.addLine(to: CGPoint(x: sx * 7, y: -40.5))
                c.stroke(p, with: .color(Kit.color(0xE8EDF7)), style: StrokeStyle(lineWidth: 1.2, lineCap: .round))
            }
        }

        // Cheeks and mouth on the belly.
        let cheek = Kit.color(0xFF8FA3, happy ? 0.85 : 0.5)
        for sx in [-1.0, 1.0] { c.fill(Kit.ellipse(sx * 10.5, -14, 3.2, 2, rot: 0), with: .color(cheek)) }
        let my = -15.0
        switch s {
        case .listening:
            let h = 0.9 + f.level * 3.4
            c.fill(Kit.ellipse(0, my + 0.5, 2.1 + f.level * 0.8, h), with: .color(ink))
            c.fill(Kit.ellipse(0, my + 0.5 + h * 0.45, 1.4, h * 0.4), with: .color(Kit.color(0xFF7A8A)))
        case .finished, .sent:
            var p = Path(); p.move(to: CGPoint(x: -4, y: my - 1))
            p.addQuadCurve(to: CGPoint(x: 4, y: my - 1), control: CGPoint(x: 0, y: my + 7))
            p.closeSubpath()
            c.fill(p, with: .color(ink))
            c.fill(Kit.ellipse(0, my + 2.4, 1.9, 1.1), with: .color(Kit.color(0xFF7A8A)))
        case .needs:
            c.fill(Kit.ellipse(0, my + 1, 1.7, 2.1), with: .color(ink))
        case .error:
            var p = Path(); p.move(to: CGPoint(x: -4, y: my + 1.5))
            for i in 1...8 { p.addLine(to: CGPoint(x: -4 + Double(i), y: my + 1.5 + (i % 2 == 0 ? 0 : -1.5))) }
            c.stroke(p, with: .color(ink), style: StrokeStyle(lineWidth: 1.3, lineCap: .round, lineJoin: .round))
        case .sleep:
            let br = 0.6 + 0.5 * sin(e * 1.6)
            c.fill(Kit.ellipse(0, my + 1, 1.2 + br * 0.4, 0.9 + br * 0.6), with: .color(ink))
        case .wake:
            let yawn = e < 1.4 ? sin(.pi * Kit.clamp(e / 1.4)) : 0
            c.fill(Kit.ellipse(0, my + 1, 2 + yawn, 1 + yawn * 3.4), with: .color(ink))
        default:
            var p = Path(); p.move(to: CGPoint(x: -3, y: my))
            p.addQuadCurve(to: CGPoint(x: 3, y: my), control: CGPoint(x: 0, y: my + 3.4))
            c.stroke(p, with: .color(ink), style: StrokeStyle(lineWidth: 1.4, lineCap: .round))
        }
    }
}
