namespace Dumpcito.Core.Buddy;

/// The Orca AI Seapod as a character: a rounded Orca-violet (#5B3CC4) body on a mount, a dark lens-visor face with cyan eyes,
/// side sensor arms, and an antenna whose tip is the status LED (green idle, cyan busy, amber needs you, red error).
/// Look taken from the Seapod drawing in product-onboarding-video (compositions/seapod.html); solid fills only. Port of SeapodSkin.swift.
public sealed class SeapodPainter : ICompanionPainter
{
    public double ShadowWidth => 40;

    static readonly Rgba Violet = Kit.Color(0x5B3CC4), VioletDark = Kit.Color(0x4C31AB), VioletRim = Kit.Color(0x8268E0), Mount = Kit.Color(0x3A2490);
    static readonly Rgba Visor = Kit.Color(0x0A083C), Cyan = Kit.Color(0x99FFFE), Lilac = Kit.Color(0x98B3FF), Alert = Kit.Color(0xFF8A80);

    static (uint Hex, bool On, double Dim) Led(CompanionFrame f) => f.State switch
    {
        CompanionState.Idle => (0x3DDC84u, true, 1.0),
        CompanionState.Meeting or CompanionState.Listening => (0x99FFFEu, true, 1.0),
        CompanionState.Sent or CompanionState.Finished => (0x3DDC84u, true, 1.0),
        CompanionState.Needs => (0xFFB020u, (int)(f.E / 0.45) % 2 == 0 || !f.Motion, 1.0),
        CompanionState.Error => (0xFF5A4Eu, true, 1.0),
        CompanionState.Sleep => (0x3DDC84u, true, 0.35 + (f.Motion ? 0.15 * Math.Sin(f.E * 1.6) : 0)),
        _ => (f.E < 1.2 ? 0xFFB020u : 0x3DDC84u, true, 1.0),
    };

    public void Render(ICanvas c, CompanionFrame f)
    {
        var s = f.State; var t = f.T; var e = f.E;
        double wave = s switch
        {
            CompanionState.Finished or CompanionState.Sent => f.Motion ? Math.Sin(e * 14) * 0.5 * Kit.Clamp(1.6 - e) : 0,
            CompanionState.Needs => f.Motion ? Math.Sin(e * 10) * 0.3 : 0,
            CompanionState.Listening => 0.15 * f.Level,
            _ => 0,
        };
        var up = s is CompanionState.Finished or CompanionState.Sent ? 0.7 : (s == CompanionState.Needs ? 0.5 : 0);

        // Mount: foot plate and stem.
        c.Fill(PathData.Ellipse(0, -1.8, 11.5, 2.8), Mount);
        c.Fill(PathData.RoundRect(-4, -11, 8, 9, 2.5), Lilac);

        // Antenna (behind the body); the tip is the status LED.
        var sleepy = s == CompanionState.Sleep;
        var sway = f.Motion && !sleepy ? 0.9 * Math.Sin(t * 2) + (s == CompanionState.Needs ? 0.8 * Math.Sin(t * 12) : 0) : 0;
        double tx = sleepy ? 12 : 9 + sway, ty = sleepy ? -49.5 : -54.5;
        c.Stroke(new PathData().Move(6, -41).Quad(sleepy ? 11 : 6.5 + sway * 0.4, sleepy ? -48 : -49, tx, ty), Lilac, 1.7);

        // Sensor arms at the sides, like little flippers.
        foreach (var sx in new[] { -1.0, 1.0 })
        {
            var ang = -sx * (0.5 + up + wave);
            c.Save();
            c.Translate(sx * 19.5, -23);
            c.Rotate(ang);
            var arm = PathData.Ellipse(0, 5.5, 3.1, 6.8);
            c.Fill(arm, VioletDark);
            c.Stroke(arm, VioletRim.WithAlpha(0.9), 0.8);
            c.Restore();
        }

        // Body.
        var body = PathData.RoundRect(-20, -43, 40, 34, 15);
        c.Fill(body, Violet);
        c.Save();
        c.Clip(body);
        c.Fill(PathData.Ellipse(0, 4, 27, 16), VioletDark);
        c.Restore();
        c.Stroke(body, VioletRim.WithAlpha(0.8), 0.7);
        c.Fill(PathData.Ellipse(-12, -39, 5.5, 2.1, -0.5), Rgba.White(0.2));
        // Top camera nub.
        c.Fill(PathData.Ellipse(-9, -43.4, 4.2, 1.7), Lilac);

        // Chest pips: a level meter while listening, a scanning sweep while it works.
        var l = Led(f);
        for (var i = 0; i < 3; i++)
        {
            var lit = s switch
            {
                CompanionState.Listening => f.Level > i * 0.28 + 0.08,
                CompanionState.Meeting => f.Motion ? (int)(t * 4) % 3 == i : i == 1,
                CompanionState.Needs => l.On,
                CompanionState.Finished or CompanionState.Sent or CompanionState.Error => true,
                _ => false,
            };
            c.Fill(PathData.Ellipse((i - 1) * 5, -12.6, 1.3, 1.3), lit ? Kit.Color(l.Hex) : Lilac.WithAlpha(0.35));
        }

        Face(c, f);

        // Status LED with a soft halo.
        if (l.On)
        {
            var pulse = f.Motion && s is CompanionState.Idle or CompanionState.Sleep or CompanionState.Listening ? 0.18 * Math.Sin(t * 3) : 0;
            c.Fill(PathData.Ellipse(tx, ty, 5.6 + pulse * 3, 5.6 + pulse * 3), Kit.Color(l.Hex, 0.28 * l.Dim));
            c.Fill(PathData.Ellipse(tx, ty, 3.1, 3.1), Kit.Color(l.Hex, l.Dim));
            c.Fill(PathData.Ellipse(tx - 0.8, ty - 0.9, 0.9, 0.9), Rgba.White(0.8 * l.Dim));
        }
        else
        {
            c.Fill(PathData.Ellipse(tx, ty, 3.1, 3.1), Kit.Color(0x6B5B2A));
        }
        Signal(c, f, tx, ty, l.Hex);

        switch (s)
        {
            case CompanionState.Finished or CompanionState.Sent: Kit.Sparkles(c, e, Cyan, 1.05); break;
            case CompanionState.Needs: Kit.Bang(c, 24, -48 - (f.Motion ? 2 * Math.Abs(Math.Sin(t * 5)) : 0), (int)(e / 0.45) % 2 == 0 || !f.Motion); break;
            case CompanionState.Sleep: Kit.Zzz(c, e, 15, -46, Kit.Color(0x8A93A8)); break;
        }
    }

    /// Radio arcs that ripple out of the antenna, like the Orca spout.
    static void Signal(ICanvas c, CompanionFrame f, double tx, double ty, uint hex)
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
        for (var i = 0; i < 2; i++)
        {
            var ph = (f.T * 0.9 + i * 0.5) % 1;
            var r = 6 + ph * 9;
            var p = new PathData();
            for (var k = 0; k <= 8; k++)
            {
                var a = -Math.PI * 0.5 - 0.2 + (k / 8.0) * 1.0 - 0.3;
                double px = tx + Math.Cos(a) * r, py = ty + Math.Sin(a) * r;
                if (k == 0) p.Move(px, py); else p.Line(px, py);
            }
            c.Stroke(p, Kit.Color(hex, amount * (1 - ph) * 0.8), 1.2);
        }
    }

    static void Face(ICanvas c, CompanionFrame f)
    {
        var s = f.State; var e = f.E;
        var happy = s is CompanionState.Finished or CompanionState.Sent;
        var wide = s is CompanionState.Meeting or CompanionState.Needs or CompanionState.Listening;

        // Lens visor.
        var v = PathData.RoundRect(-15.5, -37, 31, 21, 9.5);
        c.Fill(v, Visor);
        c.Stroke(v, Cyan.WithAlpha(0.45), 0.9);

        foreach (var sx in new[] { -1.0, 1.0 })
        {
            double x = sx * 6.3, y = -29;
            double ex = f.GazeX * 1.4, ey = f.GazeY * 1.0;
            if (s == CompanionState.Error)
            {
                c.Stroke(new PathData().Move(x - 2, y - 2).Line(x + 2, y + 2).Move(x + 2, y - 2).Line(x - 2, y + 2), Alert, 1.5);
            }
            else if (happy)
            {
                c.Stroke(new PathData().Move(x - 2.6, y + 1.3).Quad(x, y - 3.3, x + 2.6, y + 1.3), Cyan, 1.6);
            }
            else if (f.Blink > 0.85)
            {
                c.Stroke(new PathData().Move(x - 2.4, y).Quad(x, y + (s == CompanionState.Sleep ? 2.4 : 1.3), x + 2.4, y), Cyan, 1.4);
            }
            else
            {
                var r = wide ? 3.0 : 2.6;
                c.Fill(PathData.Ellipse(x + ex, y + ey, r, r * (1 - f.Blink * 0.9)), Cyan);
                c.Fill(PathData.Ellipse(x + ex - 0.8, y + ey - 0.9, 0.9, 0.9), Rgba.White());
            }
        }
        if (s == CompanionState.Needs)
            foreach (var sx in new[] { -1.0, 1.0 })
                c.Stroke(new PathData().Move(sx * 10.5, -34.5).Line(sx * 3.5, -36), Lilac, 1.1);

        var cheek = Kit.Color(0xFF8FA3, happy ? 0.7 : 0.4);
        foreach (var sx in new[] { -1.0, 1.0 }) c.Fill(PathData.Ellipse(sx * 11.5, -21.5, 2.3, 1.4), cheek);

        const double my = -21;
        switch (s)
        {
            case CompanionState.Listening:
            {
                var h = 0.9 + f.Level * 2.8;
                c.Fill(PathData.Ellipse(0, my + 0.4, 1.9 + f.Level * 0.7, h), Cyan);
                break;
            }
            case CompanionState.Finished or CompanionState.Sent:
                c.Fill(new PathData().Move(-3.6, my - 1).Quad(0, my + 5.6, 3.6, my - 1).Close(), Cyan);
                break;
            case CompanionState.Needs:
                c.Fill(PathData.Ellipse(0, my + 0.8, 1.5, 1.9), Cyan);
                break;
            case CompanionState.Error:
            {
                var p = new PathData().Move(-3.5, my + 1);
                for (var i = 1; i <= 7; i++) p.Line(-3.5 + i, my + 1 + (i % 2 == 0 ? 0 : -1.3));
                c.Stroke(p, Alert, 1.2);
                break;
            }
            case CompanionState.Sleep:
            {
                var br = 0.6 + 0.5 * Math.Sin(e * 1.6);
                c.Fill(PathData.Ellipse(0, my + 0.8, 1.1 + br * 0.3, 0.8 + br * 0.5), Cyan.WithAlpha(0.8));
                break;
            }
            case CompanionState.Wake:
            {
                var yawn = e < 1.4 ? Math.Sin(Math.PI * Kit.Clamp(e / 1.4)) : 0;
                c.Fill(PathData.Ellipse(0, my + 0.8, 1.8 + yawn * 0.8, 0.9 + yawn * 2.6), Cyan);
                break;
            }
            default:
                c.Stroke(new PathData().Move(-2.8, my).Quad(0, my + 3, 2.8, my), Cyan, 1.3);
                break;
        }
    }
}
