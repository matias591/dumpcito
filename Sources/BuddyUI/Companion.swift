import AppKit
import BuddyCore
import SwiftUI

/// Shared brain for the character skins that are drawn by a `CompanionPainter` (Dumpling, Orca).
/// The engine owns time, springs, blinking, gaze and the mood -> state mapping; a painter only draws one frame.

enum CompanionState { case idle, meeting, listening, sent, finished, needs, error, sleep, wake }

/// Everything a painter needs for one frame. Units are design points at 58 pt; the ground is y = 0 and the body grows upward (negative y).
struct CompanionFrame {
    var state: CompanionState
    var t: Double
    /// Seconds in the current state.
    var e: Double
    /// Seconds since the last ambient steam/spout puff.
    var puffAge: Double
    var motion: Bool
    /// Smoothed gaze, -1...1.
    var gazeX: Double, gazeY: Double
    /// 0 open ... 1 closed.
    var blink: Double
    /// Simulated voice level while listening, 0...1.
    var level: Double
}

protocol CompanionPainter {
    /// Width of the ground shadow.
    var shadowWidth: Double { get }
    func paint(_ ctx: inout GraphicsContext, _ f: CompanionFrame)
}

struct KitSpring {
    var x: Double, v = 0.0, t: Double, k = 0.0, c = 0.0
    init(_ x: Double, _ response: Double, _ damping: Double) {
        self.x = x; t = x
        k = pow(2 * .pi / response, 2); c = 4 * .pi * damping / response
    }
    mutating func kick(_ dv: Double) { v += dv }
    /// Sub-stepped at 240 Hz so stiff springs stay stable at 30 fps.
    mutating func step(_ dt: Double) {
        let n = max(1, Int((dt * 240).rounded(.up))), h = dt / Double(n)
        for _ in 0..<n { v += (k * (t - x) - c * v) * h; x += v * h }
    }
}

enum Kit {
    static func hash(_ n: Double) -> Double { let v = sin(n * 127.1 + 311.7) * 43758.5453; return v - v.rounded(.down) }
    static func clamp(_ x: Double, _ a: Double = 0, _ b: Double = 1) -> Double { min(b, max(a, x)) }
    static func color(_ hex: UInt32, _ a: Double = 1) -> Color {
        Color(.sRGB, red: Double((hex >> 16) & 255) / 255, green: Double((hex >> 8) & 255) / 255, blue: Double(hex & 255) / 255, opacity: a)
    }

    /// Ellipse centred on (x, y), optionally rotated (radians, clockwise on screen).
    static func ellipse(_ x: Double, _ y: Double, _ rx: Double, _ ry: Double, rot: Double = 0) -> Path {
        let p = Path(ellipseIn: CGRect(x: -rx, y: -ry, width: 2 * rx, height: 2 * ry))
        return p.applying(CGAffineTransform(rotationAngle: rot).concatenating(CGAffineTransform(translationX: x, y: y)))
    }

    /// Four-point sparkle.
    static func star(_ x: Double, _ y: Double, _ r: Double) -> Path {
        var p = Path()
        for i in 0..<8 {
            let a = Double(i) * .pi / 4 - .pi / 2, rr = i % 2 == 0 ? r : r * 0.3
            let pt = CGPoint(x: x + cos(a) * rr, y: y + sin(a) * rr)
            if i == 0 { p.move(to: pt) } else { p.addLine(to: pt) }
        }
        p.closeSubpath()
        return p
    }

    static func cubic(_ a: CGPoint, _ b: CGPoint, _ c: CGPoint, _ d: CGPoint, _ t: Double) -> CGPoint {
        let u = 1 - t
        let w0 = u * u * u, w1 = 3 * u * u * t, w2 = 3 * u * t * t, w3 = t * t * t
        return CGPoint(x: w0 * a.x + w1 * b.x + w2 * c.x + w3 * d.x, y: w0 * a.y + w1 * b.y + w2 * c.y + w3 * d.y)
    }

    /// Sparkles that pop around the body for `duration` seconds after a state starts.
    static func sparkles(_ ctx: inout GraphicsContext, e: Double, color c: Color, spread: Double = 1) {
        guard e < 1.6 else { return }
        let spots: [(Double, Double, Double)] = [(-26, -36, 0), (27, -30, 0.15), (-30, -14, 0.3), (30, -10, 0.1), (0, -52, 0.25)]
        for (x, y, delay) in spots {
            let p = (e - delay) / 1.2
            guard p > 0, p < 1 else { continue }
            let r = 4.2 * sin(.pi * p)
            ctx.fill(star(x * spread, y - p * 6, r), with: .color(c.opacity(1 - p * 0.3)))
        }
    }

    /// Floating "z z" while asleep.
    static func zzz(_ ctx: inout GraphicsContext, e: Double, x: Double, y: Double, color c: Color) {
        for j in 0..<2 {
            let ph = ((e + Double(j) * 1.6).truncatingRemainder(dividingBy: 3.2)) / 3.2
            let s = 2.6 + Double(j) * 1.4, px = x + ph * 7 + Double(j) * 5, py = y - ph * 14 - Double(j) * 6
            var z = Path()
            z.move(to: CGPoint(x: px, y: py)); z.addLine(to: CGPoint(x: px + s, y: py))
            z.addLine(to: CGPoint(x: px, y: py + s)); z.addLine(to: CGPoint(x: px + s, y: py + s))
            ctx.stroke(z, with: .color(c.opacity(sin(.pi * ph))), style: StrokeStyle(lineWidth: 1.1, lineCap: .round, lineJoin: .round))
        }
    }

    /// Red exclamation mark that blinks above the head.
    static func bang(_ ctx: inout GraphicsContext, x: Double, y: Double, on: Bool) {
        guard on else { return }
        let red = color(0xFF4D4D)
        ctx.fill(Path(roundedRect: CGRect(x: x - 1.6, y: y - 10, width: 3.2, height: 7.5), cornerRadius: 1.6), with: .color(red))
        ctx.fill(ellipse(x, y, 1.8, 1.8), with: .color(red))
    }
}

final class CompanionEngine: SkinEngine {
    private let painter: any CompanionPainter
    init(painter: any CompanionPainter) { self.painter = painter }

    weak var window: NSWindow?
    /// False while the window is hidden or covered; the schedule slows right down.
    var visible = true

    private var state = CompanionState.idle
    private var kind = MoodKind.idle
    private var allowMotion = true
    private var corner = BuddyCorner.bottomTrailing

    private var t = 0.0, t0 = 0.0, last: Date?
    private var hopS = KitSpring(0, 0.4, 0.5), shakeS = KitSpring(0, 0.2, 0.3), tiltS = KitSpring(0, 0.38, 0.32)
    private var squashS = KitSpring(0, 0.35, 0.35)
    private var gx = KitSpring(0, 0.18, 0.9), gy = KitSpring(0, 0.18, 0.9)
    private var blink = -9.0, dbl = false, nextBlink = 2.0, nextAmbient = 6.0, puff = -99.0
    private var glance: (x: Double, y: Double, until: Double)?
    private var fired = Set<String>(), nudge = 0.0
    private var level = 0.0
    private var prevHop = 0.0

    private var te: Double { t - t0 }

    // MARK: Schedule

    private var calmAnchor: Date?
    func nextInterval(after date: Date) -> Double {
        guard visible else { return 1 }
        guard isCalm else { calmAnchor = nil; return 1.0 / 30 }
        let anchor = calmAnchor ?? date
        calmAnchor = anchor
        let phase = date.timeIntervalSince(anchor).truncatingRemainder(dividingBy: 5)
        return phase < 0.9 ? 1.0 / 30 : 5 - phase
    }

    private var isCalm: Bool {
        (state == .idle || state == .sleep) && glance == nil && te > 0.8 && level < 0.01 && t - blink > 0.7 && t - puff > 2.6
            && abs(hopS.v) < 1 && abs(hopS.x) < 0.5 && abs(shakeS.v) < 1 && abs(tiltS.v) < 0.05 && abs(tiltS.x) < 0.02
            && abs(squashS.v) < 0.5 && abs(squashS.x) < 0.03 && abs(gx.v) < 0.05 && abs(gx.x - gx.t) < 0.03 && abs(gy.x - gy.t) < 0.03
    }

    // MARK: State

    func poke() { if state == .sleep { setState(.wake) } }

    private func hop(_ v: Double) { if allowMotion { hopS.kick(v); squashS.kick(v * 0.04) } }
    private func tilt(_ v: Double) { if allowMotion { tiltS.kick(v) } }
    private func at(_ key: String, _ time: Double) -> Bool {
        if te >= time && !fired.contains(key) { fired.insert(key); return true }
        return false
    }

    private func setState(_ s: CompanionState) {
        state = s; t0 = t; fired = []; nudge = t
        switch s {
        case .meeting: hop(-45); tilt(1.2); puff = t
        case .listening: hop(-30)
        case .sent: hop(-70)
        case .finished: hop(-150); tilt(-1.6); puff = t
        case .needs: hop(-90); tilt(-1.4); puff = t
        case .error: if allowMotion { shakeS.kick(170) }
        case .wake: tilt(2); squashS.kick(-6)
        default: break
        }
    }

    private func ambient() {
        let k = Double.random(in: 0..<1)
        if k < 0.35 { glance = (Bool.random() ? -1 : 1, Double(Int.random(in: -1...1)) * 0.6, t + 1 + Double.random(in: 0..<0.6)) }
        else if k < 0.55 { blink = t; dbl = true }
        else if k < 0.75 { tilt((Bool.random() ? -1 : 1) * 1.3) }
        else if k < 0.9 { puff = t }
        else { hop(-45) }
    }

    private static func state(for kind: MoodKind, current: CompanionState) -> CompanionState {
        switch kind {
        case .idle, .choosing: return (current == .sleep || current == .wake) ? current : .idle
        case .meeting: return .meeting
        case .listening: return .listening
        case .finished: return .finished
        case .needsYou: return .needs
        case .sent: return .sent
        case .error: return .error
        case .work: return .meeting
        case .workHigh: return .needs
        case .askThinking: return .idle
        case .askAnswer: return .finished
        }
    }

    // MARK: Step

    func advance(to date: Date, kind newKind: MoodKind, allowMotion motion: Bool, corner c: BuddyCorner) {
        allowMotion = motion; corner = c
        let dt = min(0.05, max(0, date.timeIntervalSince(last ?? date))); last = date; t += dt
        if newKind != kind {
            kind = newKind
            let next = Self.state(for: newKind, current: state)
            if next != state { setState(next) }
        }
        if state == .idle && te > 300 { setState(.sleep) }
        if state == .wake && te > 2.6 { setState(.idle) }
        if t > nextAmbient && state == .idle { ambient(); nextAmbient = t + 5 + Double.random(in: 0..<3) }
        updateVoice(dt)
        if ![.sleep, .error, .wake].contains(state) && t > nextBlink {
            blink = t; dbl = Double.random(in: 0..<1) < 0.2; nextBlink = t + 2.6 + Double.random(in: 0..<3.6)
        }
        var (tx, ty) = cursorGaze()
        if let g = glance, t < g.until { tx = g.x; ty = g.y } else { glance = nil }
        if state == .listening { tx *= 0.3; ty = 0 }
        if state == .sleep || state == .wake { tx = 0; ty = 0 }
        gx.t = tx; gy.t = ty
        if state == .finished && at("h2", 0.62) { hop(-85) }
        if state == .error && at("k2", 0.3) && allowMotion { shakeS.kick(-130) }
        if state == .needs && t - nudge > 3.2 { nudge = t; hop(-60); tilt(1.3); puff = t }
        hopS.step(dt); shakeS.step(dt); tiltS.step(dt); gx.step(dt); gy.step(dt)
        // Landing: a quick squash when the hop comes back down to the ground.
        if prevHop < -0.5 && hopS.x >= 0 && allowMotion { squashS.kick(min(14, abs(hopS.v) * 0.07)) }
        prevHop = hopS.x
        squashS.step(dt)
    }

    /// Eyes follow the pointer: AppKit's global mouse position against where the character sits in its window.
    private func cursorGaze() -> (Double, Double) {
        guard let w = window else { return (0, 0) }
        let f = w.frame, half = Double(BuddyMetrics.characterSize / 2), pad = Double(BuddyMetrics.outerPadding)
        let cx = corner.isTrailing ? f.maxX - pad - half : f.minX + pad + half
        let cy = corner.isBottom ? f.minY + pad + half : f.maxY - pad - half
        let m = NSEvent.mouseLocation
        return (Kit.clamp((m.x - cx) / 230, -1, 1), Kit.clamp((cy - m.y) / 230, -1, 1))
    }

    /// The real mic level is not plumbed into the model yet, so listening uses simulated speech.
    private func updateVoice(_ dt: Double) {
        guard state == .listening else { level += (0 - level) * (1 - exp(-dt * 9)); return }
        let syl = pow(max(0, sin(t * 2 * .pi * 2.6 + sin(t * 1.3) * 2.6)), 1.4)
        let phrase = Kit.clamp((sin(t * 0.55 + 3) * 0.5 + 0.35) * 1.6)
        let target = Kit.clamp(syl * (0.25 + 0.75 * phrase) + 0.05)
        level += (target - level) * (1 - exp(-dt * (target > level ? 32 : 9)))
    }

    private var blinkAmount: Double {
        switch state {
        case .sleep: return 1
        case .wake: return te < 0.9 ? 1 : te < 1.2 ? 0.6 : 0
        default:
            func one(_ d: Double) -> Double { d >= 0 && d < 0.13 ? sin(.pi * d / 0.13) : 0 }
            return max(one(t - blink), dbl ? one(t - blink - 0.24) : 0)
        }
    }

    // MARK: Draw

    func draw(_ ctx: inout GraphicsContext, size: CGSize, scale: CGFloat) {
        ctx.translateBy(x: size.width / 2, y: size.height / 2)
        ctx.scaleBy(x: scale, y: scale)
        let frame = CompanionFrame(state: state, t: t, e: te, puffAge: t - puff, motion: allowMotion,
                                   gazeX: gx.x, gazeY: gy.x, blink: blinkAmount, level: level)
        let buzz = state == .needs && allowMotion && te.truncatingRemainder(dividingBy: 3.2) < 0.5 ? 0.03 * sin(t * 70) : 0
        let ang = tiltS.x * 0.1 + buzz

        // Ground shadow stays flat on the floor and shrinks as the body lifts.
        let lift = max(0, -hopS.x)
        let w = painter.shadowWidth
        ctx.fill(Path(ellipseIn: CGRect(x: -w / 2, y: 24 - 2.5, width: w, height: 5)),
                 with: .color(.black.opacity(0.3 * Kit.clamp(1 - lift * 0.012))))

        ctx.translateBy(x: shakeS.x, y: 24 + hopS.x)
        ctx.rotate(by: .radians(ang))
        let sq = Kit.clamp(squashS.x, -3, 3) * 0.05
        ctx.scaleBy(x: 1 + sq, y: 1 - sq)
        painter.paint(&ctx, frame)
    }
}
