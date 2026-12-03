namespace Dumpcito.Core.Buddy;

/// 8-bit mascot: everything snaps to a 16-column pixel grid, the whole body tints per state and the antenna LED
/// reports status. Port of Sources/BuddyUI/PixelSkin.swift.
public sealed class PixelEngine : ISkinEngine
{
    enum PS { Idle, Meeting, Listening, Thinking, Sent, Finished, Needs, Error, Sleep, Wake }
    enum CellKind { Outline, Shade, Highlight, Body }
    readonly record struct Cell(int C, int R, CellKind Kind);
    enum Eye { Open, Wide, Blink, Closed, Happy, Cross }

    struct Rgb
    {
        public double R, G, B;
        public Rgb(uint hex) { R = (hex >> 16) & 255; G = (hex >> 8) & 255; B = hex & 255; }
        public Rgb(double r, double g, double b) { R = r; G = g; B = b; }
        public void Approach(Rgb o, double f) { R += (o.R - R) * f; G += (o.G - G) * f; B += (o.B - B) * f; }
        public Rgb Mixed(Rgb o, double t) => new(R + (o.R - R) * t, G + (o.G - G) * t, B + (o.B - B) * t);
        public Rgba Color => new(R / 255, G / 255, B / 255, 1);
    }

    static Rgba Col(uint hex) => new Rgb(hex).Color;

    static uint BodyHex(PS s) => s switch
    {
        PS.Idle => 0x5EEAD4, PS.Meeting => 0xFDE047, PS.Listening => 0x7DD3FC, PS.Thinking => 0xC4B5FD, PS.Sent => 0x5EEAD4,
        PS.Finished => 0x86EFAC, PS.Needs => 0xFF7A8A, PS.Error => 0xB8B2AA, PS.Sleep => 0x3FBFAE, _ => 0x5EEAD4,
    };
    static uint LedHex(PS s) => s switch
    {
        PS.Idle => 0x22C55E, PS.Meeting => 0xFACC15, PS.Listening => 0x38BDF8, PS.Thinking => 0x22D3EE, PS.Sent => 0xFFFFFF,
        PS.Finished => 0x22C55E, PS.Needs => 0xFF3B4E, PS.Error => 0xFF3B4E, PS.Sleep => 0x2B2357, _ => 0xFFFFFF,
    };

    static readonly string[] GlyphZ = { "111", "001", "010", "100", "111" };
    static readonly string[] GlyphBang = { "11", "11", "11", "00", "11" };
    static readonly string[] GlyphPlus = { "010", "111", "010" };

    static readonly Cell[] Cells = BuildCells();
    static Cell[] BuildCells()
    {
        static bool Inside(int c, int r)
        {
            double x = c + 0.5, y = r + 0.5;
            double dx = Math.Max(Math.Max(5 - x, 0), x - 11), dy = Math.Max(Math.Max(5 - y, 0), y - 8);
            return r >= 0 && r < 13 && c >= 0 && c < 16 && dx * dx + dy * dy <= 25;
        }
        var list = new List<Cell>();
        for (var r = 0; r < 13; r++)
            for (var c = 0; c < 16; c++)
            {
                if (!Inside(c, r)) continue;
                var edge = !Inside(c - 1, r) || !Inside(c + 1, r) || !Inside(c, r - 1) || !Inside(c, r + 1);
                var kind = edge ? CellKind.Outline : r >= 9 ? CellKind.Shade : ((r == 1 || r == 2) && c >= 2 && c <= 4) ? CellKind.Highlight : CellKind.Body;
                list.Add(new Cell(c, r, kind));
            }
        return list.ToArray();
    }

    public bool Visible { get; set; } = true;
    public (double X, double Y)? Pointer { get; set; }

    PS state = PS.Idle;
    MoodKind kind = MoodKind.Idle;
    bool allowMotion = true;
    DateTimeOffset? calmAnchor;
    DateTimeOffset? last;
    readonly Random rng = new();

    const double U = 2.6;
    const double KScale = U / 3.1;

    double t, t0;
    Spring y = new(0, 0.4, 0.5), x = new(0, 0.18, 0.3);
    double blink = -9, nextBlink = 2, nextAmbient = 6, flick = -9, nudge, sendT = -9, level;
    bool dbl;
    (int X, int Y, double Until)? glance;
    readonly HashSet<string> fired = new();
    Rgb cur = new(0x5EEAD4), tgt = new(0x5EEAD4);
    int gazeX, gazeY;

    double Te => t - t0;

    bool IsCalm =>
        (state == PS.Idle || state == PS.Sleep) && glance == null && Te > 0.8 && level < 0.01 && t - blink > 0.7
        && t - flick > 0.5 && Math.Abs(y.V) < 1 && Math.Abs(y.X) < 0.5 && Math.Abs(x.V) < 1 && Math.Abs(x.X) < 0.5;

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
    void Hop(double v) { if (allowMotion) y.Kick(v * KScale); }

    public void Poke() { if (state == PS.Sleep) SetState(PS.Wake); }

    void SetState(PS s)
    {
        state = s; t0 = t; fired.Clear(); nudge = t;
        tgt = new Rgb(BodyHex(s));
        if (!allowMotion) return;
        switch (s)
        {
            case PS.Meeting: Hop(-45); break;
            case PS.Listening: Hop(-35); break;
            case PS.Sent: Hop(-80); break;
            case PS.Finished: Hop(-150); break;
            case PS.Needs: Hop(-90); break;
            case PS.Error: x.Kick(160 * KScale); break;
        }
    }

    void Ambient()
    {
        var k = rng.NextDouble();
        if (k < 0.35) glance = (rng.Next(2) == 0 ? -1 : 1, rng.Next(-1, 2), t + 1 + rng.NextDouble() * 0.6);
        else if (k < 0.55) { blink = t; dbl = true; }
        else if (k < 0.75) Hop(-40);
        else flick = t;
    }

    static PS StateFor(MoodKind kind, PS current) => kind switch
    {
        MoodKind.Idle or MoodKind.Choosing => (current == PS.Sleep || current == PS.Wake) ? current : PS.Idle,
        MoodKind.Meeting => PS.Meeting,
        MoodKind.Listening => PS.Listening,
        MoodKind.Finished => PS.Finished,
        MoodKind.NeedsYou => PS.Needs,
        MoodKind.Sent => PS.Sent,
        MoodKind.Error => PS.Error,
        MoodKind.Work => PS.Meeting,
        MoodKind.WorkHigh => PS.Needs,
        MoodKind.AskThinking => PS.Thinking,
        MoodKind.AskAnswer => PS.Finished,
        _ => PS.Idle,
    };

    public void Advance(DateTimeOffset now, MoodKind newKind, bool motion)
    {
        allowMotion = motion;
        var dt = Math.Min(0.05, Math.Max(0, (now - (last ?? now)).TotalSeconds)); last = now; t += dt;
        if (newKind != kind)
        {
            kind = newKind;
            var next = StateFor(newKind, state);
            if (next != state) SetState(next);
        }
        if (state == PS.Idle && Te > 300) SetState(PS.Sleep);
        if (state == PS.Wake && Te > 2.6) SetState(PS.Idle);
        if (t > nextAmbient && state == PS.Idle) { Ambient(); nextAmbient = t + 5 + rng.NextDouble() * 3; }
        UpdateVoice(dt);
        cur.Approach(tgt, 1 - Math.Exp(-dt * 6));
        if (state != PS.Sleep && state != PS.Thinking && state != PS.Error && state != PS.Wake && t > nextBlink)
        {
            blink = t; dbl = rng.NextDouble() < 0.2; nextBlink = t + 2.4 + rng.NextDouble() * 3.6;
        }
        var (px, py) = Pointer ?? (0, 0);
        double cx = Kit.Clamp(px / 230, -1, 1), cy = Kit.Clamp(py / 230, -1, 1);
        double tx = cx * 1.4, ty = cy * 1.2;
        if (glance is { } g && t < g.Until) { tx = g.X; ty = g.Y; } else glance = null;
        switch (state)
        {
            case PS.Meeting: tx = -1; ty = -1; break; // Mac default corner: bottom-trailing
            case PS.Thinking: case PS.Sent: tx = 1; ty = -1; break;
            case PS.Error: tx = 0; ty = 1; break;
            case PS.Sleep: case PS.Wake: tx = 0; ty = 0; break;
            case PS.Listening: tx *= 0.3; ty = 0; break;
        }
        gazeX = (int)Kit.Clamp(Math.Round(tx, MidpointRounding.AwayFromZero), -1, 1);
        gazeY = (int)Kit.Clamp(Math.Round(ty, MidpointRounding.AwayFromZero), -1, 1);
        if (state == PS.Finished && At("h2", 0.62)) Hop(-90);
        if (state == PS.Error && At("k2", 0.3) && allowMotion) x.Kick(-140 * KScale);
        if (state == PS.Needs && t - nudge > 3.2) { nudge = t; Hop(-70); }
        if (state == PS.Sent && At("throw", 0.2)) sendT = t;
        y.Step(dt); x.Step(dt);
    }

    void UpdateVoice(double dt)
    {
        if (state != PS.Listening) { level += (0 - level) * (1 - Math.Exp(-dt * 9)); return; }
        var syl = Math.Pow(Math.Max(0, Math.Sin(t * 2 * Math.PI * 2.6 + Kit.Noise1(t * 1.3) * 2.6)), 1.4);
        var phrase = Kit.Clamp((Kit.Noise1(t * 0.55 + 3) + 0.35) * 1.6);
        var target = Kit.Clamp(syl * (0.25 + 0.75 * phrase) + Kit.Noise1(t * 23) * 0.05 + 0.05);
        level += (target - level) * (1 - Math.Exp(-dt * (target > level ? 32 : 9)));
    }

    bool Closed()
    {
        static bool One(double d) => d >= 0 && d < 0.11;
        return One(t - blink) || (dbl && One(t - blink - 0.24));
    }

    static double Frac(double v, double m) => v % m;

    public void Draw(ICanvas ctx)
    {
        var s = state; var tt = t; var e = Te; var asleep = s == PS.Sleep; const double u = U; const double W = 16.0;
        var ink = Col(0x1D1147); var white = Rgba.White();
        var shade = cur.Mixed(new Rgb(20, 0, 60), 0.2).Color;
        var hi = cur.Mixed(new Rgb(255, 255, 255), 0.6).Color;
        var bodyColor = cur.Color; var led = Col(LedHex(s));

        double oy = Math.Round(y.X / u, MidpointRounding.AwayFromZero) * u, ox = Math.Round(x.X / u, MidpointRounding.AwayFromZero) * u;
        var squash = asleep || (allowMotion && y.X > -2 * KScale && Math.Abs(y.V) > 90 * KScale);
        var stretch = !squash && ((s == PS.Wake && e < 0.35) || (allowMotion && y.X < -u * 3));
        double x0 = -W * u / 2 + ox, y0 = -8.8 * u, ground = y0 + 18 * u;
        int MapR(int r) => r + (squash && r > 4 ? -1 : 0) + (stretch && r > 4 ? 1 : 0);
        void Px(int c, int r, Rgba col) =>
            ctx.Fill(PathData.Rect(x0 + c * u, y0 + (MapR(r) + 4) * u + oy + (squash ? u : 0), u + 0.35, u + 0.35), col);
        void Ex(int c, int r, Rgba col) =>
            ctx.Fill(PathData.Rect(x0 + c * u, y0 + (r + 4) * u + oy, u + 0.35, u + 0.35), col);
        void Pat(string[] g, int c, int r, Rgba col)
        {
            for (var j = 0; j < g.Length; j++) for (var i = 0; i < g[j].Length; i++) if (g[j][i] == '1') Ex(c + i, r + j, col);
        }
        void Op(double a) { ctx.Opacity = a; }

        // ground shadow
        var lift = Math.Max(0, -y.X / u); var sw = Math.Max(6, 12 - lift);
        ctx.Fill(PathData.Rect(x0 - ox + (W - sw) / 2 * u, ground - u * 0.3, sw * u, u * 0.8), Rgba.Black(0.3));

        // body
        foreach (var q in Cells)
        {
            if (squash && q.R == 4) continue;
            var col = q.Kind switch { CellKind.Outline => ink, CellKind.Shade => shade, CellKind.Highlight => hi, _ => bodyColor };
            Px(q.C, q.R, col);
            if (stretch && q.R == 4) Px(q.C, 5, col);
        }
        foreach (var c in new[] { 3, 4, 5, 10, 11, 12 }) Px(c, 13, ink); // feet

        // face
        var eye = Eye.Open;
        if (Closed()) eye = Eye.Blink;
        if (s == PS.Listening || s == PS.Needs) eye = Eye.Wide;
        if (s == PS.Sent || s == PS.Finished) eye = Eye.Happy;
        if (s == PS.Error) eye = Eye.Cross;
        if (asleep) eye = Eye.Closed;
        if (s == PS.Wake) eye = e < 0.5 ? Eye.Closed : e < 0.9 ? Eye.Blink : Eye.Open;
        int gx = gazeX, gy = gazeY;
        foreach (var L in new[] { 4, 10 })
        {
            switch (eye)
            {
                case Eye.Open:
                    for (var j = 0; j < 3; j++) for (var i = 0; i < 2; i++) Px(L + i + gx, 5 + j + gy, ink);
                    Px(L + gx, 5 + gy, white); break;
                case Eye.Wide:
                    for (var j = 0; j < 4; j++) for (var i = 0; i < 2; i++) Px(L + i + gx, 4 + j + gy, ink);
                    Px(L + gx, 4 + gy, white); break;
                case Eye.Blink: Px(L, 6, ink); Px(L + 1, 6, ink); break;
                case Eye.Closed: Px(L, 7, ink); Px(L + 1, 7, ink); break;
                case Eye.Happy: Px(L - 1, 7, ink); Px(L, 6, ink); Px(L + 1, 6, ink); Px(L + 2, 7, ink); break;
                case Eye.Cross:
                    foreach (var (i, j) in new[] { (0, 0), (2, 0), (1, 1), (0, 2), (2, 2) }) Px(L - 1 + i, 5 + j, ink);
                    break;
            }
        }
        if (s != PS.Error)
        {
            var blush = Col(0xFF8FAB);
            foreach (var c in new[] { 2, 3, 12, 13 }) Px(c, 9, blush);
        }
        (int, int)[] mouth = s switch
        {
            PS.Listening or PS.Needs => new[] { (7, 9), (8, 9), (7, 10), (8, 10) },
            PS.Error => new[] { (6, 10), (7, 9), (8, 9), (9, 10) },
            PS.Sleep => new[] { (7, 10), (8, 10) },
            PS.Sent or PS.Finished => new[] { (6, 9), (7, 9), (8, 9), (9, 9), (7, 10), (8, 10) },
            _ => new[] { (6, 9), (7, 10), (8, 10), (9, 9) },
        };
        foreach (var (c, r) in mouth) Px(c, r, ink);

        // antenna + LED
        var lit = s switch
        {
            PS.Idle => Frac(tt, 2.4) < 1.6,
            PS.Meeting => Frac(tt, 1) < 0.5,
            PS.Listening => level > 0.12,
            PS.Thinking => (int)(tt * 6) % 2 == 0,
            PS.Needs => Frac(tt, 0.66) < 0.33,
            PS.Error => Kit.Hash((int)(tt * 9)) > 0.3,
            PS.Sleep => false,
            _ => true,
        };
        var on = lit || (tt - flick < 0.3 && (int)((tt - flick) * 20) % 2 == 0);
        foreach (var (c, r) in new[] { (7, -2), (8, -2), (7, -1), (8, -1) }) Px(c, r, ink);
        if (on)
        {
            ctx.Save(); Op(0.28);
            foreach (var (c, r) in new[] { (6, -5), (7, -5), (8, -5), (9, -5), (6, -4), (9, -4), (6, -3), (9, -3), (7, -2), (8, -2) }) Ex(c, r, led);
            ctx.Restore();
        }
        foreach (var (c, r) in new[] { (7, -4), (8, -4), (7, -3), (8, -3) }) Ex(c, r, on ? led : Col(0x4B3F8A));

        // extras
        if (s == PS.Listening)
        {
            var n = 1 + (int)(level * 3.4 + Frac(tt * 3, 1) * 0.6);
            for (var i = 0; i < Math.Min(3, n); i++)
            {
                ctx.Save(); Op(0.9 - i * 0.2);
                foreach (var (a, b) in new[] { (0, 0), (1, 1), (1, 2), (1, 3), (0, 4) }) Ex(17 + i * 2 + a, 4 + b, bodyColor);
                ctx.Restore();
            }
        }
        if (s == PS.Thinking)
        {
            for (var i = 0; i < 3; i++)
            {
                var up = (int)(tt * 5) % 3 == i ? -1 : 0;
                foreach (var (a, b) in new[] { (0, 0), (1, 0), (0, 1), (1, 1) }) Ex(17 + i * 2 + a, 1 + up + b, white);
            }
        }
        if (s == PS.Needs) Pat(GlyphBang, 17, -2 + (int)(tt * 2.5) % 2, Col(0xFF3B4E));
        if (s == PS.Error)
        {
            var d = Frac(e * 2.2, 1); var drop = Col(0x7DD3FC);
            Ex(15, 5 + (int)(d * 4), drop); Ex(15, 6 + (int)(d * 4), drop);
        }
        if (asleep)
        {
            for (var j = 0; j < 2; j++)
            {
                var ph = Frac(e + j * 1.6, 3.2) / 3.2;
                ctx.Save(); Op(Math.Sin(Math.PI * ph));
                Pat(GlyphZ, 15 + j * 2 + (int)(ph * 3), 2 - (int)(ph * 6) - j, white);
                ctx.Restore();
            }
        }
        if (s == PS.Finished)
        {
            var cols = new[] { Col(0xFDE047), white, Col(0xFF8FAB) };
            foreach (var (c, r, d) in new[] { (-3, 2, 0.0), (18, 0, 0.2), (-2, 9, 0.45), (19, 8, 0.7), (9, -7, 0.3) })
            {
                var q = (e - d) / 1.6;
                if (q > 0 && q < 1 && (int)(tt * 8 + c) % 3 != 0) Pat(GlyphPlus, c, r - (int)(q * 3), cols[Math.Abs(c) % 3]);
            }
        }
        var ps = tt - sendT;
        if (ps > 0 && ps < 0.9)
        {
            var en = Kit.EaseOut(ps / 0.9); var c = 14 + (int)Math.Round(en * 11, MidpointRounding.AwayFromZero); var r = -1 - (int)Math.Round(en * 9, MidpointRounding.AwayFromZero);
            ctx.Save(); Op(ps > 0.7 ? (0.9 - ps) / 0.2 : 1);
            for (var i = 0; i < 6; i++) for (var j = 0; j < 4; j++) Ex(c + i, r + j, (i == 0 || i == 5 || j == 0 || j == 3) ? ink : white);
            foreach (var (a, b) in new[] { (1, 1), (2, 2), (3, 2), (4, 1) }) Ex(c + a, r + b, ink);
            ctx.Restore();
        }
    }
}
