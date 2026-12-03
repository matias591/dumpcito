import SwiftUI

/// A pan-fried gyoza with a face: pleated top, golden crispy bottom, steam when something is up.
struct DumplingPainter: CompanionPainter {
    var shadowWidth: Double { 40 }

    private static let a = CGPoint(x: -26, y: -5), apex = CGPoint(x: 0, y: -33), b = CGPoint(x: 26, y: -5)
    private static let l1 = CGPoint(x: -30, y: -22), l2 = CGPoint(x: -14, y: -33)
    private static let r1 = CGPoint(x: 14, y: -33), r2 = CGPoint(x: 30, y: -22)

    private static func shape() -> Path {
        var p = Path()
        p.move(to: a)
        p.addCurve(to: apex, control1: l1, control2: l2)
        p.addCurve(to: b, control1: r1, control2: r2)
        p.addCurve(to: a, control1: CGPoint(x: 22, y: 3), control2: CGPoint(x: -22, y: 3))
        p.closeSubpath()
        return p
    }

    /// Point on the pleated top edge, u in 0...1 from the left tip to the right tip.
    private static func top(_ u: Double) -> CGPoint {
        u < 0.5 ? Kit.cubic(a, l1, l2, apex, u * 2) : Kit.cubic(apex, r1, r2, b, (u - 0.5) * 2)
    }

    private let dough1 = Kit.color(0xFFF8EA), dough2 = Kit.color(0xF2DAB0), edge = Kit.color(0xCFA96B)
    private let ink = Kit.color(0x3A2A1E), blush = Kit.color(0xFF8FA3)

    func paint(_ c: inout GraphicsContext, _ f: CompanionFrame) {
        let s = f.state, t = f.t, e = f.e
        steam(&c, f)

        let body = Self.shape()
        c.fill(body, with: .linearGradient(Gradient(colors: [dough1, dough2]), startPoint: CGPoint(x: 0, y: -34), endPoint: CGPoint(x: 0, y: 2)))

        // Golden pan-fried bottom, clipped to the body.
        do {
            var g = c; g.clip(to: body)
            var w = Path()
            w.move(to: CGPoint(x: -30, y: 6)); w.addLine(to: CGPoint(x: -30, y: -8))
            for i in 0...30 { let x = -30 + Double(i) * 2; w.addLine(to: CGPoint(x: x, y: -7.5 + 1.4 * sin(x * 0.55))) }
            w.addLine(to: CGPoint(x: 30, y: 6)); w.closeSubpath()
            g.fill(w, with: .linearGradient(Gradient(colors: [Kit.color(0xF0B45E), Kit.color(0xC9792B)]),
                                            startPoint: CGPoint(x: 0, y: -9), endPoint: CGPoint(x: 0, y: 2)))
            for (x, y) in [(-15.0, -2.0), (-4.0, -3.5), (9.0, -1.5), (18.0, -4.0)] {
                g.fill(Kit.ellipse(x, y, 2.2, 1.1), with: .color(Kit.color(0x9C5A1E, 0.35)))
            }
        }

        // Pleats along the top edge.
        var ridge = Path()
        for i in 0...24 { let p = Self.top(Double(i) / 24); if i == 0 { ridge.move(to: p) } else { ridge.addLine(to: p) } }
        let happy = s == .finished || s == .sent
        for i in 1..<9 {
            let u = Double(i) / 9, p = Self.top(u)
            var dx = -p.x, dy = -14 - p.y
            let n = max(0.001, (dx * dx + dy * dy).squareRoot()); dx /= n; dy /= n
            let len = 5.2 + (f.motion && happy ? 1.1 * sin(t * 9 + Double(i)) : 0)
            var q = Path(); q.move(to: p)
            q.addQuadCurve(to: CGPoint(x: p.x + dx * len, y: p.y + dy * len), control: CGPoint(x: p.x + dx * len * 0.5 + dy * 1.1, y: p.y + dy * len * 0.5 - dx * 1.1))
            c.stroke(q, with: .color(edge.opacity(0.9)), style: StrokeStyle(lineWidth: 1.1, lineCap: .round))
        }
        c.stroke(ridge, with: .color(edge), style: StrokeStyle(lineWidth: 1.3, lineCap: .round))
        c.stroke(body, with: .color(edge.opacity(0.55)), lineWidth: 0.8)
        c.fill(Kit.ellipse(-13, -26, 5, 2.2, rot: -0.55), with: .color(.white.opacity(0.55)))

        face(&c, f)

        switch s {
        case .finished, .sent: Kit.sparkles(&c, e: e, color: Kit.color(0xFFC83D))
        case .needs: Kit.bang(&c, x: 0, y: -44 - (f.motion ? 2 * abs(sin(t * 5)) : 0), on: Int(e / 0.45) % 2 == 0 || !f.motion)
        case .sleep: Kit.zzz(&c, e: e, x: 18, y: -26, color: Kit.color(0x8A93A8))
        default: break
        }
    }

    private func steam(_ c: inout GraphicsContext, _ f: CompanionFrame) {
        // How strongly steam shows: always for meeting/needs/listening, otherwise only right after a puff.
        let amount: Double
        switch f.state {
        case .meeting, .needs: amount = 1
        case .listening: amount = 0.5 + f.level * 0.5
        case .finished: amount = f.e < 1.6 ? 1 : 0
        case .sleep: amount = 0
        default: amount = f.puffAge < 2.4 ? sin(.pi * Kit.clamp(f.puffAge / 2.4)) : 0
        }
        guard amount > 0.02 else { return }
        for i in 0..<3 {
            let ph = (f.t * 0.55 + Double(i) / 3).truncatingRemainder(dividingBy: 1)
            let x0 = (Double(i) - 1) * 9, rise = ph * 16
            var w = Path(); w.move(to: CGPoint(x: x0, y: -35 - rise))
            w.addCurve(to: CGPoint(x: x0 + 1, y: -45 - rise), control1: CGPoint(x: x0 + 4 * sin(f.t * 2 + Double(i)), y: -38 - rise),
                       control2: CGPoint(x: x0 - 4 * sin(f.t * 2 + Double(i)), y: -42 - rise))
            c.stroke(w, with: .color(Color(red: 0.86, green: 0.88, blue: 0.94).opacity(0.75 * amount * sin(.pi * ph))),
                     style: StrokeStyle(lineWidth: 2, lineCap: .round))
        }
    }

    private func face(_ c: inout GraphicsContext, _ f: CompanionFrame) {
        let s = f.state, e = f.e
        let ex = f.gazeX * 1.5, ey = f.gazeY * 1.1
        let eyeY = -17.0, eyeX = 8.5
        let wide = s == .meeting || s == .needs || s == .listening
        let happy = s == .finished || s == .sent

        // Cheeks.
        let cheek = blush.opacity(happy ? 0.9 : 0.55)
        for sx in [-1.0, 1.0] { c.fill(Kit.ellipse(sx * 15, -11.5, 3.4, 2.1), with: .color(cheek)) }

        // Eyes.
        for sx in [-1.0, 1.0] {
            let x = sx * eyeX
            if s == .error {
                var p = Path()
                p.move(to: CGPoint(x: x - 2.2, y: eyeY - 2.2)); p.addLine(to: CGPoint(x: x + 2.2, y: eyeY + 2.2))
                p.move(to: CGPoint(x: x + 2.2, y: eyeY - 2.2)); p.addLine(to: CGPoint(x: x - 2.2, y: eyeY + 2.2))
                c.stroke(p, with: .color(ink), style: StrokeStyle(lineWidth: 1.6, lineCap: .round))
            } else if happy {
                var p = Path(); p.move(to: CGPoint(x: x - 2.6, y: eyeY + 1.4))
                p.addQuadCurve(to: CGPoint(x: x + 2.6, y: eyeY + 1.4), control: CGPoint(x: x, y: eyeY - 3.4))
                c.stroke(p, with: .color(ink), style: StrokeStyle(lineWidth: 1.7, lineCap: .round))
            } else if f.blink > 0.85 {
                var p = Path(); p.move(to: CGPoint(x: x - 2.4, y: eyeY))
                p.addQuadCurve(to: CGPoint(x: x + 2.4, y: eyeY), control: CGPoint(x: x, y: eyeY + (s == .sleep ? 2.4 : 1.2)))
                c.stroke(p, with: .color(ink), style: StrokeStyle(lineWidth: 1.5, lineCap: .round))
            } else {
                let rx = wide ? 2.6 : 2.1, ry = (wide ? 3.3 : 2.7) * (1 - f.blink * 0.9)
                c.fill(Kit.ellipse(x + ex, eyeY + ey, rx, ry), with: .color(ink))
                c.fill(Kit.ellipse(x + ex - 0.7, eyeY + ey - 0.9, 0.8, 0.8), with: .color(.white.opacity(0.9)))
            }
        }
        if s == .needs {
            for sx in [-1.0, 1.0] {
                var p = Path(); p.move(to: CGPoint(x: sx * 12.4, y: -22)); p.addLine(to: CGPoint(x: sx * 5.6, y: -24.6))
                c.stroke(p, with: .color(ink), style: StrokeStyle(lineWidth: 1.3, lineCap: .round))
            }
            let d = (e * 1.2).truncatingRemainder(dividingBy: 1)
            c.fill(Kit.ellipse(19, -25 + d * 7, 1.5, 2.1), with: .color(Kit.color(0x6EC1FF, 1 - d * 0.7)))
        }

        // Mouth.
        let my = -10.5
        switch s {
        case .listening:
            let h = 0.9 + f.level * 3.6
            c.fill(Kit.ellipse(0, my + 0.5, 2.2 + f.level * 0.8, h), with: .color(ink))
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
