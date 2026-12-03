namespace Dumpcito.Core.Buddy;

/// A pan-fried gyoza with a face: pleated top, golden crispy bottom, steam when something is up. Port of DumplingSkin.swift.
public sealed class DumplingPainter : ICompanionPainter
{
    public double ShadowWidth => 40;

    static readonly Pt A = new(-26, -5), Apex = new(0, -33), B = new(26, -5);
    static readonly Pt L1 = new(-30, -22), L2 = new(-14, -33), R1 = new(14, -33), R2 = new(30, -22);

    static PathData Shape() => new PathData().Move(A.X, A.Y)
        .Cubic(L1.X, L1.Y, L2.X, L2.Y, Apex.X, Apex.Y)
        .Cubic(R1.X, R1.Y, R2.X, R2.Y, B.X, B.Y)
        .Cubic(22, 3, -22, 3, A.X, A.Y).Close();

    static Pt Top(double u) => u < 0.5 ? Kit.Cubic(A, L1, L2, Apex, u * 2) : Kit.Cubic(Apex, R1, R2, B, (u - 0.5) * 2);

    static readonly Rgba Dough1 = Kit.Color(0xFFF8EA), Dough2 = Kit.Color(0xF2DAB0), Edge = Kit.Color(0xCFA96B), Ink = Kit.Color(0x3A2A1E), Blush = Kit.Color(0xFF8FA3);

    public void Render(ICanvas c, CompanionFrame f)
    {
        var s = f.State; var t = f.T; var e = f.E;
        Steam(c, f);

        var body = Shape();
        c.Fill(body, Paint.Linear(new(0, -34), new(0, 2), Dough1, Dough2));

        // Golden pan-fried bottom, clipped to the body.
        c.Save();
        c.Clip(body);
        var w = new PathData().Move(-30, 6).Line(-30, -8);
        for (var i = 0; i <= 30; i++) { double x = -30 + i * 2; w.Line(x, -7.5 + 1.4 * Math.Sin(x * 0.55)); }
        w.Line(30, 6).Close();
        c.Fill(w, Paint.Linear(new(0, -9), new(0, 2), Kit.Color(0xF0B45E), Kit.Color(0xC9792B)));
        foreach (var (x, y) in new[] { (-15.0, -2.0), (-4.0, -3.5), (9.0, -1.5), (18.0, -4.0) })
            c.Fill(PathData.Ellipse(x, y, 2.2, 1.1), Kit.Color(0x9C5A1E, 0.35));
        c.Restore();

        // Pleats along the top edge.
        var ridge = new PathData();
        for (var i = 0; i <= 24; i++) { var p = Top(i / 24.0); if (i == 0) ridge.Move(p.X, p.Y); else ridge.Line(p.X, p.Y); }
        var happy = s is CompanionState.Finished or CompanionState.Sent;
        for (var i = 1; i < 9; i++)
        {
            var u = i / 9.0; var p = Top(u);
            double dx = -p.X, dy = -14 - p.Y;
            var n = Math.Max(0.001, Math.Sqrt(dx * dx + dy * dy)); dx /= n; dy /= n;
            var len = 5.2 + (f.Motion && happy ? 1.1 * Math.Sin(t * 9 + i) : 0);
            var q = new PathData().Move(p.X, p.Y).Quad(p.X + dx * len * 0.5 + dy * 1.1, p.Y + dy * len * 0.5 - dx * 1.1, p.X + dx * len, p.Y + dy * len);
            c.Stroke(q, Edge.WithAlpha(0.9), 1.1);
        }
        c.Stroke(ridge, Edge, 1.3);
        c.Stroke(body, Edge.WithAlpha(0.55), 0.8);
        c.Fill(PathData.Ellipse(-13, -26, 5, 2.2, -0.55), Rgba.White(0.55));

        Face(c, f);

        switch (s)
        {
            case CompanionState.Finished or CompanionState.Sent: Kit.Sparkles(c, e, Kit.Color(0xFFC83D)); break;
            case CompanionState.Needs: Kit.Bang(c, 0, -44 - (f.Motion ? 2 * Math.Abs(Math.Sin(t * 5)) : 0), (int)(e / 0.45) % 2 == 0 || !f.Motion); break;
            case CompanionState.Sleep: Kit.Zzz(c, e, 18, -26, Kit.Color(0x8A93A8)); break;
        }
    }

    static void Steam(ICanvas c, CompanionFrame f)
    {
        double amount = f.State switch
        {
            CompanionState.Meeting or CompanionState.Needs => 1,
            CompanionState.Listening => 0.5 + f.Level * 0.5,
            CompanionState.Finished => f.E < 1.6 ? 1 : 0,
            CompanionState.Sleep => 0,
            _ => f.PuffAge < 2.4 ? Math.Sin(Math.PI * Kit.Clamp(f.PuffAge / 2.4)) : 0,
        };
        if (amount <= 0.02) return;
        for (var i = 0; i < 3; i++)
        {
            var ph = (f.T * 0.55 + i / 3.0) % 1;
            double x0 = (i - 1) * 9, rise = ph * 16;
            var sw = 4 * Math.Sin(f.T * 2 + i);
            var w = new PathData().Move(x0, -35 - rise).Cubic(x0 + sw, -38 - rise, x0 - sw, -42 - rise, x0 + 1, -45 - rise);
            c.Stroke(w, new Rgba(0.86, 0.88, 0.94, 0.75 * amount * Math.Sin(Math.PI * ph)), 2);
        }
    }

    static void Face(ICanvas c, CompanionFrame f)
    {
        var s = f.State; var e = f.E;
        double ex = f.GazeX * 1.5, ey = f.GazeY * 1.1;
        const double eyeY = -17, eyeX = 8.5;
        var wide = s is CompanionState.Meeting or CompanionState.Needs or CompanionState.Listening;
        var happy = s is CompanionState.Finished or CompanionState.Sent;

        var cheek = Blush.WithAlpha(happy ? 0.9 : 0.55);
        foreach (var sx in new[] { -1.0, 1.0 }) c.Fill(PathData.Ellipse(sx * 15, -11.5, 3.4, 2.1), cheek);

        foreach (var sx in new[] { -1.0, 1.0 })
        {
            var x = sx * eyeX;
            if (s == CompanionState.Error)
            {
                var p = new PathData().Move(x - 2.2, eyeY - 2.2).Line(x + 2.2, eyeY + 2.2).Move(x + 2.2, eyeY - 2.2).Line(x - 2.2, eyeY + 2.2);
                c.Stroke(p, Ink, 1.6);
            }
            else if (happy)
            {
                c.Stroke(new PathData().Move(x - 2.6, eyeY + 1.4).Quad(x, eyeY - 3.4, x + 2.6, eyeY + 1.4), Ink, 1.7);
            }
            else if (f.Blink > 0.85)
            {
                c.Stroke(new PathData().Move(x - 2.4, eyeY).Quad(x, eyeY + (s == CompanionState.Sleep ? 2.4 : 1.2), x + 2.4, eyeY), Ink, 1.5);
            }
            else
            {
                double rx = wide ? 2.6 : 2.1, ry = (wide ? 3.3 : 2.7) * (1 - f.Blink * 0.9);
                c.Fill(PathData.Ellipse(x + ex, eyeY + ey, rx, ry), Ink);
                c.Fill(PathData.Ellipse(x + ex - 0.7, eyeY + ey - 0.9, 0.8, 0.8), Rgba.White(0.9));
            }
        }
        if (s == CompanionState.Needs)
        {
            foreach (var sx in new[] { -1.0, 1.0 })
                c.Stroke(new PathData().Move(sx * 12.4, -22).Line(sx * 5.6, -24.6), Ink, 1.3);
            var d = (e * 1.2) % 1;
            c.Fill(PathData.Ellipse(19, -25 + d * 7, 1.5, 2.1), Kit.Color(0x6EC1FF, 1 - d * 0.7));
        }

        const double my = -10.5;
        switch (s)
        {
            case CompanionState.Listening:
            {
                var h = 0.9 + f.Level * 3.6;
                c.Fill(PathData.Ellipse(0, my + 0.5, 2.2 + f.Level * 0.8, h), Ink);
                c.Fill(PathData.Ellipse(0, my + 0.5 + h * 0.45, 1.4, h * 0.4), Kit.Color(0xFF7A8A));
                break;
            }
            case CompanionState.Finished or CompanionState.Sent:
                c.Fill(new PathData().Move(-4, my - 1).Quad(0, my + 7, 4, my - 1).Close(), Ink);
                c.Fill(PathData.Ellipse(0, my + 2.4, 1.9, 1.1), Kit.Color(0xFF7A8A));
                break;
            case CompanionState.Needs:
                c.Fill(PathData.Ellipse(0, my + 1, 1.7, 2.1), Ink);
                break;
            case CompanionState.Error:
            {
                var p = new PathData().Move(-4, my + 1.5);
                for (var i = 1; i <= 8; i++) p.Line(-4 + i, my + 1.5 + (i % 2 == 0 ? 0 : -1.5));
                c.Stroke(p, Ink, 1.3);
                break;
            }
            case CompanionState.Sleep:
            {
                var br = 0.6 + 0.5 * Math.Sin(e * 1.6);
                c.Fill(PathData.Ellipse(0, my + 1, 1.2 + br * 0.4, 0.9 + br * 0.6), Ink);
                break;
            }
            case CompanionState.Wake:
            {
                var yawn = e < 1.4 ? Math.Sin(Math.PI * Kit.Clamp(e / 1.4)) : 0;
                c.Fill(PathData.Ellipse(0, my + 1, 2 + yawn, 1 + yawn * 3.4), Ink);
                break;
            }
            default:
                c.Stroke(new PathData().Move(-3, my).Quad(0, my + 3.4, 3, my), Ink, 1.4);
                break;
        }
    }
}
