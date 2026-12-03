namespace Dumpcito.Core.Buddy;

/// Critically-tuned spring: response (seconds) and damping ratio, stepped at 240 Hz so stiff springs stay stable.
public struct Spring
{
    public double X, V, T, K, C;
    public Spring(double x, double response, double damping)
    {
        X = x; T = x; V = 0;
        K = Math.Pow(2 * Math.PI / response, 2); C = 4 * Math.PI * damping / response;
    }
    public void Set(double response, double damping) { K = Math.Pow(2 * Math.PI / response, 2); C = 4 * Math.PI * damping / response; }
    public void To(double target) => T = target;
    public void Kick(double dv) => V += dv;
    public void Step(double dt)
    {
        var n = Math.Max(1, (int)Math.Ceiling(dt * 240)); var h = dt / n;
        for (var i = 0; i < n; i++) { V += (K * (T - X) - C * V) * h; X += V * h; }
    }
}

public static class Kit
{
    public static double Hash(double n) { var v = Math.Sin(n * 127.1 + 311.7) * 43758.5453; return v - Math.Floor(v); }
    public static double Clamp(double x, double a = 0, double b = 1) => Math.Min(b, Math.Max(a, x));
    public static double EaseOut(double t) => 1 - Math.Pow(1 - Clamp(t), 3);
    public static double Noise1(double x)
    {
        var i = Math.Floor(x); var f = x - i; var u = f * f * (3 - 2 * f);
        return (Hash(i) + (Hash(i + 1) - Hash(i)) * u) * 2 - 1;
    }
    public static double Noise2(double x, double y)
    {
        double ix = Math.Floor(x), iy = Math.Floor(y), fx = x - ix, fy = y - iy;
        double ux = fx * fx * (3 - 2 * fx), uy = fy * fy * (3 - 2 * fy);
        double H(double a, double b) => Hash(a * 57 + b * 113.3);
        double Mix(double a, double b, double t) => a + (b - a) * t;
        return Mix(Mix(H(ix, iy), H(ix + 1, iy), ux), Mix(H(ix, iy + 1), H(ix + 1, iy + 1), ux), uy) * 2 - 1;
    }
    public static Rgba Color(uint hex, double a = 1) => Rgba.Hex(hex, a);

    public static PathData Star(double x, double y, double r)
    {
        var p = new PathData();
        for (var i = 0; i < 8; i++)
        {
            var a = i * Math.PI / 4 - Math.PI / 2; var rr = i % 2 == 0 ? r : r * 0.3;
            var px = x + Math.Cos(a) * rr; var py = y + Math.Sin(a) * rr;
            if (i == 0) p.Move(px, py); else p.Line(px, py);
        }
        return p.Close();
    }

    public static Pt Cubic(Pt a, Pt b, Pt c, Pt d, double t)
    {
        var u = 1 - t; double w0 = u * u * u, w1 = 3 * u * u * t, w2 = 3 * u * t * t, w3 = t * t * t;
        return new Pt(w0 * a.X + w1 * b.X + w2 * c.X + w3 * d.X, w0 * a.Y + w1 * b.Y + w2 * c.Y + w3 * d.Y);
    }

    /// Sparkles that pop around the body for 1.6 s after a state starts.
    public static void Sparkles(ICanvas c, double e, Rgba color, double spread = 1)
    {
        if (e >= 1.6) return;
        (double X, double Y, double D)[] spots = { (-26, -36, 0), (27, -30, 0.15), (-30, -14, 0.3), (30, -10, 0.1), (0, -52, 0.25) };
        foreach (var (x, y, d) in spots)
        {
            var p = (e - d) / 1.2;
            if (p <= 0 || p >= 1) continue;
            var r = 4.2 * Math.Sin(Math.PI * p);
            c.Fill(Star(x * spread, y - p * 6, r), color.WithAlpha(color.A * (1 - p * 0.3)));
        }
    }

    /// Floating "z z" while asleep.
    public static void Zzz(ICanvas c, double e, double x, double y, Rgba color)
    {
        for (var j = 0; j < 2; j++)
        {
            var ph = ((e + j * 1.6) % 3.2) / 3.2;
            double s = 2.6 + j * 1.4, px = x + ph * 7 + j * 5, py = y - ph * 14 - j * 6;
            var z = new PathData().Move(px, py).Line(px + s, py).Line(px, py + s).Line(px + s, py + s);
            c.Stroke(z, color.WithAlpha(color.A * Math.Sin(Math.PI * ph)), 1.1, true);
        }
    }

    /// Red exclamation mark that blinks above the head.
    public static void Bang(ICanvas c, double x, double y, bool on)
    {
        if (!on) return;
        var red = Color(0xFF4D4D);
        c.Fill(PathData.RoundRect(x - 1.6, y - 10, 3.2, 7.5, 1.6), red);
        c.Fill(PathData.Circle(x, y, 1.8), red);
    }
}
