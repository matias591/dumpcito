namespace Dumpcito.Core.Buddy;

/// Pocket handheld with a green LCD face: pixel eyes and mouth, per-mood screens, springs for every motion.
/// Port of Sources/BuddyUI/PocketSkin.swift. Time-driven, so all of it happens in Advance + Draw.
public sealed class PocketEngine : ISkinEngine
{
    enum St { Idle, Meeting, Listening, Sent, Finished, Needs, Error, Sleep, Wake }

    static uint Led(St s) => s switch
    {
        St.Idle => 0x34D399, St.Meeting => 0xFBBF24, St.Listening => 0x38BDF8, St.Sent => 0xFFFFFF, St.Finished => 0x34D399,
        St.Needs => 0xFF4D4D, St.Error => 0xFF4D4D, St.Sleep => 0x3A3D46, St.Wake => 0xFFFFFF, _ => 0x34D399,
    };

    static readonly string[] Z = { "111", "001", "010", "100", "111" };
    static readonly string[] Five = { "111", "100", "111", "001", "111" };
    static readonly string[] Bang = { "11", "11", "11", "11", "11", "00", "11" };
    static readonly (int C, int R)[] Tick = { (2, 5), (3, 6), (4, 7), (5, 6), (6, 5), (7, 4), (8, 3), (9, 2) };

    static Rgba Col(uint hex, double a = 1) => Rgba.Hex(hex, a);
    static double Clamp(double x, double a = 0, double b = 1) => Kit.Clamp(x, a, b);

    public bool Visible { get; set; } = true;
    public (double X, double Y)? Pointer { get; set; }

    St state = St.Idle;
    MoodKind kind = MoodKind.Idle;
    bool allowMotion = true;
    DateTimeOffset? calmAnchor;

    double t, t0;
    DateTimeOffset? last;
    Spring y = new(0, 0.4, 0.5), x = new(0, 0.2, 0.3), rot = new(0, 0.38, 0.32);
    double blink = -9, nextBlink = 2, nextAmbient = 6;
    bool dbl;
    (double X, double Y, double Until)? glance;
    readonly HashSet<string> fired = new();
    double nudge;
    double pressA = -9, pressB = -9, pressD = -9, pressDir;
    int gazeX, gazeY;
    double level;
    readonly Random rng = new();

    double Te => t - t0;

    bool IsCalm =>
        (state == St.Idle || state == St.Sleep) && glance == null && Te > 0.8 && level < 0.01 && t - blink > 0.7
        && t - pressA > 0.4 && t - pressB > 0.4 && t - pressD > 0.4
        && Math.Abs(y.V) < 1 && Math.Abs(y.X) < 0.5 && Math.Abs(x.V) < 1 && Math.Abs(rot.V) < 0.05 && Math.Abs(rot.X) < 0.02;

    public double NextInterval(DateTimeOffset now)
    {
        if (!Visible) return 1;
        if (!IsCalm) { calmAnchor = null; return 1.0 / 30; }
        var anchor = calmAnchor ?? now; calmAnchor = anchor;
        var phase = (now - anchor).TotalSeconds % 5;
        return phase < 0.9 ? 1.0 / 30 : 5 - phase;
    }

    bool At(string key, double time)
    {
        if (Te >= time && !fired.Contains(key)) { fired.Add(key); return true; }
        return false;
    }
    void Hop(double v) { if (allowMotion) y.Kick(v); }
    void Tilt(double v) { if (allowMotion) rot.Kick(v); }

    public void Poke() { if (state == St.Sleep) SetState(St.Wake); }

    void SetState(St s)
    {
        state = s; t0 = t; fired.Clear(); nudge = t;
        switch (s)
        {
            case St.Meeting: Hop(-45); Tilt(1.2); break;
            case St.Listening: Hop(-30); break;
            case St.Sent: Hop(-70); pressA = t + 0.1; break;
            case St.Finished: Hop(-150); Tilt(-1.6); pressB = t + 0.15; break;
            case St.Needs: Hop(-90); Tilt(-1.4); break;
            case St.Error: if (allowMotion) x.Kick(170); break;
            case St.Wake: Tilt(2); break;
        }
    }

    void Ambient()
    {
        var k = rng.NextDouble();
        if (k < 0.4)
        {
            glance = (rng.Next(2) == 0 ? -1 : 1, rng.Next(-1, 2), t + 1 + rng.NextDouble() * 0.6);
            pressD = t; pressDir = glance.Value.X;
        }
        else if (k < 0.6) { blink = t; dbl = true; }
        else if (k < 0.8) { Tilt((rng.Next(2) == 0 ? -1 : 1) * 1.3); pressB = t; }
        else Hop(-45);
    }

    static St StateFor(MoodKind k, St current) => k switch
    {
        MoodKind.Idle or MoodKind.Choosing => (current == St.Sleep || current == St.Wake) ? current : St.Idle,
        MoodKind.Meeting => St.Meeting,
        MoodKind.Listening => St.Listening,
        MoodKind.Finished => St.Finished,
        MoodKind.NeedsYou => St.Needs,
        MoodKind.Sent => St.Sent,
        MoodKind.Error => St.Error,
        MoodKind.Work => St.Meeting,
        MoodKind.WorkHigh => St.Needs,
        MoodKind.AskThinking => St.Idle,
        MoodKind.AskAnswer => St.Finished,
        _ => St.Idle,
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
        if (state == St.Idle && Te > 300) SetState(St.Sleep);
        if (state == St.Wake && Te > 2.6) SetState(St.Idle);
        if (t > nextAmbient && state == St.Idle) { Ambient(); nextAmbient = t + 5 + rng.NextDouble() * 3; }
        UpdateVoice(dt);
        if (state != St.Sleep && state != St.Error && state != St.Wake && t > nextBlink)
        {
            blink = t; dbl = rng.NextDouble() < 0.2; nextBlink = t + 2.6 + rng.NextDouble() * 3.6;
        }
        var (px, py) = Pointer ?? (0, 0);
        double tx = Clamp(px / 230, -1, 1) * 1.4, ty = Clamp(py / 230, -1, 1) * 1.2;
        if (glance is { } g && t < g.Until) { tx = g.X; ty = g.Y; } else glance = null;
        if (state == St.Listening) { tx *= 0.3; ty = 0; }
        if (state == St.Sleep || state == St.Wake) { tx = 0; ty = 0; }
        gazeX = (int)Clamp(Math.Round(tx, MidpointRounding.AwayFromZero), -1, 1);
        gazeY = (int)Clamp(Math.Round(ty, MidpointRounding.AwayFromZero), -1, 1);
        if (state == St.Finished && At("h2", 0.62)) Hop(-85);
        if (state == St.Error && At("k2", 0.3) && allowMotion) x.Kick(-130);
        if (state == St.Needs && t - nudge > 3.2) { nudge = t; Hop(-60); Tilt(1.3); }
        y.Step(dt); x.Step(dt); rot.Step(dt);
    }

    /// Simulated speech while listening (the real mic level is not plumbed into the model).
    void UpdateVoice(double dt)
    {
        if (state != St.Listening) { level += (0 - level) * (1 - Math.Exp(-dt * 9)); return; }
        var syl = Math.Pow(Math.Max(0, Math.Sin(t * 2 * Math.PI * 2.6 + Math.Sin(t * 1.3) * 2.6)), 1.4);
        var phrase = Clamp((Math.Sin(t * 0.55 + 3) * 0.5 + 0.35) * 1.6);
        var target = Clamp(syl * (0.25 + 0.75 * phrase) + 0.05);
        level += (target - level) * (1 - Math.Exp(-dt * (target > level ? 32 : 9)));
    }

    bool Closed()
    {
        static bool One(double d) => d >= 0 && d < 0.11;
        return One(t - blink) || (dbl && One(t - blink - 0.24));
    }

    static PathData RR(double x, double y, double w, double h, double r) => PathData.RoundRect(x, y, w, h, r);
    static PathData Circ(double x, double y, double r) => PathData.Circle(x, y, r);

    public void Draw(ICanvas c)
    {
        var s = state; var tt = t; var e = Te; var calm = allowMotion;

        var buzz = s == St.Needs && calm && e % 3.2 < 0.5 ? 0.03 * Math.Sin(tt * 70) : 0;
        var ang = rot.X * 0.1 + buzz;
        c.Translate(x.X, 24 + y.X);
        c.Rotate(ang);

        // ground shadow (counter-rotated so it stays flat)
        var lift = Math.Max(0, -y.X);
        c.Save(); c.Rotate(-ang);
        c.Fill(PathData.Ellipse(0, 1, 18, 2.5), Rgba.Black(0.35 * Clamp(1 - lift * 0.012)));
        c.Restore();

        // antenna + LED
        bool on = s switch
        {
            St.Idle => tt % 2.4 < 1.6,
            St.Meeting => tt % 1 < 0.5,
            St.Listening => level > 0.1,
            St.Needs => tt % 0.5 < 0.25,
            St.Error => Kit.Hash((int)(tt * 9)) > 0.3,
            St.Sleep => false,
            _ => true,
        };
        var led = Led(s);
        c.Stroke(new PathData().Move(12, -45).Line(15, -54), Col(0x8D897C), 1.5);
        if (on) c.Fill(Circ(15, -54.5, 5.2), Col(led, 0.3));
        c.Fill(Circ(15, -54.5, 2.2), on ? Col(led) : Col(0x4A4C55));

        // body
        var body = RR(-18, -46, 36, 46, 8);
        c.SoftShadow(body, Rgba.Black(0.3), 0, 3, 4.5);
        c.Fill(body, Paint.Linear(new Pt(0, -46), new Pt(0, 0), Col(0xF8F6F0), Col(0xDBD8CC)));
        c.Stroke(body, Rgba.Black(0.2), 0.7);
        c.Fill(RR(-14.5, -42.5, 29, 24, 4), Col(0x2B2D36));

        // LCD
        const double LX = -12.5, LY = -40.0, u = 1.78;
        var asleep = s == St.Sleep;
        var inv = false;
        if (s == St.Needs) inv = (int)(e / 0.45) % 2 == 0;
        if (s == St.Meeting) inv = e % 1.6 < 0.14;
        var bgc = inv ? Col(0x26311B) : asleep ? Col(0x8FA874) : Col(0xC8E6A0);
        var ink = inv ? Col(0xC8E6A0) : asleep ? Col(0x4A5C38) : Col(0x25301A);
        var lcd = RR(LX, LY, 25, 19, 2.5);
        c.Fill(lcd, bgc);
        c.Save();
        c.Clip(lcd);
        var jit = s == St.Error && e < 0.7 && calm ? (Kit.Hash((int)(tt * 20)) - 0.5 > 0 ? 0.9 : -0.9) : 0;
        void P(int col, int row, Rgba? colr = null) =>
            c.Fill(PathData.Rect(LX + 1.2 + col * u + jit, LY + 1.1 + row * u, u + 0.25, u + 0.25), colr ?? ink);
        void Pat(string[] g, int col, int row)
        {
            for (var j = 0; j < g.Length; j++)
                for (var i = 0; i < g[j].Length; i++)
                    if (g[j][i] == '1') P(col + i, row + j);
        }
        void Face()
        {
            var eyes = 0; // 0 open, 1 blink, 2 closed
            if (Closed()) eyes = 1;
            if (asleep) eyes = 2;
            if (s == St.Wake) eyes = e < 0.9 ? 2 : e < 1.2 ? 1 : 0;
            foreach (var L in new[] { 3, 9 })
            {
                if (eyes == 0) { for (var j = 0; j < 3; j++) for (var i = 0; i < 2; i++) P(L + i + gazeX, 2 + j + gazeY); }
                else if (eyes == 1) { P(L, 3); P(L + 1, 3); }
                else { P(L, 4); P(L + 1, 4); }
            }
            if (!asleep) { P(5, 7); P(6, 8); P(7, 8); P(8, 7); } else { P(6, 7); P(7, 7); }
        }

        if (s == St.Wake && e < 0.8)
        {
            var n = (int)(e / 0.8 * 10);
            for (var r = 0; r <= n; r++) for (var cc = r % 2; cc < 14; cc += 2) P(cc, r);
        }
        else switch (s)
        {
            case St.Meeting:
                for (var i = 3; i < 11; i++) { P(i, 1); P(i, 2); P(i, 8); }
                for (var j = 1; j < 9; j++) { P(3, j); P(10, j); }
                Pat(Five, 5, 3); P(4, 0); P(9, 0);
                break;
            case St.Listening:
                for (var i = 0; i < 7; i++)
                {
                    var band = Clamp(level * (0.55 + 0.45 * Math.Sin(tt * 9 + i * 1.7)));
                    var n = 1 + (int)Math.Round(band * 7, MidpointRounding.AwayFromZero);
                    for (var j = 0; j < n; j++) P(1 + i * 2, 8 - j);
                }
                break;
            case St.Sent:
                if (e < 0.7)
                {
                    var cc = (int)(e * 14) - 2;
                    for (var j = 0; j < 5; j++) for (var i = 0; i <= 2 - Math.Abs(j - 2); i++) P(cc + i, 2 + j);
                }
                else foreach (var (cc, r) in Tick) { P(cc, r); P(cc + 1, r); }
                break;
            case St.Finished:
                foreach (var (cc, r) in Tick) { P(cc, r); P(cc + 1, r); }
                if ((int)(tt * 6) % 2 == 1) { P(11, 1); P(12, 0); P(12, 2); P(1, 8); }
                break;
            case St.Needs:
                if (inv) Pat(Bang, 6, 1); else Face();
                break;
            case St.Error:
                for (var i = 0; i < 7; i++) { P(3 + i, 1 + i); P(4 + i, 1 + i); P(9 - i, 1 + i); P(10 - i, 1 + i); }
                break;
            default:
                Face();
                if (asleep)
                {
                    for (var j = 0; j < 2; j++)
                    {
                        var ph = ((e + j * 1.6) % 3.2) / 3.2;
                        c.Save(); c.Opacity = Math.Sin(Math.PI * ph);
                        Pat(Z, 10 + j, 4 - (int)(ph * 4) - j * 2);
                        c.Restore();
                    }
                }
                else if (s == St.Idle)
                {
                    // Blinking text cursor
                    if (tt % 1.0 < 0.5) { P(10, 9); P(11, 9); }
                }
                break;
        }
        for (var y0 = LY; y0 < LY + 19; y0 += 1.4) c.Fill(PathData.Rect(LX, y0, 25, 0.5), Rgba.Black(0.05));
        c.Restore();

        // controls
        var pd = tt - pressD < 0.25 ? pressDir * 0.7 : 0;
        static double Dn(double since) => since >= 0 && since < 0.18 ? 0.7 : 0;
        var pa = Dn(tt - pressA); var pb = Dn(tt - pressB);
        var pad = new Rgba(0.227, 0.235, 0.275);
        c.Fill(RR(-13.4 + pd, -10.8, 8.8, 2.9, 1), pad);
        c.Fill(RR(-10.5 + pd, -13.7, 2.9, 8.8, 1), pad);
        c.Fill(Circ(10.5, -11 + pa, 3.3), Col(0x2F5BFF));
        c.Fill(Circ(9.6, -12.2 + pa, 1.1), Rgba.White(0.35));
        c.Fill(Circ(4.8, -6.6 + pb, 3.3), Col(0xFF6B6B));
        c.Fill(Circ(3.9, -7.8 + pb, 1.1), Rgba.White(0.35));
        for (var i = 0; i < 6; i++)
        {
            var r = 0.65 + (s == St.Listening ? level * 0.9 * ((i + 1) % 3 != 0 ? 1 : 0.6) : 0);
            c.Fill(Circ(-8.5 + i * 3.4, -2.8, r), new Rgba(0.157, 0.157, 0.18, 0.55));
        }
    }
}
