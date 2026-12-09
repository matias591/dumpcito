import SwiftUI

/// A plush puppy: golden fur, big floppy ears that perk up when it needs you, a wagging tail, tongue out when happy and panting while listening.
struct DogPainter: CompanionPainter {
    var shadowWidth: Double { 40 }

    private let fur = Kit.color(0xE6AE66), furDark = Kit.color(0xC98B4B), ear = Kit.color(0x9A6234), earRim = Kit.color(0x7A4A26)
    private let cream = Kit.color(0xFFF1DA), ink = Kit.color(0x2A1A12), nose = Kit.color(0x3A2218), pink = Kit.color(0xFF7A8A)

    private func rotated(_ p: Path, _ ang: Double, _ x: Double, _ y: Double) -> Path {
        p.applying(CGAffineTransform(rotationAngle: ang).concatenating(CGAffineTransform(translationX: x, y: y)))
    }

    func paint(_ c: inout GraphicsContext, _ f: CompanionFrame) {
        let s = f.state, t = f.t, e = f.e
        let happy = s == .finished || s == .sent

        // Tail, behind the body, wagging at the right hip.
        let wag: Double
        switch s {
        case .finished, .sent: wag = f.motion ? sin(t * 17) * 0.55 : 0
        case .needs, .meeting: wag = f.motion ? sin(t * 10) * 0.35 : 0
        case .listening: wag = f.motion ? sin(t * 6) * 0.25 : 0
        case .idle, .wake: wag = f.motion ? sin(t * 2.4) * 0.14 : 0
        default: wag = 0
        }
        let tailAng = (s == .sleep || s == .error ? 0.35 : 0.8) + wag
        let tail = rotated(Kit.ellipse(0, -9, 3.8, 10.5), tailAng, 13, -8)
        c.fill(tail, with: .color(furDark))
        c.fill(rotated(Kit.ellipse(0, -16.5, 3.2, 3.4), tailAng, 13, -8), with: .color(cream))

        // Back feet, body, belly, front paws.
        for sx in [-1.0, 1.0] { c.fill(Kit.ellipse(sx * 11.5, -1.8, 4.8, 2.7), with: .color(furDark)) }
        let body = Kit.ellipse(0, -13.5, 15.5, 12.5)
        c.fill(body, with: .color(fur))
        do {
            var g = c; g.clip(to: body)
            g.fill(Kit.ellipse(0, -9, 9.5, 9.5), with: .color(cream))
        }
        c.stroke(body, with: .color(furDark.opacity(0.55)), lineWidth: 0.7)
        for sx in [-1.0, 1.0] {
            let paw = Kit.ellipse(sx * 7, -3.4, 4.9, 3.4)
            c.fill(paw, with: .color(cream))
            c.stroke(paw, with: .color(furDark.opacity(0.7)), lineWidth: 0.7)
            c.fill(Kit.ellipse(sx * 7, -2.4, 0.5, 0.5), with: .color(furDark))
        }

        // Head with an eye patch.
        let head = Kit.ellipse(0, -31, 20.5, 17)
        c.fill(head, with: .color(fur))
        do {
            var g = c; g.clip(to: head)
            g.fill(Kit.ellipse(9.5, -34, 7.5, 7, rot: 0.2), with: .color(ear))
        }
        c.stroke(head, with: .color(furDark.opacity(0.55)), lineWidth: 0.7)
        c.fill(Kit.ellipse(-8, -42.5, 5.5, 2, rot: -0.35), with: .color(.white.opacity(0.22)))

        // Floppy ears: hang down, lift when it listens, perk right up when it needs you.
        let perk: Double
        switch s {
        case .needs: perk = f.motion ? Kit.clamp(e / 0.2) : 1
        case .listening: perk = 0.5 + 0.25 * f.level
        case .meeting: perk = 0.7
        case .finished, .sent: perk = 0.3
        default: perk = 0
        }
        let droop = (s == .sleep || s == .error) ? 0.18 : 0
        for sx in [-1.0, 1.0] {
            let twitch = f.motion && perk > 0.6 ? 0.06 * sin(t * 13 + sx) : 0
            let cy = 7 - 12 * perk, ry = 9.8 - 1.4 * perk
            let ang = -sx * (0.3 + droop - 0.5 * perk + twitch)
            let p = rotated(Kit.ellipse(0, cy, 5.9, ry), ang, sx * 14.5, -42)
            c.fill(p, with: .color(ear))
            c.stroke(p, with: .color(earRim.opacity(0.8)), lineWidth: 0.7)
        }

        face(&c, f, happy: happy)

        switch s {
        case .finished, .sent: Kit.sparkles(&c, e: e, color: Kit.color(0xFFC857), spread: 1.05)
        case .needs: Kit.bang(&c, x: 23, y: -45 - (f.motion ? 2 * abs(sin(t * 5)) : 0), on: Int(e / 0.45) % 2 == 0 || !f.motion)
        case .sleep: Kit.zzz(&c, e: e, x: 15, y: -46, color: Kit.color(0x8A93A8))
        default: break
        }
    }

    private func face(_ c: inout GraphicsContext, _ f: CompanionFrame, happy: Bool) {
        let s = f.state, e = f.e
        let wide = s == .meeting || s == .needs || s == .listening

        // Muzzle and nose.
        c.fill(Kit.ellipse(0, -24.5, 9.8, 7.2), with: .color(cream))
        c.fill(Kit.ellipse(0, -28.4, 3.3, 2.3), with: .color(nose))
        c.fill(Kit.ellipse(-0.9, -29.1, 1, 0.55), with: .color(.white.opacity(0.55)))
        var lip = Path(); lip.move(to: CGPoint(x: 0, y: -26.3)); lip.addLine(to: CGPoint(x: 0, y: -23.8))
        c.stroke(lip, with: .color(ink), style: StrokeStyle(lineWidth: 0.9, lineCap: .round))

        // Eyes.
        for sx in [-1.0, 1.0] {
            let x = sx * 8, y = -33.0
            let ex = f.gazeX * 1.3, ey = f.gazeY * 0.9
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
                var p = Path(); p.move(to: CGPoint(x: x - 2.5, y: y))
                p.addQuadCurve(to: CGPoint(x: x + 2.5, y: y), control: CGPoint(x: x, y: y + (s == .sleep ? 2.6 : 1.3)))
                c.stroke(p, with: .color(ink), style: StrokeStyle(lineWidth: 1.4, lineCap: .round))
            } else {
                let r = wide ? 3.1 : 2.7
                c.fill(Kit.ellipse(x + ex, y + ey, r, r * (1 - f.blink * 0.9)), with: .color(ink))
                c.fill(Kit.ellipse(x + ex - 0.9, y + ey - 1, 0.95, 0.95), with: .color(.white))
            }
        }
        if s == .needs {
            for sx in [-1.0, 1.0] {
                var p = Path(); p.move(to: CGPoint(x: sx * 11.5, y: -38.6)); p.addLine(to: CGPoint(x: sx * 5, y: -40.8))
                c.stroke(p, with: .color(ear), style: StrokeStyle(lineWidth: 1.3, lineCap: .round))
            }
        }

        let cheek = Kit.color(0xFF8FA3, happy ? 0.8 : 0.45)
        for sx in [-1.0, 1.0] { c.fill(Kit.ellipse(sx * 14, -26.5, 3, 2), with: .color(cheek)) }

        // Mouth.
        let my = -23.5
        switch s {
        case .listening:
            // Panting: mouth opens with the voice level, tongue lolls.
            let h = 1.1 + f.level * 3.2
            var m = Path(); m.move(to: CGPoint(x: -4, y: my)); m.addQuadCurve(to: CGPoint(x: 4, y: my), control: CGPoint(x: 0, y: my + h * 2.2)); m.closeSubpath()
            c.fill(m, with: .color(ink))
            c.fill(Kit.ellipse(0, my + 1.6 + h * 0.8, 2.3, 1.8 + h * 0.5), with: .color(pink))
        case .finished, .sent:
            var m = Path(); m.move(to: CGPoint(x: -4.6, y: my)); m.addQuadCurve(to: CGPoint(x: 4.6, y: my), control: CGPoint(x: 0, y: my + 10)); m.closeSubpath()
            c.fill(m, with: .color(ink))
            let wob = f.motion ? 0.4 * sin(f.t * 10) : 0
            c.fill(Kit.ellipse(wob, my + 4.6, 2.7, 3.4), with: .color(pink))
            var line = Path(); line.move(to: CGPoint(x: wob, y: my + 2.4)); line.addLine(to: CGPoint(x: wob, y: my + 5))
            c.stroke(line, with: .color(pink.opacity(0.55)), style: StrokeStyle(lineWidth: 0.6, lineCap: .round))
        case .needs:
            c.fill(Kit.ellipse(0, my + 1, 1.7, 2.2), with: .color(ink))
        case .error:
            var p = Path(); p.move(to: CGPoint(x: -4, y: my + 1.5))
            for i in 1...8 { p.addLine(to: CGPoint(x: -4 + Double(i), y: my + 1.5 + (i % 2 == 0 ? 0 : -1.5))) }
            c.stroke(p, with: .color(ink), style: StrokeStyle(lineWidth: 1.2, lineCap: .round, lineJoin: .round))
        case .sleep:
            let br = 0.6 + 0.5 * sin(e * 1.6)
            c.fill(Kit.ellipse(0, my + 1, 1.2 + br * 0.4, 0.8 + br * 0.5), with: .color(ink))
        case .wake:
            let yawn = e < 1.4 ? sin(.pi * Kit.clamp(e / 1.4)) : 0
            c.fill(Kit.ellipse(0, my + 1.5, 2.4 + yawn, 1 + yawn * 3.2), with: .color(ink))
            if yawn > 0.3 { c.fill(Kit.ellipse(0, my + 1.5 + yawn * 2.4, 1.7, 1.2 + yawn), with: .color(pink)) }
        default:
            var p = Path(); p.move(to: CGPoint(x: -3.8, y: my)); p.addQuadCurve(to: CGPoint(x: 0, y: my), control: CGPoint(x: -1.9, y: my + 2.6))
            p.addQuadCurve(to: CGPoint(x: 3.8, y: my), control: CGPoint(x: 1.9, y: my + 2.6))
            c.stroke(p, with: .color(ink), style: StrokeStyle(lineWidth: 1.2, lineCap: .round, lineJoin: .round))
        }
    }
}
