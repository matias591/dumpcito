namespace Dumpcito.Core.Buddy;

/// A plush puppy: golden fur, big floppy ears that perk up when it needs you, a wagging tail, tongue out when happy and panting while listening. Port of DogSkin.swift.
public sealed class DogPainter : ICompanionPainter
{
    public double ShadowWidth => 40;

    static readonly Rgba Fur = Kit.Color(0xE6AE66), FurDark = Kit.Color(0xC98B4B), Ear = Kit.Color(0x9A6234), EarRim = Kit.Color(0x7A4A26);
    static readonly Rgba Cream = Kit.Color(0xFFF1DA), Ink = Kit.Color(0x2A1A12), Nose = Kit.Color(0x3A2218), Pink = Kit.Color(0xFF7A8A);

    /// Ellipse rotated about a pivot at (x, y); the ellipse is centred at (0, cy) in pivot space.
    static void Part(ICanvas c, double x, double y, double ang, double cy, double rx, double ry, Rgba fill, Rgba? rim = null, double rimW = 0.7)
    {
        c.Save();
        c.Translate(x, y);
        c.Rotate(ang);
        var p = PathData.Ellipse(0, cy, rx, ry);
        c.Fill(p, fill);
        if (rim is Rgba r) c.Stroke(p, r, rimW);
        c.Restore();
    }

    public void Render(ICanvas c, CompanionFrame f)
    {
        var s = f.State; var t = f.T; var e = f.E;
        var happy = s is CompanionState.Finished or CompanionState.Sent;

        // Tail, behind the body, wagging at the right hip.
        double wag = s switch
        {
            CompanionState.Finished or CompanionState.Sent => f.Motion ? Math.Sin(t * 17) * 0.55 : 0,
            CompanionState.Needs or CompanionState.Meeting => f.Motion ? Math.Sin(t * 10) * 0.35 : 0,
            CompanionState.Listening => f.Motion ? Math.Sin(t * 6) * 0.25 : 0,
            CompanionState.Idle or CompanionState.Wake => f.Motion ? Math.Sin(t * 2.4) * 0.14 : 0,
            _ => 0,
        };
        var tailAng = (s is CompanionState.Sleep or CompanionState.Error ? 0.35 : 0.8) + wag;
        Part(c, 13, -8, tailAng, -9, 3.8, 10.5, FurDark);
        Part(c, 13, -8, tailAng, -16.5, 3.2, 3.4, Cream);

        // Back feet, body, belly, front paws.
        foreach (var sx in new[] { -1.0, 1.0 }) c.Fill(PathData.Ellipse(sx * 11.5, -1.8, 4.8, 2.7), FurDark);
        var body = PathData.Ellipse(0, -13.5, 15.5, 12.5);
        c.Fill(body, Fur);
        c.Save();
        c.Clip(body);
        c.Fill(PathData.Ellipse(0, -9, 9.5, 9.5), Cream);
        c.Restore();
        c.Stroke(body, FurDark.WithAlpha(0.55), 0.7);
        foreach (var sx in new[] { -1.0, 1.0 })
        {
            var paw = PathData.Ellipse(sx * 7, -3.4, 4.9, 3.4);
            c.Fill(paw, Cream);
            c.Stroke(paw, FurDark.WithAlpha(0.7), 0.7);
            c.Fill(PathData.Ellipse(sx * 7, -2.4, 0.5, 0.5), FurDark);
        }

        // Head with an eye patch.
        var head = PathData.Ellipse(0, -31, 20.5, 17);
        c.Fill(head, Fur);
        c.Save();
        c.Clip(head);
        c.Fill(PathData.Ellipse(9.5, -34, 7.5, 7, 0.2), Ear);
        c.Restore();
        c.Stroke(head, FurDark.WithAlpha(0.55), 0.7);
        c.Fill(PathData.Ellipse(-8, -42.5, 5.5, 2, -0.35), Rgba.White(0.22));

        // Floppy ears: hang down, lift when it listens, perk right up when it needs you.
        double perk = s switch
        {
            CompanionState.Needs => f.Motion ? Kit.Clamp(e / 0.2) : 1,
            CompanionState.Listening => 0.5 + 0.25 * f.Level,
            CompanionState.Meeting => 0.7,
            CompanionState.Finished or CompanionState.Sent => 0.3,
            _ => 0,
        };
        var droop = s is CompanionState.Sleep or CompanionState.Error ? 0.18 : 0;
        foreach (var sx in new[] { -1.0, 1.0 })
        {
            var twitch = f.Motion && perk > 0.6 ? 0.06 * Math.Sin(t * 13 + sx) : 0;
            var cy = 7 - 12 * perk; var ry = 9.8 - 1.4 * perk;
            var ang = -sx * (0.3 + droop - 0.5 * perk + twitch);
            Part(c, sx * 14.5, -42, ang, cy, 5.9, ry, Ear, EarRim.WithAlpha(0.8));
        }

        Face(c, f, happy);

        switch (s)
        {
            case CompanionState.Finished or CompanionState.Sent: Kit.Sparkles(c, e, Kit.Color(0xFFC857), 1.05); break;
            case CompanionState.Needs: Kit.Bang(c, 23, -45 - (f.Motion ? 2 * Math.Abs(Math.Sin(t * 5)) : 0), (int)(e / 0.45) % 2 == 0 || !f.Motion); break;
            case CompanionState.Sleep: Kit.Zzz(c, e, 15, -46, Kit.Color(0x8A93A8)); break;
        }
    }

    static void Face(ICanvas c, CompanionFrame f, bool happy)
    {
        var s = f.State; var e = f.E;
        var wide = s is CompanionState.Meeting or CompanionState.Needs or CompanionState.Listening;

        // Muzzle and nose.
        c.Fill(PathData.Ellipse(0, -24.5, 9.8, 7.2), Cream);
        c.Fill(PathData.Ellipse(0, -28.4, 3.3, 2.3), Nose);
        c.Fill(PathData.Ellipse(-0.9, -29.1, 1, 0.55), Rgba.White(0.55));
        c.Stroke(new PathData().Move(0, -26.3).Line(0, -23.8), Ink, 0.9);

        // Eyes.
        foreach (var sx in new[] { -1.0, 1.0 })
        {
            double x = sx * 8, y = -33;
            double ex = f.GazeX * 1.3, ey = f.GazeY * 0.9;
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
                c.Stroke(new PathData().Move(x - 2.5, y).Quad(x, y + (s == CompanionState.Sleep ? 2.6 : 1.3), x + 2.5, y), Ink, 1.4);
            }
            else
            {
                var r = wide ? 3.1 : 2.7;
                c.Fill(PathData.Ellipse(x + ex, y + ey, r, r * (1 - f.Blink * 0.9)), Ink);
                c.Fill(PathData.Ellipse(x + ex - 0.9, y + ey - 1, 0.95, 0.95), Rgba.White());
            }
        }
        if (s == CompanionState.Needs)
            foreach (var sx in new[] { -1.0, 1.0 })
                c.Stroke(new PathData().Move(sx * 11.5, -38.6).Line(sx * 5, -40.8), Ear, 1.3);

        var cheek = Kit.Color(0xFF8FA3, happy ? 0.8 : 0.45);
        foreach (var sx in new[] { -1.0, 1.0 }) c.Fill(PathData.Ellipse(sx * 14, -26.5, 3, 2), cheek);

        // Mouth.
        const double my = -23.5;
        switch (s)
        {
            case CompanionState.Listening:
            {
                // Panting: mouth opens with the voice level, tongue lolls.
                var h = 1.1 + f.Level * 3.2;
                c.Fill(new PathData().Move(-4, my).Quad(0, my + h * 2.2, 4, my).Close(), Ink);
                c.Fill(PathData.Ellipse(0, my + 1.6 + h * 0.8, 2.3, 1.8 + h * 0.5), Pink);
                break;
            }
            case CompanionState.Finished or CompanionState.Sent:
            {
                c.Fill(new PathData().Move(-4.6, my).Quad(0, my + 10, 4.6, my).Close(), Ink);
                var wob = f.Motion ? 0.4 * Math.Sin(f.T * 10) : 0;
                c.Fill(PathData.Ellipse(wob, my + 4.6, 2.7, 3.4), Pink);
                c.Stroke(new PathData().Move(wob, my + 2.4).Line(wob, my + 5), Pink.WithAlpha(0.55), 0.6);
                break;
            }
            case CompanionState.Needs:
                c.Fill(PathData.Ellipse(0, my + 1, 1.7, 2.2), Ink);
                break;
            case CompanionState.Error:
            {
                var p = new PathData().Move(-4, my + 1.5);
                for (var i = 1; i <= 8; i++) p.Line(-4 + i, my + 1.5 + (i % 2 == 0 ? 0 : -1.5));
                c.Stroke(p, Ink, 1.2);
                break;
            }
            case CompanionState.Sleep:
            {
                var br = 0.6 + 0.5 * Math.Sin(e * 1.6);
                c.Fill(PathData.Ellipse(0, my + 1, 1.2 + br * 0.4, 0.8 + br * 0.5), Ink);
                break;
            }
            case CompanionState.Wake:
            {
                var yawn = e < 1.4 ? Math.Sin(Math.PI * Kit.Clamp(e / 1.4)) : 0;
                c.Fill(PathData.Ellipse(0, my + 1.5, 2.4 + yawn, 1 + yawn * 3.2), Ink);
                if (yawn > 0.3) c.Fill(PathData.Ellipse(0, my + 1.5 + yawn * 2.4, 1.7, 1.2 + yawn), Pink);
                break;
            }
            default:
                c.Stroke(new PathData().Move(-3.8, my).Quad(-1.9, my + 2.6, 0, my).Quad(1.9, my + 2.6, 3.8, my), Ink, 1.2);
                break;
        }
    }
}
