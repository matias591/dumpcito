import SwiftUI

/// The Orca AI Seapod as a character: a rounded Orca-violet (#5B3CC4) body on a mount, a dark lens-visor face with cyan eyes,
/// side sensor arms, and an antenna whose tip is the status LED (green idle, cyan busy, amber needs you, red error).
/// Look taken from the Seapod drawing in product-onboarding-video (compositions/seapod.html: rounded body, dark lens, #99FFFE cyan, #98B3FF lilac sensor, stem mount); solid fills only.
struct SeapodPainter: CompanionPainter {
    var shadowWidth: Double { 40 }

    private let violet = Kit.color(0x5B3CC4), violetDark = Kit.color(0x4C31AB), violetRim = Kit.color(0x8268E0), mount = Kit.color(0x3A2490)
    private let visor = Kit.color(0x0A083C), cyan = Kit.color(0x99FFFE), lilac = Kit.color(0x98B3FF), alert = Kit.color(0xFF8A80)

    /// LED colour for the current state, plus whether it is lit right now.
    private func led(_ f: CompanionFrame) -> (hex: UInt32, on: Bool, dim: Double) {
        switch f.state {
        case .idle: return (0x3DDC84, true, 1)
        case .meeting, .listening: return (0x99FFFE, true, 1)
        case .sent, .finished: return (0x3DDC84, true, 1)
        case .needs: return (0xFFB020, Int(f.e / 0.45) % 2 == 0 || !f.motion, 1)
        case .error: return (0xFF5A4E, true, 1)
        case .sleep: return (0x3DDC84, true, 0.35 + (f.motion ? 0.15 * sin(f.e * 1.6) : 0))
        case .wake: return (f.e < 1.2 ? 0xFFB020 : 0x3DDC84, true, 1)
        }
    }

    func paint(_ c: inout GraphicsContext, _ f: CompanionFrame) {
        let s = f.state, t = f.t, e = f.e
        let wave: Double
        switch s {
        case .finished, .sent: wave = f.motion ? sin(e * 14) * 0.5 * Kit.clamp(1.6 - e) : 0
        case .needs: wave = f.motion ? sin(e * 10) * 0.3 : 0
        case .listening: wave = 0.15 * f.level
        default: wave = 0
        }
        let up = (s == .finished || s == .sent) ? 0.7 : (s == .needs ? 0.5 : 0)

        // Mount: foot plate and stem.
        c.fill(Kit.ellipse(0, -1.8, 11.5, 2.8), with: .color(mount))
        c.fill(Path(roundedRect: CGRect(x: -4, y: -11, width: 8, height: 9), cornerRadius: 2.5), with: .color(lilac))

        // Antenna (behind the body); the tip is the status LED.
        let sleepy = s == .sleep
        let sway = f.motion && !sleepy ? 0.9 * sin(t * 2) + (s == .needs ? 0.8 * sin(t * 12) : 0) : 0
        let tip = sleepy ? CGPoint(x: 12, y: -49.5) : CGPoint(x: 9 + sway, y: -54.5)
        var ant = Path()
        ant.move(to: CGPoint(x: 6, y: -41))
        ant.addQuadCurve(to: tip, control: CGPoint(x: sleepy ? 11 : 6.5 + sway * 0.4, y: sleepy ? -48 : -49))
        c.stroke(ant, with: .color(lilac), style: StrokeStyle(lineWidth: 1.7, lineCap: .round))

        // Sensor arms at the sides, like little flippers.
        for sx in [-1.0, 1.0] {
            let ang = -sx * (0.5 + up + wave)
            let arm = Kit.ellipse(0, 5.5, 3.1, 6.8).applying(CGAffineTransform(rotationAngle: ang).concatenating(CGAffineTransform(translationX: sx * 19.5, y: -23)))
            c.fill(arm, with: .color(violetDark))
            c.stroke(arm, with: .color(violetRim.opacity(0.9)), lineWidth: 0.8)
        }

        // Body.
        let body = Path(roundedRect: CGRect(x: -20, y: -43, width: 40, height: 34), cornerRadius: 15)
        c.fill(body, with: .color(violet))
        do {
            var g = c; g.clip(to: body)
            g.fill(Kit.ellipse(0, 4, 27, 16), with: .color(violetDark))
        }
        c.stroke(body, with: .color(violetRim.opacity(0.8)), lineWidth: 0.7)
        c.fill(Kit.ellipse(-12, -39, 5.5, 2.1, rot: -0.5), with: .color(.white.opacity(0.2)))
        // Top camera nub.
        c.fill(Kit.ellipse(-9, -43.4, 4.2, 1.7), with: .color(lilac))

        // Chest pips: a level meter while listening, a scanning sweep while it works.
        let l = led(f)
        for i in 0..<3 {
            let lit: Bool
            switch s {
            case .listening: lit = f.level > Double(i) * 0.28 + 0.08
            case .meeting: lit = f.motion ? Int(t * 4) % 3 == i : i == 1
            case .needs: lit = l.on
            case .finished, .sent, .error: lit = true
            default: lit = false
            }
            c.fill(Kit.ellipse(Double(i - 1) * 5, -12.6, 1.3, 1.3), with: .color(lit ? Kit.color(l.hex) : lilac.opacity(0.35)))
        }

        face(&c, f)

        // Status LED with a soft halo.
        if l.on {
            let pulse = f.motion && (s == .idle || s == .sleep || s == .listening) ? 0.18 * sin(t * 3) : 0
            c.fill(Kit.ellipse(tip.x, tip.y, 5.6 + pulse * 3, 5.6 + pulse * 3), with: .color(Kit.color(l.hex, 0.28 * l.dim)))
            c.fill(Kit.ellipse(tip.x, tip.y, 3.1, 3.1), with: .color(Kit.color(l.hex, l.dim)))
            c.fill(Kit.ellipse(tip.x - 0.8, tip.y - 0.9, 0.9, 0.9), with: .color(.white.opacity(0.8 * l.dim)))
        } else {
            c.fill(Kit.ellipse(tip.x, tip.y, 3.1, 3.1), with: .color(Kit.color(0x6B5B2A)))
        }
        signal(&c, f, tip: tip, hex: l.hex)

        switch s {
        case .finished, .sent: Kit.sparkles(&c, e: e, color: cyan, spread: 1.05)
        case .needs: Kit.bang(&c, x: 24, y: -48 - (f.motion ? 2 * abs(sin(t * 5)) : 0), on: Int(e / 0.45) % 2 == 0 || !f.motion)
        case .sleep: Kit.zzz(&c, e: e, x: 15, y: -46, color: Kit.color(0x8A93A8))
        default: break
        }
    }

    /// Radio arcs that ripple out of the antenna, like the Orca spout.
    private func signal(_ c: inout GraphicsContext, _ f: CompanionFrame, tip: CGPoint, hex: UInt32) {
        let amount: Double
        switch f.state {
        case .needs, .meeting: amount = 1
        case .listening: amount = 0.35 + f.level * 0.65
        case .finished: amount = f.e < 1.8 ? 1 : 0
        case .sleep: amount = 0
        default: amount = f.puffAge < 2.4 ? sin(.pi * Kit.clamp(f.puffAge / 2.4)) : 0
        }
        guard amount > 0.02 else { return }
        for i in 0..<2 {
            let ph = (f.t * 0.9 + Double(i) * 0.5).truncatingRemainder(dividingBy: 1)
            let r = 6 + ph * 9
            var p = Path()
            for k in 0...8 {
                let a = -.pi * 0.5 - 0.2 + (Double(k) / 8) * 1.0 - 0.3
                let pt = CGPoint(x: tip.x + cos(a) * r, y: tip.y + sin(a) * r)
                if k == 0 { p.move(to: pt) } else { p.addLine(to: pt) }
            }
            c.stroke(p, with: .color(Kit.color(hex, amount * (1 - ph) * 0.8)), style: StrokeStyle(lineWidth: 1.2, lineCap: .round, lineJoin: .round))
        }
    }

    private func face(_ c: inout GraphicsContext, _ f: CompanionFrame) {
        let s = f.state, e = f.e
        let happy = s == .finished || s == .sent
        let wide = s == .meeting || s == .needs || s == .listening

        // Lens visor.
        let v = Path(roundedRect: CGRect(x: -15.5, y: -37, width: 31, height: 21), cornerRadius: 9.5)
        c.fill(v, with: .color(visor))
        c.stroke(v, with: .color(cyan.opacity(0.45)), lineWidth: 0.9)

        for sx in [-1.0, 1.0] {
            let x = sx * 6.3, y = -29.0
            let ex = f.gazeX * 1.4, ey = f.gazeY * 1.0
            if s == .error {
                var p = Path()
                p.move(to: CGPoint(x: x - 2, y: y - 2)); p.addLine(to: CGPoint(x: x + 2, y: y + 2))
                p.move(to: CGPoint(x: x + 2, y: y - 2)); p.addLine(to: CGPoint(x: x - 2, y: y + 2))
                c.stroke(p, with: .color(alert), style: StrokeStyle(lineWidth: 1.5, lineCap: .round))
            } else if happy {
                var p = Path(); p.move(to: CGPoint(x: x - 2.6, y: y + 1.3))
                p.addQuadCurve(to: CGPoint(x: x + 2.6, y: y + 1.3), control: CGPoint(x: x, y: y - 3.3))
                c.stroke(p, with: .color(cyan), style: StrokeStyle(lineWidth: 1.6, lineCap: .round))
            } else if f.blink > 0.85 {
                var p = Path(); p.move(to: CGPoint(x: x - 2.4, y: y))
                p.addQuadCurve(to: CGPoint(x: x + 2.4, y: y), control: CGPoint(x: x, y: y + (s == .sleep ? 2.4 : 1.3)))
                c.stroke(p, with: .color(cyan), style: StrokeStyle(lineWidth: 1.4, lineCap: .round))
            } else {
                let r = wide ? 3.0 : 2.6
                c.fill(Kit.ellipse(x + ex, y + ey, r, r * (1 - f.blink * 0.9)), with: .color(cyan))
                c.fill(Kit.ellipse(x + ex - 0.8, y + ey - 0.9, 0.9, 0.9), with: .color(.white))
            }
        }
        if s == .needs {
            for sx in [-1.0, 1.0] {
                var p = Path(); p.move(to: CGPoint(x: sx * 10.5, y: -34.5)); p.addLine(to: CGPoint(x: sx * 3.5, y: -36))
                c.stroke(p, with: .color(lilac), style: StrokeStyle(lineWidth: 1.1, lineCap: .round))
            }
        }
        let cheek = Kit.color(0xFF8FA3, happy ? 0.7 : 0.4)
        for sx in [-1.0, 1.0] { c.fill(Kit.ellipse(sx * 11.5, -21.5, 2.3, 1.4), with: .color(cheek)) }

        let my = -21.0
        switch s {
        case .listening:
            let h = 0.9 + f.level * 2.8
            c.fill(Kit.ellipse(0, my + 0.4, 1.9 + f.level * 0.7, h), with: .color(cyan))
        case .finished, .sent:
            var p = Path(); p.move(to: CGPoint(x: -3.6, y: my - 1))
            p.addQuadCurve(to: CGPoint(x: 3.6, y: my - 1), control: CGPoint(x: 0, y: my + 5.6))
            p.closeSubpath()
            c.fill(p, with: .color(cyan))
        case .needs:
            c.fill(Kit.ellipse(0, my + 0.8, 1.5, 1.9), with: .color(cyan))
        case .error:
            var p = Path(); p.move(to: CGPoint(x: -3.5, y: my + 1))
            for i in 1...7 { p.addLine(to: CGPoint(x: -3.5 + Double(i), y: my + 1 + (i % 2 == 0 ? 0 : -1.3))) }
            c.stroke(p, with: .color(alert), style: StrokeStyle(lineWidth: 1.2, lineCap: .round, lineJoin: .round))
        case .sleep:
            let br = 0.6 + 0.5 * sin(e * 1.6)
            c.fill(Kit.ellipse(0, my + 0.8, 1.1 + br * 0.3, 0.8 + br * 0.5), with: .color(cyan.opacity(0.8)))
        case .wake:
            let yawn = e < 1.4 ? sin(.pi * Kit.clamp(e / 1.4)) : 0
            c.fill(Kit.ellipse(0, my + 0.8, 1.8 + yawn * 0.8, 0.9 + yawn * 2.6), with: .color(cyan))
        default:
            var p = Path(); p.move(to: CGPoint(x: -2.8, y: my))
            p.addQuadCurve(to: CGPoint(x: 2.8, y: my), control: CGPoint(x: 0, y: my + 3))
            c.stroke(p, with: .color(cyan), style: StrokeStyle(lineWidth: 1.3, lineCap: .round))
        }
    }
}
