using System.Globalization;
using System.Text;

namespace Dumpcito.Core.Buddy;

/// A colour with alpha, 0..1 per channel. Skins build these from hex values.
public readonly record struct Rgba(double R, double G, double B, double A = 1)
{
    public static Rgba Hex(uint hex, double a = 1) => new(((hex >> 16) & 255) / 255.0, ((hex >> 8) & 255) / 255.0, (hex & 255) / 255.0, a);
    public static Rgba Gray(double v, double a = 1) => new(v, v, v, a);
    public static Rgba White(double a = 1) => new(1, 1, 1, a);
    public static Rgba Black(double a = 1) => new(0, 0, 0, a);
    public Rgba WithAlpha(double a) => this with { A = a };
    public Rgba Mix(Rgba o, double t) => new(R + (o.R - R) * t, G + (o.G - G) * t, B + (o.B - B) * t, A + (o.A - A) * t);
    public string Css() => string.Create(CultureInfo.InvariantCulture, $"rgba({Math.Round(R * 255)},{Math.Round(G * 255)},{Math.Round(B * 255)},{A:0.###})");
}

public readonly record struct Pt(double X, double Y);
public readonly record struct GradStop(double At, Rgba Color);

/// How to colour a fill or stroke: solid, linear or radial gradient (points in the current canvas coordinates).
public abstract record Paint
{
    public static Paint Solid(Rgba c) => new SolidPaint(c);
    public static Paint Linear(Pt from, Pt to, params GradStop[] stops) => new LinearPaint(from, to, stops);
    public static Paint Linear(Pt from, Pt to, Rgba a, Rgba b) => new LinearPaint(from, to, new[] { new GradStop(0, a), new GradStop(1, b) });
    public static Paint Radial(Pt center, double startRadius, double endRadius, params GradStop[] stops) => new RadialPaint(center, startRadius, endRadius, stops);
    public static Paint Radial(Pt center, double startRadius, double endRadius, Rgba a, Rgba b) => new RadialPaint(center, startRadius, endRadius, new[] { new GradStop(0, a), new GradStop(1, b) });
    public static implicit operator Paint(Rgba c) => new SolidPaint(c);
}
public sealed record SolidPaint(Rgba Color) : Paint;
public sealed record LinearPaint(Pt From, Pt To, GradStop[] Stops) : Paint;
public sealed record RadialPaint(Pt Center, double StartRadius, double EndRadius, GradStop[] Stops) : Paint;

public enum SegKind { Move, Line, Quad, Cubic, Close }
public readonly record struct Seg(SegKind Kind, Pt A, Pt B, Pt C);

/// A vector path. Built with the fluent methods; the UI adapters turn it into a WPF or Avalonia geometry.
public sealed class PathData
{
    public List<Seg> Segs { get; } = new();

    public PathData Move(double x, double y) { Segs.Add(new(SegKind.Move, new(x, y), default, default)); return this; }
    public PathData Line(double x, double y) { Segs.Add(new(SegKind.Line, new(x, y), default, default)); return this; }
    /// Quadratic curve to (x, y) with control point (cx, cy).
    public PathData Quad(double cx, double cy, double x, double y) { Segs.Add(new(SegKind.Quad, new(cx, cy), new(x, y), default)); return this; }
    /// Cubic curve to (x, y) with control points (c1x, c1y) and (c2x, c2y).
    public PathData Cubic(double c1x, double c1y, double c2x, double c2y, double x, double y) { Segs.Add(new(SegKind.Cubic, new(c1x, c1y), new(c2x, c2y), new(x, y))); return this; }
    public PathData Close() { Segs.Add(new(SegKind.Close, default, default, default)); return this; }

    const double K = 0.5522847498307936;

    /// Ellipse centred on (x, y), rotated by `rot` radians (clockwise on screen), as four cubic curves.
    public static PathData Ellipse(double x, double y, double rx, double ry, double rot = 0)
    {
        var p = new PathData();
        var (s, c) = Math.SinCos(rot);
        Pt T(double px, double py) => new(x + px * c - py * s, y + px * s + py * c);
        var a = T(rx, 0); p.Segs.Add(new(SegKind.Move, a, default, default));
        void Cu(double ax, double ay, double bx, double by, double ex, double ey) =>
            p.Segs.Add(new(SegKind.Cubic, T(ax, ay), T(bx, by), T(ex, ey)));
        Cu(rx, ry * K, rx * K, ry, 0, ry);
        Cu(-rx * K, ry, -rx, ry * K, -rx, 0);
        Cu(-rx, -ry * K, -rx * K, -ry, 0, -ry);
        Cu(rx * K, -ry, rx, -ry * K, rx, 0);
        p.Segs.Add(new(SegKind.Close, default, default, default));
        return p;
    }

    public static PathData Circle(double x, double y, double r) => Ellipse(x, y, r, r);

    public static PathData Rect(double x, double y, double w, double h) =>
        new PathData().Move(x, y).Line(x + w, y).Line(x + w, y + h).Line(x, y + h).Close();

    public static PathData RoundRect(double x, double y, double w, double h, double r)
    {
        r = Math.Min(r, Math.Min(w, h) / 2);
        var p = new PathData();
        p.Move(x + r, y).Line(x + w - r, y).Cubic(x + w - r + r * K, y, x + w, y + r - r * K, x + w, y + r);
        p.Line(x + w, y + h - r).Cubic(x + w, y + h - r + r * K, x + w - r + r * K, y + h, x + w - r, y + h);
        p.Line(x + r, y + h).Cubic(x + r - r * K, y + h, x, y + h - r + r * K, x, y + h - r);
        p.Line(x, y + r).Cubic(x, y + r - r * K, x + r - r * K, y, x + r, y);
        return p.Close();
    }

    /// SVG path data (used by the test renderer).
    public string ToSvg()
    {
        var sb = new StringBuilder();
        string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        foreach (var g in Segs)
            switch (g.Kind)
            {
                case SegKind.Move: sb.Append($"M{N(g.A.X)} {N(g.A.Y)} "); break;
                case SegKind.Line: sb.Append($"L{N(g.A.X)} {N(g.A.Y)} "); break;
                case SegKind.Quad: sb.Append($"Q{N(g.A.X)} {N(g.A.Y)} {N(g.B.X)} {N(g.B.Y)} "); break;
                case SegKind.Cubic: sb.Append($"C{N(g.A.X)} {N(g.A.Y)} {N(g.B.X)} {N(g.B.Y)} {N(g.C.X)} {N(g.C.Y)} "); break;
                case SegKind.Close: sb.Append("Z "); break;
            }
        return sb.ToString().TrimEnd();
    }
}

/// What a skin draws on. Coordinates are design points: one canvas unit is characterSize / 58 device pixels,
/// the origin starts at the centre of the square canvas, y grows downward. Save/Restore cover the transform, clip and opacity.
public interface ICanvas
{
    void Save();
    void Restore();
    void Translate(double dx, double dy);
    /// Radians, clockwise on screen.
    void Rotate(double radians);
    void Scale(double sx, double sy);
    /// Intersect the clip with this path (until Restore).
    void Clip(PathData path);
    /// Multiplies the alpha of everything drawn after this (until Restore). 1 = no change.
    double Opacity { get; set; }
    void Fill(PathData path, Paint paint);
    void Stroke(PathData path, Paint paint, double width, bool roundCaps = true);
}

/// Handy drawing shortcuts on any canvas.
public static class CanvasExt
{
    public static void Fill(this ICanvas c, PathData p, Rgba color) => c.Fill(p, new SolidPaint(color));
    public static void Stroke(this ICanvas c, PathData p, Rgba color, double width, bool roundCaps = true) => c.Stroke(p, new SolidPaint(color), width, roundCaps);

    /// Cheap soft shadow: a few translucent grown copies. `path` is filled with the shadow colour offset by (dx, dy).
    public static void SoftShadow(this ICanvas c, PathData path, Rgba color, double dx, double dy, double blur)
    {
        c.Save(); c.Translate(dx, dy);
        for (var i = 3; i >= 1; i--)
        {
            c.Stroke(path, color.WithAlpha(color.A * 0.18), blur * i / 3.0 * 2, true);
        }
        c.Fill(path, color.WithAlpha(color.A * 0.55));
        c.Restore();
    }
}
