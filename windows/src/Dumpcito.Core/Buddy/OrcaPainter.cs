namespace Dumpcito.Core.Buddy;

/// A plush orca: black body, white belly, white eye patches, a dorsal fin and a blowhole that sprays. Port of OrcaSkin.swift.
public sealed class OrcaPainter : ICompanionPainter
{
    public double ShadowWidth => 42;

    static readonly Rgba Black1 = Kit.Color(0x3B4258), Black2 = Kit.Color(0x11141C), Rim = Kit.Color(0x5A6482);
    static readonly Rgba White1 = Kit.Color(0xFFFFFF), White2 = Kit.Color(0xD9E0EC), Ink = Kit.Color(0x0E1017), Water = Kit.Color(0x9BD8FF);

    public void Render(ICanvas c, CompanionFrame f)
    {
        var s = f.State; var t = f.T; var e = f.E;
        double wave = s switch
        {
            CompanionState.Finished or CompanionState.Sent => f.Motion ? Math.Sin(e * 14) * 0.55 * Kit.Clamp(1.6 - e) : 0,
            CompanionState.Needs => f.Motion ? Math.Sin(e * 10) * 0.35 : 0,
            CompanionState.Listening => 0.15 * f.Level,
            _ => 0,
        };
        var up = s is CompanionState.Finished or CompanionState.Sent ? 0.7 : (s == CompanionState.Needs ? 0.5 : 0);

        // Tail flukes peek out at the feet.
        foreach (var sx in new[] { -1.0, 1.0 })
        {
            var sway = f.Motion && s != CompanionState.Sleep ? 0.12 * Math.Sin(t * 3 + sx) * (s == CompanionState.Idle ? 0 : 1) : 0;
            c.Fill(PathData.Ellipse(sx * 10.5, -1.4, 6.2, 2.8, sx * (0.22 + sway)), Black2);
        }

        // Dorsal fin.
        var fin = new PathData().Move(-6.5, -41).Quad(-4, -51, 2.5, -58).Quad(6.5, -50, 8, -41).Close();
        c.Fill(fin, Paint.Linear(new(0, -58), new(0, -40), Black1, Black2));

        // Body.
        var body = PathData.Ellipse(0, -21, 21.5, 23);
        c.Fill(body, Paint.Linear(new(0, -44), new(0, 2), Black1, Black2));
        c.Stroke(body, Rim.WithAlpha(0.45), 0.7);
        c.Fill(PathData.Ellipse(-11, -37, 6, 2.4, -0.5), Rgba.White(0.18));

        // Belly.
        c.Save();
        c.Clip(body);
        c.Fill(PathData.Ellipse(0, -9, 14.5, 17), Paint.Linear(new(0, -26), new(0, 2), White1, White2));
        c.Restore();

        // Flippers (in front, lighter rim so they read against the body).
        foreach (var sx in new[] { -1.0, 1.0 })
        {
            var ang = -sx * (0.55 + up + wave);
            c.Save();
            c.Translate(sx * 19, -19);
            c.Rotate(ang);
            var flip = PathData.Ellipse(0, 6.5, 3.4, 8.2);
            // The gradient is defined in the canvas space at the time of the fill (already rotated), so it follows the flipper.
            c.Fill(flip, Paint.Linear(new(0, -4), new(sx * 3, 16), Black1, Black2));
            c.Stroke(flip, Rim.WithAlpha(0.8), 0.8);
            c.Restore();
        }

        // Blowhole.
        c.Fill(PathData.Ellipse(-7.5, -43, 2.4, 0.9), Kit.Color(0x070810));

        Face(c, f);
        Spout(c, f);

        switch (s)
        {
            case CompanionState.Finished or CompanionState.Sent: Kit.Sparkles(c, e, Kit.Color(0x7FD3FF), 1.05); break;
            case CompanionState.Needs: Kit.Bang(c, 22, -48 - (f.Motion ? 2 * Math.Abs(Math.Sin(t * 5)) : 0), (int)(e / 0.45) % 2 == 0 || !f.Motion); break;
            case CompanionState.Sleep: Kit.Zzz(c, e, 14, -44, Kit.Color(0x8A93A8)); break;
        }
    }

    static void Spout(ICanvas c, CompanionFrame f)
    {
        double amount = f.State switch
        {
            CompanionState.Needs or CompanionState.Meeting => 1,
            CompanionState.Listening => 0.35 + f.Level * 0.65,
            CompanionState.Finished => f.E < 1.8 ? 1 : 0,
            CompanionState.Sleep => 0,
            _ => f.PuffAge < 2.4 ? Math.Sin(Math.PI * Kit.Clamp(f.PuffAge / 2.4)) : 0,
        };
        if (amount <= 0.02) return;
        const int n = 9;
        for (var i = 0; i < n; i++)
        {
            var ph = (f.T * 1.25 + i / (double)n) % 1;
            var side = Kit.Hash(i + 3) * 2 - 1;
            var x = -7.5 + side * ph * 9;
            var y = -44 - (ph * (1 - ph)) * 4 * (14 + 7 * amount);
            var r = (1.9 - ph * 0.8) * (0.6 + 0.4 * amount);
            c.Fill(PathData.Ellipse(x, y, r, r), Water.WithAlpha(amount * (1 - ph * 0.6)));
        }
    }

    static void Face(ICanvas c, CompanionFrame f)
    {
        var s = f.State; var e = f.E;
        var happy = s is CompanionState.Finished or CompanionState.Sent;
        var wide = s is CompanionState.Meeting or CompanionState.Needs or CompanionState.Listening;

        foreach (var sx in new[] { -1.0, 1.0 })
        {
            double x = sx * 10.5, y = -32;
            c.Fill(PathData.Ellipse(x, y, 6.4, 4.4, sx * 0.35), Rgba.White());
            double ex = f.GazeX * 1.5, ey = f.GazeY * 1.0;
            if (s == CompanionState.Error)
            {
                c.Stroke(new PathData().Move(x - 2, y - 2).Line(x + 2, y + 2).Move(x + 2, y - 2).Line(x - 2, y + 2), Ink, 1.5);
            }
            else if (happy)
            {
                c.Stroke(new PathData().Move(x - 2.6, y + 1.3).Quad(x, y - 3.3, x + 2.6, y + 1.3), Ink, 1.6);
            }
            else if (f.Blink > 0.85)
            {
                c.Stroke(new PathData().Move(x - 2.4, y).Quad(x, y + (s == CompanionState.Sleep ? 2.3 : 1.2), x + 2.4, y), Ink, 1.4);
            }
            else
            {
                var r = wide ? 2.7 : 2.3;
                c.Fill(PathData.Ellipse(x + ex, y + ey, r, r * (1 - f.Blink * 0.9)), Ink);
                c.Fill(PathData.Ellipse(x + ex - 0.8, y + ey - 0.9, 0.85, 0.85), Rgba.White());
            }
        }
        if (s == CompanionState.Needs)
            foreach (var sx in new[] { -1.0, 1.0 })
                c.Stroke(new PathData().Move(sx * 15.5, -38.5).Line(sx * 7, -40.5), Kit.Color(0xE8EDF7), 1.2);

        var cheek = Kit.Color(0xFF8FA3, happy ? 0.85 : 0.5);
        foreach (var sx in new[] { -1.0, 1.0 }) c.Fill(PathData.Ellipse(sx * 10.5, -14, 3.2, 2), cheek);
        const double my = -15;
        switch (s)
        {
            case CompanionState.Listening:
            {
                var h = 0.9 + f.Level * 3.4;
                c.Fill(PathData.Ellipse(0, my + 0.5, 2.1 + f.Level * 0.8, h), Ink);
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
