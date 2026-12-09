import SwiftUI

/// The BizzApps symbol as a character: a three-tier isometric cube (UI, logic, data). The tiers hop and stack, the top one lifts off
/// when something needs you, and everything settles when it sleeps. Brand colours from the BizzApps logo kit (dark-background palette).
struct BizzAppsPainter: CompanionPainter {
    var shadowWidth: Double { 36 }

    private static let scale = 0.54
    private static let left = Kit.color(0x98B3FF), right = Kit.color(0x2F5BD3), aqua = Kit.color(0x45E0D6), teal = Kit.color(0x3CC9CF)
    private let navy = Kit.color(0x071330)

    /// Logo-kit coordinates (120 box) to design units: centre edge on x = 0, bottom vertex on the ground.
    private static func pt(_ x: Double, _ y: Double) -> CGPoint { CGPoint(x: (x - 60) * scale, y: (y - 106) * scale) }
    private static func poly(_ v: [Double]) -> Path {
        var p = Path()
        for i in stride(from: 0, to: v.count, by: 2) {
            if i == 0 { p.move(to: pt(v[i], v[i + 1])) } else { p.addLine(to: pt(v[i], v[i + 1])) }
        }
        p.closeSubpath(); return p
    }
    private static func mirror(_ v: [Double]) -> [Double] {
        stride(from: 0, to: v.count, by: 2).flatMap { [120 - v[$0], v[$0 + 1]] }
    }
    private static let bandsL: [[Double]] = [
        [58.30, 105.02, 21.89, 84, 21.89, 71.95, 58.30, 92.97],
        [58.30, 89.04, 21.89, 68.02, 21.89, 55.98, 58.30, 76.99],
        [58.30, 73.07, 21.89, 52.05, 21.89, 41.96, 58.30, 62.98],
    ]
    private static let leftP = bandsL.map(poly), rightP = bandsL.map { poly(mirror($0)) }
    private static let topFace: [Double] = [96.41, 39.02, 60, 18, 23.59, 39.02, 60, 60.04]
    private static func shifted(_ v: [Double], _ dy: Double) -> [Double] { stride(from: 0, to: v.count, by: 2).flatMap { [v[$0], v[$0 + 1] + dy] } }
    private static let top = poly(topFace)
    /// Top face of the lower tiers, only visible when the tier above has lifted off.
    private static let exposed = [poly(shifted(topFace, 29.99)), poly(shifted(topFace, 14.02))]
    /// Centre of each tier's band on the centre edge (v = 0 line for faces).
    private static let bandY = [(99.0 - 106) * scale, (83.0 - 106) * scale]
    private static let slope = 0.577

    /// Wraps a point on the two visible faces: v is height from the tier's centre line, u runs across the centre edge.
    private static func warp(_ u: Double, _ v: Double) -> CGPoint { CGPoint(x: u, y: v - slope * abs(u)) }

    private static func ellipse(_ u0: Double, _ v0: Double, _ rx: Double, _ ry: Double) -> Path {
        var p = Path()
        for i in 0..<18 {
            let a = Double(i) / 18 * 2 * .pi
            let q = warp(u0 + rx * cos(a), v0 + ry * sin(a))
            if i == 0 { p.move(to: q) } else { p.addLine(to: q) }
        }
        p.closeSubpath(); return p
    }

    private static func curve(_ u0: Double, _ u1: Double, _ n: Int, _ v: (Double) -> Double) -> [CGPoint] {
        (0...n).map { i in let u = u0 + (u1 - u0) * Double(i) / Double(n); return warp(u, v(u)) }
    }

    private static func line(_ pts: [CGPoint]) -> Path {
        var p = Path(); p.move(to: pts[0]); for q in pts.dropFirst() { p.addLine(to: q) }; return p
    }

    func paint(_ c: inout GraphicsContext, _ f: CompanionFrame) {
        let s = f.state, t = f.t, e = f.e, m = f.motion
        let happy = s == .finished || s == .sent

        // Vertical lift per tier (positive = up), sideways shift, and the top tier's wobble.
        var lift = [0.0, 0.0, 0.0], dx = [0.0, 0.0, 0.0], wob = 0.0
        func ease(_ x: Double) -> Double { 1 - pow(1 - Kit.clamp(x), 3) }
        switch s {
        case .idle: if m { for i in 0..<3 { lift[i] = 0.4 + 0.4 * sin(t * 2.2 - Double(i) * 0.7) } }
        case .meeting: if m { for i in 0..<3 { lift[i] = 0.5 + Double(i) * 0.35 * abs(sin(t * 5 - Double(i) * 0.5)) } }
        case .listening: for i in 0..<3 { lift[i] = f.level * (0.7 + 0.8 * Double(i)) }
        case .finished, .sent:
            let hop = s == .finished ? 1.0 : 0.6, span = s == .finished ? 2.2 : 1.3
            for i in 0..<3 {
                let k = e - Double(i) * 0.1
                guard m, k > 0, k < span else { continue }
                let env = Kit.clamp(1 - k / span)
                lift[i] = abs(sin(k * 7.5)) * (3.2 + 2.2 * Double(i)) * hop * env
            }
        case .needs:
            let lo = ease(e / 0.22)
            lift[2] = 9 * lo + (m ? 0.9 * sin(e * 4) : 0)
            lift[1] = (m ? 0.3 * sin(e * 4 + 1) : 0)
            wob = m ? 0.07 * sin(e * 6) * lo : 0
        case .error: dx = [0, -1.2, 1.4]; lift = [0, 0, m ? 0.6 * abs(sin(e * 9)) : 0]
        case .sleep: for i in 0..<3 { lift[i] = -Double(i) * 2.15 + (m ? 0.15 * sin(e * 1.6 - Double(i) * 0.5) : 0) }
        case .wake:
            let a = ease(e / 1.3)
            for i in 0..<3 { lift[i] = (-Double(i) * 2.15) * (1 - a) + (m ? 0.7 * sin(.pi * Kit.clamp(e / 1.3)) * Double(i) : 0) }
        }
        // Tiers never pass through each other.
        lift[1] = max(lift[1], lift[0] - 2.15); lift[2] = max(lift[2], lift[1] - 2.15)

        for i in 0..<3 {
            var g = c
            g.translateBy(x: dx[i], y: -lift[i])
            if i == 2 && wob != 0 {
                let ctr = Self.pt(60, 45)
                g.translateBy(x: ctr.x, y: ctr.y); g.rotate(by: .radians(wob)); g.translateBy(x: -ctr.x, y: -ctr.y)
            }
            if i < 2 {
                let gap = lift[i + 1] - lift[i]
                let a = Kit.clamp((gap - 1.2) / 3)
                if a > 0.01 { g.fill(Self.exposed[i], with: .color(Self.teal.opacity(a))) }
            }
            g.fill(Self.leftP[i], with: .color(Self.left))
            g.fill(Self.rightP[i], with: .color(Self.right))
            if i == 2 { g.fill(Self.top, with: .color(Self.aqua)) }
            if i == 1 { eyes(&g, f, happy: happy) }
            if i == 0 { mouth(&g, f) }
        }

        // Effects.
        switch s {
        case .finished, .sent: Kit.sparkles(&c, e: e, color: Self.aqua, spread: 1.05)
        case .needs:
            Kit.bang(&c, x: 20, y: -49 - lift[2] - (m ? 2 * abs(sin(e * 5)) : 0), on: Int(e / 0.45) % 2 == 0 || !m)
            if e < 0.7 {
                let a = 1 - e / 0.7, y = Self.pt(0, 52).y - lift[2] * 0.5
                for sx in [-1.0, 1.0] {
                    var p = Path()
                    for (ox, oy) in [(24.0, -0.5), (23.0, -4.0), (23.0, 3.0)] {
                        p.move(to: CGPoint(x: sx * (ox + e * 6), y: y + oy * (1 + e)))
                        p.addLine(to: CGPoint(x: sx * (ox + 3.4 + e * 6), y: y + oy * (1 + e) * 1.4))
                    }
                    c.stroke(p, with: .color(Self.aqua.opacity(a)), style: StrokeStyle(lineWidth: 1.2, lineCap: .round))
                }
            }
        case .sleep: Kit.zzz(&c, e: e, x: 12, y: -38 + lift[2], color: Self.aqua)
        default: break
        }
    }

    private func eyes(_ g: inout GraphicsContext, _ f: CompanionFrame, happy: Bool) {
        let s = f.state
        let wide = s == .meeting || s == .needs || s == .listening
        let closed = f.blink > 0.85 || s == .sleep
        let v0 = Self.bandY[1], rx = wide ? 2.7 : 2.5, ry = (wide ? 3.3 : 3.0) * (1 - f.blink * 0.9)
        for sx in [-1.0, 1.0] {
            let u0 = sx * 8.4
            if s == .error {
                var p = Path()
                for (a, b) in [(-1.4, -1.4), (-1.4, 1.4)] {
                    p.move(to: Self.warp(u0 + a, v0 + b)); p.addLine(to: Self.warp(u0 - a, v0 - b))
                }
                g.stroke(p, with: .color(navy), style: StrokeStyle(lineWidth: 1.2, lineCap: .round))
            } else if happy || closed {
                // Happy: arch. Closed / asleep: a sleepy curve.
                let arch = happy
                let pts = Self.curve(u0 - 2, u0 + 2, 8) { u in v0 + (arch ? -1 : 0.9) * 1.9 * (1 - pow((u - u0) / 2, 2)) + (arch ? 1.0 : -0.4) }
                g.stroke(Self.line(pts), with: .color(navy), style: StrokeStyle(lineWidth: 1.3, lineCap: .round, lineJoin: .round))
            } else {
                g.fill(Self.ellipse(u0, v0, rx, ry), with: .color(.white))
                let px = u0 + f.gazeX * 0.8, py = v0 + f.gazeY * 0.7
                g.fill(Self.ellipse(px, py, rx * 0.62, ry * 0.72), with: .color(navy))
                g.fill(Self.ellipse(px - 0.45, py - 0.7, 0.5, 0.5), with: .color(.white))
            }
        }
    }

    private func mouth(_ g: inout GraphicsContext, _ f: CompanionFrame) {
        let s = f.state, e = f.e
        let v0 = Self.bandY[0], hw = 4.2
        var open = 0.0
        switch s {
        case .finished, .sent: open = 1
        case .needs: open = 0.55
        case .listening: open = f.level > 0.12 ? 0.25 + f.level * 0.75 : 0
        case .wake: open = e < 1.4 ? sin(.pi * Kit.clamp(e / 1.4)) : 0
        case .sleep: open = 0.28 + (f.motion ? 0.08 * sin(e * 1.6) : 0)
        default: break
        }
        if s == .error {
            let pts = Self.curve(-hw, hw, 8) { u in v0 + 0.4 + (Int(((u + hw) / hw * 4).rounded()) % 2 == 0 ? 0 : -1.1) }
            g.stroke(Self.line(pts), with: .color(navy), style: StrokeStyle(lineWidth: 1.1, lineCap: .round, lineJoin: .round))
        } else if open > 0.1 {
            let w = s == .needs || s == .sleep ? hw * 0.5 : (s == .listening ? hw * 0.8 : hw)
            let top = Self.curve(-w, w, 10) { _ in v0 - 0.6 }
            let bot = Self.curve(-w, w, 10) { u in v0 - 0.6 + (s == .needs || s == .sleep || s == .listening ? 3.6 : 3.0) * open * (1 - pow(u / w, 2)) }
            var p = Path(); p.move(to: top[0]); for q in top.dropFirst() { p.addLine(to: q) }
            for q in bot.reversed() { p.addLine(to: q) }
            p.closeSubpath()
            g.fill(p, with: .color(navy))
        } else {
            let pts = Self.curve(-hw, hw, 10) { u in v0 - 0.3 + 1.6 * (1 - pow(u / hw, 2)) }
            g.stroke(Self.line(pts), with: .color(navy), style: StrokeStyle(lineWidth: 1.2, lineCap: .round, lineJoin: .round))
        }
    }
}
