namespace Dumpcito.Core.Buddy;

/// Port of Sources/BuddyUI/Jelly.swift. Soft-body jelly: one blob, a palette per state, springs for every motion.
public sealed class JellyEngine : ISkinEngine
{
    enum JState { Idle, Meeting, Listening, Thinking, Sent, Finished, Needs, Error, Sleep, Wake }

    struct Rgb
    {
        public double R, G, B;
        public Rgb(uint hex) { R = (hex >> 16) & 255; G = (hex >> 8) & 255; B = hex & 255; }
        public void Approach(Rgb o, double f) { R += (o.R - R) * f; G += (o.G - G) * f; B += (o.B - B) * f; }
        public Rgba Color(double a = 1) => new(R / 255, G / 255, B / 255, a);
    }

    static Rgb[] P(uint a, uint b, uint c) => new[] { new Rgb(a), new Rgb(b), new Rgb(c) };
    static readonly Rgb[] IdlePalette = P(0x7C5CFF, 0xFF5CA8, 0x2EE6D6);
    static Rgb[] PaletteFor(JState s) => s switch
    {
        JState.Idle or JState.Wake or JState.Sent => IdlePalette,
        JState.Meeting => P(0xFFD166, 0xFF7AA2, 0x9B6BFF),
        JState.Listening => P(0x38BDF8, 0x818CF8, 0xE879F9),
        JState.Thinking => P(0xA78BFA, 0x22D3EE, 0xF472B6),
        JState.Finished => P(0x34D399, 0xFDE047, 0x22D3EE),
        JState.Needs => P(0xFF5E62, 0xFF9966, 0xFFD166),
        JState.Error => P(0x94A3B8, 0x64748B, 0x475569),
        JState.Sleep => P(0x4C3D99, 0x7A3A75, 0x2A7F8A),
        _ => IdlePalette,
    };

    JState state = JState.Idle;
    MoodKind kind = MoodKind.Idle;
    bool allowMotion = true;

    public bool Visible { get; set; } = true;
    public (double X, double Y)? Pointer { get; set; }

    DateTimeOffset? calmAnchor;
    public double NextInterval(DateTimeOffset now)
    {
        if (!Visible) return 1;
        if (!IsCalm) { calmAnchor = null; return 1.0 / 30; }
        var anchor = calmAnchor ?? now; calmAnchor = anchor;
        var phase = (now - anchor).TotalSeconds % 5;
        return phase < 0.9 ? 1.0 / 30 : 5 - phase;
    }

    bool IsCalm =>
        (state == JState.Idle || state == JState.Sleep) && glance == null && Te > 0.8 && level < 0.01 && t - blink > 0.4
        && Math.Abs(y.V) < 1 && Math.Abs(y.X) < 0.5 && Math.Abs(x.V) < 1 && Math.Abs(sx.V) < 0.05 && Math.Abs(sy.V) < 0.05;

    double t, t0;
    DateTimeOffset? last;
    Spring y = new(0, 0.42, 0.45), x = new(0, 0.22, 0.3);
    Spring sx = new(1, 0.3, 0.4), sy = new(1, 0.3, 0.4);
    Spring gx = new(0, 0.2, 0.8), gy = new(0, 0.2, 0.8);
    double blink = -9, nextBlink = 2, nextAmbient = 6;
    bool dbl;
    (double X, double Y, double Until)? glance;
    readonly HashSet<string> fired = new();
    double nudge, sendT = -9, level;
    Rgb[] cur = (Rgb[])IdlePalette.Clone(), tgt = (Rgb[])IdlePalette.Clone();
    readonly Random rng = new();

    double Te => t - t0;
    bool At(string key, double time)
    {
        if (Te >= time && !fired.Contains(key)) { fired.Add(key); return true; }
        return false;
    }
    void Hop(double v) { if (allowMotion) y.Kick(v); }
    double Rand(double lo, double hi) => lo + rng.NextDouble() * (hi - lo);

    public void Poke() { if (state == JState.Sleep) SetState(JState.Wake); }

    void SetState(JState s)
    {
        var wasSleeping = state == JState.Sleep;
        state = s; t0 = t; fired.Clear(); nudge = t;
        tgt = PaletteFor(s);
        sy.To(s == JState.Sleep ? 0.8 : s == JState.Error ? 0.86 : 1); sx.To(s == JState.Sleep ? 1.12 : s == JState.Error ? 1.08 : 1);
        if (!allowMotion) return;
        if (wasSleeping && s != JState.Wake) { sy.Kick(3); sx.Kick(-2); }
        switch (s)
        {
            case JState.Meeting: Hop(-55); break;
            case JState.Listening: Hop(-30); break;
            case JState.Finished: Hop(-210); break;
            case JState.Needs: Hop(-120); break;
            case JState.Sent: sy.To(0.84); sx.To(1.12); break;
            case JState.Error: x.Kick(170); break;
        }
    }

    void Ambient()
    {
        var k = rng.NextDouble();
        if (k < 0.3) glance = (Rand(-1, 1), Rand(-0.9, 0.5), t + 0.9 + Rand(0, 0.7));
        else if (k < 0.5) { if (allowMotion) { sx.Kick(1.8); sy.Kick(-1.4); } }
        else if (k < 0.7) Hop(-70);
        else { blink = t; dbl = true; }
    }

    static JState StateFor(MoodKind k, JState current) => k switch
    {
        MoodKind.Idle or MoodKind.Choosing => (current == JState.Sleep || current == JState.Wake) ? current : JState.Idle,
        MoodKind.Meeting => JState.Meeting,
        MoodKind.Listening => JState.Listening,
        MoodKind.Finished => JState.Finished,
        MoodKind.NeedsYou => JState.Needs,
        MoodKind.Sent => JState.Sent,
        MoodKind.Error => JState.Error,
        MoodKind.Work => JState.Meeting,
        MoodKind.WorkHigh => JState.Needs,
        MoodKind.AskThinking => JState.Thinking,
        MoodKind.AskAnswer => JState.Finished,
        _ => JState.Idle,
    };

    public void Advance(DateTimeOffset now, MoodKind newKind, bool motion)
    {
        allowMotion = motion;
        var dt = Math.Min(0.05, Math.Max(0, ((now - (last ?? now))).TotalSeconds)); last = now; t += dt;
        if (newKind != kind)
        {
            kind = newKind;
            var next = StateFor(newKind, state);
            if (next != state) SetState(next);
        }
        if (state == JState.Idle && Te > 300) SetState(JState.Sleep);
        if (state == JState.Wake && Te > 2.6) SetState(JState.Idle);
        if (t > nextAmbient && state == JState.Idle) { Ambient(); nextAmbient = t + 5 + Rand(0, 3); }
        UpdateVoice(dt);
        for (var i = 0; i < 3; i++)
        {
            var f = 1 - Math.Exp(-dt * 5);
            cur[i].Approach(tgt[i], f);
        }
        if (state != JState.Sleep && state != JState.Thinking && state != JState.Error && t > nextBlink)
        {
            blink = t; dbl = rng.NextDouble() < 0.2; nextBlink = t + 2.2 + Rand(0, 3.4);
        }
        var (gazeX, gazeY) = Pointer is { } p ? (Kit.Clamp(p.X / 230, -1, 1), Kit.Clamp(p.Y / 230, -1, 1)) : (0.0, 0.0);
        if (glance is { } g && t < g.Until) { gazeX = g.X; gazeY = g.Y; } else glance = null;
        switch (state)
        {
            // Mac looks toward the screen centre from the bottom-trailing corner.
            case JState.Meeting: gazeX = -0.8; gazeY = -0.8; break;
            case JState.Thinking: case JState.Sent: gazeX = 0.8; gazeY = -0.9; break;
            case JState.Error: gazeX = 0; gazeY = 0.8; break;
            case JState.Sleep: case JState.Wake: gazeX = 0; gazeY = 0; break;
        }
        gx.To(gazeX * 2.6); gy.To(gazeY * 2);
        if (state == JState.Sent && At("throw", 0.2)) { sy.To(1); sx.To(1); Hop(-170); sendT = t; }
        if (state == JState.Finished && At("h2", 0.6)) Hop(-100);
        if (state == JState.Needs && t - nudge > 3.2) { nudge = t; Hop(-70); }
        if (state == JState.Error && At("k2", 0.3) && allowMotion) x.Kick(-140);
        if (state == JState.Wake && At("pop", 0.3) && allowMotion) { sy.Kick(3.4); sx.Kick(-2.2); }
        y.Step(dt); x.Step(dt); sx.Step(dt); sy.Step(dt); gx.Step(dt); gy.Step(dt);
    }

    void UpdateVoice(double dt)
    {
        if (state != JState.Listening) { level += (0 - level) * (1 - Math.Exp(-dt * 9)); return; }
        var syl = Math.Pow(Math.Max(0, Math.Sin(t * 2 * Math.PI * 2.6 + Kit.Noise1(t * 1.3) * 2.6)), 1.4);
        var phrase = Kit.Clamp((Kit.Noise1(t * 0.55 + 3) + 0.35) * 1.6);
        var target = Kit.Clamp(syl * (0.25 + 0.75 * phrase) + Kit.Noise1(t * 23) * 0.05 + 0.05);
        level += (target - level) * (1 - Math.Exp(-dt * (target > level ? 32 : 9)));
    }

    bool Closed()
    {
        static bool One(double d) => d >= 0 && d < 0.12;
        return One(t - blink) || (dbl && One(t - blink - 0.26));
    }

    static PathData Oval(double x, double y, double rx, double ry) => PathData.Ellipse(x, y, rx, Math.Abs(ry));

    public void Draw(ICanvas c)
    {
        var s = state; var tt = t; var e = Te;
        var vs = Kit.Clamp(-y.V * 0.0011, -0.16, 0.16);
        var breath = Math.Sin(tt * 2 * Math.PI / 3.2) * (s == JState.Sleep ? 0.05 : 0.03) * (allowMotion ? 1 : 0.4);
        var lv = s == JState.Listening ? level : 0;
        const double R0 = 24.0; const int N = 20;
        var scx = (sx.X - vs * 0.6) * (1 - breath * 0.6) * (1 + lv * 0.1);
        var scy = (sy.X + vs) * (1 + breath) * (1 + lv * 0.1);
        double Rx = R0 * scx, Ry = R0 * scy, cx = x.X, cy = 22 - Ry + y.X * 0.9;
        Rgba c1 = cur[0].Color(), c2 = cur[1].Color(), c3 = cur[2].Color();

        PathData Blob()
        {
            var pts = new (double X, double Y)[N];
            for (var i = 0; i < N; i++)
            {
                var a = (double)i / N * 2 * Math.PI;
                var w = 1 + 0.045 * Kit.Noise2(Math.Cos(a) * 1.2 + tt * 0.5, Math.Sin(a) * 1.2 + tt * 0.42) + lv * 0.07 * Math.Sin(a * 3 + tt * 9);
                pts[i] = (cx + Math.Cos(a) * Rx * w, cy + Math.Sin(a) * Ry * w);
            }
            (double X, double Y) Mid((double X, double Y) p, (double X, double Y) q) => ((p.X + q.X) / 2, (p.Y + q.Y) / 2);
            var path = new PathData();
            var m0 = Mid(pts[N - 1], pts[0]); path.Move(m0.X, m0.Y);
            for (var i = 0; i < N; i++)
            {
                var m = Mid(pts[i], pts[(i + 1) % N]);
                path.Quad(pts[i].X, pts[i].Y, m.X, m.Y);
            }
            return path.Close();
        }
        void Ring(double r, Rgba col, double w) => c.Stroke(PathData.Circle(cx, cy, r), col, w);

        // ground shadow + glow
        var lift = Math.Max(0, -y.X);
        c.Fill(Oval(cx, 23, Rx * 0.8 * (1 - lift * 0.004), 2.6), Rgba.Black(0.35 * Kit.Clamp(1 - lift * 0.012)));
        var glow = 0.3 + (s == JState.Needs ? 0.25 * Math.Sin(tt * 4.2) : 0) + lv * 0.3;
        c.Fill(PathData.Circle(cx, cy, Rx * 1.75), Paint.Radial(new Pt(cx, cy), Rx * 0.4, Rx * 1.75, c1.WithAlpha(glow), c1.WithAlpha(0)));

        // rings behind
        if (s == JState.Listening)
            for (var j = 0; j < 3; j++) { var ph = (tt * 1.1 + j / 3.0) % 1; Ring(Rx * (1.05 + ph * 0.9), c2.WithAlpha((1 - ph) * (0.25 + lv * 0.6)), 1.5); }
        if (s == JState.Needs) { var ph = (e % 1.2) / 1.2; Ring(Rx * (1.02 + ph * 0.9), c2.WithAlpha((1 - ph) * 0.8), 2.2); }
        if (s == JState.Wake && e < 0.9) { var ph = e / 0.9; Ring(Rx * (1 + ph * 1.1), c3.WithAlpha((1 - ph) * 0.8), 2); }

        // body
        var ang = tt * 0.6 + (s == JState.Thinking ? tt * 3 : 0);
        var lg = Paint.Linear(new Pt(cx + Math.Cos(ang) * Rx, cy + Math.Sin(ang) * Ry), new Pt(cx - Math.Cos(ang) * Rx, cy - Math.Sin(ang) * Ry),
            new GradStop(0, c1), new GradStop(0.5, c2), new GradStop(1, c3));
        var body = Blob();
        c.Fill(body, lg);
        var deep = new Rgba(0.08, 0, 0.27);
        c.Fill(body, Paint.Radial(new Pt(cx, cy + Ry * 0.95), 1, Rx * 1.1, deep.WithAlpha(0.3), deep.WithAlpha(0)));
        c.Fill(body, Paint.Radial(new Pt(cx - Rx * 0.35, cy - Ry * 0.5), 1, Rx * 1.05,
            new GradStop(0, Rgba.White(0.6)), new GradStop(0.6, Rgba.White(0.08)), new GradStop(1, Rgba.White(0))));
        c.Stroke(body, Rgba.White(0.4), 0.8);
        c.Save(); c.Translate(cx - Rx * 0.42, cy - Ry * 0.62); c.Rotate(-0.6);
        c.Fill(Oval(0, 0, Rx * 0.16, Ry * 0.08), Rgba.White(0.75));
        c.Restore();

        // face
        var ink = new Rgba(0.106, 0.063, 0.22);
        var ey = cy - Ry * 0.05 + gy.X; var mx = cx + gx.X * 0.6;
        var baseOpen = s == JState.Sleep ? 0 : s == JState.Thinking ? 0.55 : s == JState.Needs ? 1.22 : 1.0;
        var eo = Closed() ? 0.06 : baseOpen;
        foreach (var sg in new[] { -1.0, 1.0 })
        {
            var exx = mx + sg * Rx * 0.34 + gx.X * 0.5;
            if (s == JState.Sent || s == JState.Finished)
                c.Stroke(new PathData().Move(exx - 3.2, ey + 1.6).Quad(exx, ey - 3.6, exx + 3.2, ey + 1.6), ink, 1.9);
            else if (s == JState.Sleep || eo < 0.1)
                c.Stroke(new PathData().Move(exx - 3, ey).Quad(exx, ey + 2, exx + 3, ey), ink, 1.9);
            else
            {
                c.Fill(Oval(exx, ey, 3.1, 4.4 * eo), ink);
                c.Fill(PathData.Circle(exx - 1.1, ey - 1.5 * eo, 1.15), Rgba.White());
            }
            c.Fill(Oval(exx + sg * 1.8, ey + 6.2, 3, 1.8), new Rgba(1, 0.47, 0.67, 0.42));
        }
        var my = ey + 6.5;
        switch (s)
        {
            case JState.Listening: c.Fill(Oval(mx, my, 2.4, 1.2 + level * 3.4), ink); break;
            case JState.Needs: c.Fill(Oval(mx, my, 2, 2.7), ink); break;
            case JState.Sent:
            case JState.Finished:
                c.Fill(new PathData().Move(mx - 4, my - 1).Quad(mx, my + 6, mx + 4, my - 1).Close(), ink); break;
            case JState.Error:
                c.Stroke(new PathData().Move(mx - 3, my + 1.5).Quad(mx, my - 2.5, mx + 3, my + 1.5), ink, 1.9); break;
            case JState.Sleep: break;
            default:
                c.Stroke(new PathData().Move(mx - 3, my - 0.5).Quad(mx, my + 3.2, mx + 3, my - 0.5), ink, 1.9); break;
        }

        // extras in front
        if (s == JState.Thinking)
            for (var j = 0; j < 3; j++)
            {
                var a = tt * 4 + j * 2 * Math.PI / 3;
                c.Fill(PathData.Circle(cx + Math.Cos(a) * Rx * 1.3, cy + Math.Sin(a) * Ry * 0.55 - Ry * 0.6, 2.3), cur[j].Color(0.95));
            }
        if (s == JState.Error)
        {
            var d = (e * 1.8) % 1;
            c.Fill(Oval(cx + Rx * 0.5, ey + 3 + d * 12, 1.4, 2), new Rgba(0.49, 0.83, 0.99));
        }
        if (s == JState.Sleep && e > 0.8)
            for (var j = 0; j < 3; j++)
            {
                var ph = ((e - 0.8 + j * 1.3) % 3.9) / 3.9;
                var size = 5 + ph * 4;
                double px = cx + Rx * 0.6 + ph * 10, py = cy - Ry * 0.8 - ph * 14;
                double hw = size * 0.3, hh = size * 0.3;
                var z = new PathData().Move(px - hw, py - hh).Line(px + hw, py - hh).Line(px - hw, py + hh).Line(px + hw, py + hh);
                c.Stroke(z, Rgba.White(0.85 * Math.Sin(Math.PI * ph)), size * 0.16);
            }
        if (s == JState.Finished)
        {
            var tq = e - 0.1;
            if (tq > 0 && tq < 1.7)
                for (var j = 0; j < 14; j++)
                {
                    var a = -Math.PI / 2 + (Kit.Hash(j * 3.3) - 0.5) * 2.4; var speed = (38 + Kit.Hash(j * 7.7) * 50) * 0.6;
                    var px = cx + Math.Cos(a) * speed * tq; var py = cy - Ry * 0.6 + Math.Sin(a) * speed * tq + 40 * tq * tq;
                    var col = j % 3 == 0 ? Rgba.White() : cur[j % 3].Color();
                    c.Fill(PathData.Circle(px, py, 1.5 + Kit.Hash(j) * 1.3), col.WithAlpha(Kit.Clamp(1 - tq / 1.7)));
                }
        }
        var ps = tt - sendT;
        if (ps > 0 && ps < 1)
            for (var j = 3; j >= 0; j--)
            {
                var ee = Kit.EaseOut(ps - j * 0.04);
                var col = j == 0 ? Rgba.White() : c1;
                c.Fill(PathData.Circle(cx + ee * 26, cy - Ry * 0.5 - ee * 24, 3.6 - j * 0.6), col.WithAlpha((1 - ps) * (1 - j * 0.22)));
            }
    }
}
