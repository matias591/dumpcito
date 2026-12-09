namespace Dumpcito.Core.Buddy;

/// The BizzApps symbol as a character: a three-tier isometric cube (UI, logic, data). The tiers hop and stack, the top one lifts off
/// when something needs you, and everything settles when it sleeps. Brand colours from the BizzApps logo kit. Port of BizzAppsSkin.swift.
public sealed class BizzAppsPainter : ICompanionPainter
{
    public double ShadowWidth => 36;

    const double Sc = 0.54, Slope = 0.577;
    static readonly Rgba Left = Kit.Color(0x98B3FF), Right = Kit.Color(0x2F5BD3), Aqua = Kit.Color(0x45E0D6), Teal = Kit.Color(0x3CC9CF), Navy = Kit.Color(0x071330);

    /// Logo-kit coordinates (120 box) to design units: centre edge on x = 0, bottom vertex on the ground.
    static Pt P(double x, double y) => new((x - 60) * Sc, (y - 106) * Sc);
    static PathData Poly(double[] v)
    {
        var p = new PathData();
        for (var i = 0; i < v.Length; i += 2) { var q = P(v[i], v[i + 1]); if (i == 0) p.Move(q.X, q.Y); else p.Line(q.X, q.Y); }
        return p.Close();
    }
    static double[] Mirror(double[] v) { var r = new double[v.Length]; for (var i = 0; i < v.Length; i += 2) { r[i] = 120 - v[i]; r[i + 1] = v[i + 1]; } return r; }
    static double[] Shifted(double[] v, double dy) { var r = (double[])v.Clone(); for (var i = 1; i < r.Length; i += 2) r[i] += dy; return r; }

    static readonly double[][] BandsL =
    {
        new[] { 58.30, 105.02, 21.89, 84, 21.89, 71.95, 58.30, 92.97 },
        new[] { 58.30, 89.04, 21.89, 68.02, 21.89, 55.98, 58.30, 76.99 },
        new[] { 58.30, 73.07, 21.89, 52.05, 21.89, 41.96, 58.30, 62.98 },
    };
    static readonly PathData[] LeftP = BandsL.Select(Poly).ToArray(), RightP = BandsL.Select(b => Poly(Mirror(b))).ToArray();
    static readonly double[] TopFace = { 96.41, 39.02, 60, 18, 23.59, 39.02, 60, 60.04 };
    static readonly PathData TopP = Poly(TopFace);
    /// Top face of the lower tiers, only visible when the tier above has lifted off.
    static readonly PathData[] Exposed = { Poly(Shifted(TopFace, 29.99)), Poly(Shifted(TopFace, 14.02)) };
    static readonly double[] BandY = { (99.0 - 106) * Sc, (83.0 - 106) * Sc };

    /// Wraps a point on the two visible faces: v is height from the tier's centre line, u runs across the centre edge.
    static Pt Warp(double u, double v) => new(u, v - Slope * Math.Abs(u));

    static PathData Ellipse(double u0, double v0, double rx, double ry)
    {
        var p = new PathData();
        for (var i = 0; i < 18; i++)
        {
            var a = i / 18.0 * 2 * Math.PI;
            var q = Warp(u0 + rx * Math.Cos(a), v0 + ry * Math.Sin(a));
            if (i == 0) p.Move(q.X, q.Y); else p.Line(q.X, q.Y);
        }
        return p.Close();
    }

    static Pt[] Curve(double u0, double u1, int n, Func<double, double> v)
    {
        var r = new Pt[n + 1];
        for (var i = 0; i <= n; i++) { var u = u0 + (u1 - u0) * i / n; r[i] = Warp(u, v(u)); }
        return r;
    }

    static PathData Line(Pt[] pts)
    {
        var p = new PathData().Move(pts[0].X, pts[0].Y);
        for (var i = 1; i < pts.Length; i++) p.Line(pts[i].X, pts[i].Y);
        return p;
    }

    static double Ease(double x) => 1 - Math.Pow(1 - Kit.Clamp(x), 3);

    public void Render(ICanvas c, CompanionFrame f)
    {
        var s = f.State; var t = f.T; var e = f.E; var m = f.Motion;
        var happy = s is CompanionState.Finished or CompanionState.Sent;

        var lift = new double[3]; var dx = new double[3]; var wob = 0.0;
        switch (s)
        {
            case CompanionState.Idle: if (m) for (var i = 0; i < 3; i++) lift[i] = 0.4 + 0.4 * Math.Sin(t * 2.2 - i * 0.7); break;
            case CompanionState.Meeting: if (m) for (var i = 0; i < 3; i++) lift[i] = 0.5 + i * 0.35 * Math.Abs(Math.Sin(t * 5 - i * 0.5)); break;
            case CompanionState.Listening: for (var i = 0; i < 3; i++) lift[i] = f.Level * (0.7 + 0.8 * i); break;
            case CompanionState.Finished or CompanionState.Sent:
            {
                var hop = s == CompanionState.Finished ? 1.0 : 0.6; var span = s == CompanionState.Finished ? 2.2 : 1.3;
                for (var i = 0; i < 3; i++)
                {
                    var k = e - i * 0.1;
                    if (!m || k <= 0 || k >= span) continue;
                    var env = Kit.Clamp(1 - k / span);
                    lift[i] = Math.Abs(Math.Sin(k * 7.5)) * (3.2 + 2.2 * i) * hop * env;
                }
                break;
            }
            case CompanionState.Needs:
            {
                var lo = Ease(e / 0.22);
                lift[2] = 9 * lo + (m ? 0.9 * Math.Sin(e * 4) : 0);
                lift[1] = m ? 0.3 * Math.Sin(e * 4 + 1) : 0;
                wob = m ? 0.07 * Math.Sin(e * 6) * lo : 0;
                break;
            }
            case CompanionState.Error: dx = new[] { 0, -1.2, 1.4 }; lift[2] = m ? 0.6 * Math.Abs(Math.Sin(e * 9)) : 0; break;
            case CompanionState.Sleep: for (var i = 0; i < 3; i++) lift[i] = -i * 2.15 + (m ? 0.15 * Math.Sin(e * 1.6 - i * 0.5) : 0); break;
            case CompanionState.Wake:
            {
                var a = Ease(e / 1.3);
                for (var i = 0; i < 3; i++) lift[i] = -i * 2.15 * (1 - a) + (m ? 0.7 * Math.Sin(Math.PI * Kit.Clamp(e / 1.3)) * i : 0);
                break;
            }
        }
        // Tiers never pass through each other.
        lift[1] = Math.Max(lift[1], lift[0] - 2.15); lift[2] = Math.Max(lift[2], lift[1] - 2.15);

        for (var i = 0; i < 3; i++)
        {
            c.Save();
            c.Translate(dx[i], -lift[i]);
            if (i == 2 && wob != 0)
            {
                var ctr = P(60, 45);
                c.Translate(ctr.X, ctr.Y); c.Rotate(wob); c.Translate(-ctr.X, -ctr.Y);
            }
            if (i < 2)
            {
                var a = Kit.Clamp((lift[i + 1] - lift[i] - 1.2) / 3);
                if (a > 0.01) c.Fill(Exposed[i], Teal.WithAlpha(a));
            }
            c.Fill(LeftP[i], Left);
            c.Fill(RightP[i], Right);
            if (i == 2) c.Fill(TopP, Aqua);
            if (i == 1) Eyes(c, f, happy);
            if (i == 0) Mouth(c, f);
            c.Restore();
        }

        switch (s)
        {
            case CompanionState.Finished or CompanionState.Sent: Kit.Sparkles(c, e, Aqua, 1.05); break;
            case CompanionState.Needs:
                Kit.Bang(c, 20, -49 - lift[2] - (m ? 2 * Math.Abs(Math.Sin(e * 5)) : 0), (int)(e / 0.45) % 2 == 0 || !m);
                if (e < 0.7)
                {
                    var a = 1 - e / 0.7; var y = P(0, 52).Y - lift[2] * 0.5;
                    foreach (var sx in new[] { -1.0, 1.0 })
                    {
                        var p = new PathData();
                        foreach (var (ox, oy) in new[] { (24.0, -0.5), (23.0, -4.0), (23.0, 3.0) })
                            p.Move(sx * (ox + e * 6), y + oy * (1 + e)).Line(sx * (ox + 3.4 + e * 6), y + oy * (1 + e) * 1.4);
                        c.Stroke(p, Aqua.WithAlpha(a), 1.2);
                    }
                }
                break;
            case CompanionState.Sleep: Kit.Zzz(c, e, 12, -38 + lift[2], Aqua); break;
        }
    }

    static void Eyes(ICanvas g, CompanionFrame f, bool happy)
    {
        var s = f.State;
        var wide = s is CompanionState.Meeting or CompanionState.Needs or CompanionState.Listening;
        var closed = f.Blink > 0.85 || s == CompanionState.Sleep;
        double v0 = BandY[1], rx = wide ? 2.7 : 2.5, ry = (wide ? 3.3 : 3.0) * (1 - f.Blink * 0.9);
        foreach (var sx in new[] { -1.0, 1.0 })
        {
            var u0 = sx * 8.4;
            if (s == CompanionState.Error)
            {
                var p = new PathData();
                foreach (var (a, b) in new[] { (-1.4, -1.4), (-1.4, 1.4) })
                {
                    var q = Warp(u0 + a, v0 + b); var r = Warp(u0 - a, v0 - b);
                    p.Move(q.X, q.Y).Line(r.X, r.Y);
                }
                g.Stroke(p, Navy, 1.2);
            }
            else if (happy || closed)
            {
                var arch = happy;
                var pts = Curve(u0 - 2, u0 + 2, 8, u => v0 + (arch ? -1 : 0.9) * 1.9 * (1 - Math.Pow((u - u0) / 2, 2)) + (arch ? 1.0 : -0.4));
                g.Stroke(Line(pts), Navy, 1.3);
            }
            else
            {
                g.Fill(Ellipse(u0, v0, rx, ry), Rgba.White());
                double px = u0 + f.GazeX * 0.8, py = v0 + f.GazeY * 0.7;
                g.Fill(Ellipse(px, py, rx * 0.62, ry * 0.72), Navy);
                g.Fill(Ellipse(px - 0.45, py - 0.7, 0.5, 0.5), Rgba.White());
            }
        }
    }

    static void Mouth(ICanvas g, CompanionFrame f)
    {
        var s = f.State; var e = f.E;
        var v0 = BandY[0]; const double hw = 4.2;
        double open = 0;
        switch (s)
        {
            case CompanionState.Finished or CompanionState.Sent: open = 1; break;
            case CompanionState.Needs: open = 0.55; break;
            case CompanionState.Listening: open = f.Level > 0.12 ? 0.25 + f.Level * 0.75 : 0; break;
            case CompanionState.Wake: open = e < 1.4 ? Math.Sin(Math.PI * Kit.Clamp(e / 1.4)) : 0; break;
            case CompanionState.Sleep: open = 0.28 + (f.Motion ? 0.08 * Math.Sin(e * 1.6) : 0); break;
        }
        if (s == CompanionState.Error)
        {
            var pts = Curve(-hw, hw, 8, u => v0 + 0.4 + ((int)Math.Round((u + hw) / hw * 4) % 2 == 0 ? 0 : -1.1));
            g.Stroke(Line(pts), Navy, 1.1);
        }
        else if (open > 0.1)
        {
            var w = s is CompanionState.Needs or CompanionState.Sleep ? hw * 0.5 : (s == CompanionState.Listening ? hw * 0.8 : hw);
            var depth = s is CompanionState.Needs or CompanionState.Sleep or CompanionState.Listening ? 3.6 : 3.0;
            var top = Curve(-w, w, 10, _ => v0 - 0.6);
            var bot = Curve(-w, w, 10, u => v0 - 0.6 + depth * open * (1 - Math.Pow(u / w, 2)));
            var p = new PathData().Move(top[0].X, top[0].Y);
            for (var i = 1; i < top.Length; i++) p.Line(top[i].X, top[i].Y);
            for (var i = bot.Length - 1; i >= 0; i--) p.Line(bot[i].X, bot[i].Y);
            g.Fill(p.Close(), Navy);
        }
        else
        {
            var pts = Curve(-hw, hw, 10, u => v0 - 0.3 + 1.6 * (1 - Math.Pow(u / hw, 2)));
            g.Stroke(Line(pts), Navy, 1.2);
        }
    }
}
