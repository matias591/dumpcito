using System.Globalization;
using System.Text;
using Dumpcito.Core.Buddy;

namespace Dumpcito.Core.Tests;

/// Records ICanvas drawing as SVG so the skins can be checked as pictures on any machine, and so tests can count what was drawn.
public sealed class SvgCanvas : ICanvas
{
    readonly StringBuilder defs = new(), body = new();
    readonly Stack<State> stack = new();
    State cur = new();
    static int instances;
    readonly string prefix = "s" + Interlocked.Increment(ref instances) + "_";
    int ids;
    public int Draws { get; private set; }

    sealed class State
    {
        public double A = 1, B, C, D = 1, E, F; // affine matrix
        public double Opacity = 1;
        public List<string> Clips = new();
        public State Clone() => new() { A = A, B = B, C = C, D = D, E = E, F = F, Opacity = Opacity, Clips = new(Clips) };
        public string Matrix() => $"matrix({N(A)} {N(B)} {N(C)} {N(D)} {N(E)} {N(F)})";
    }

    static string N(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) throw new InvalidOperationException("non-finite number in drawing");
        return v.ToString("0.####", CultureInfo.InvariantCulture);
    }

    public double Opacity { get => cur.Opacity; set => cur.Opacity = value; }
    public void Save() => stack.Push(cur.Clone());
    public void Restore() { if (stack.Count > 0) cur = stack.Pop(); }

    void Mul(double a, double b, double c, double d, double e, double f)
    {
        // cur = cur * [a b c d e f]
        double na = cur.A * a + cur.C * b, nb = cur.B * a + cur.D * b, nc = cur.A * c + cur.C * d, nd = cur.B * c + cur.D * d;
        double ne = cur.A * e + cur.C * f + cur.E, nf = cur.B * e + cur.D * f + cur.F;
        cur.A = na; cur.B = nb; cur.C = nc; cur.D = nd; cur.E = ne; cur.F = nf;
    }
    public void Translate(double dx, double dy) => Mul(1, 0, 0, 1, dx, dy);
    public void Rotate(double r) { var (s, c) = Math.SinCos(r); Mul(c, s, -s, c, 0, 0); }
    public void Scale(double sx, double sy) => Mul(sx, 0, 0, sy, 0, 0);

    public void Clip(PathData path)
    {
        var id = prefix + "c" + ids++;
        defs.Append($"<clipPath id=\"{id}\"><path d=\"{path.ToSvg()}\" transform=\"{cur.Matrix()}\"/></clipPath>");
        cur.Clips.Add(id);
    }

    string PaintAttr(Paint p, string attr, double alphaMul, out string extra)
    {
        extra = "";
        switch (p)
        {
            case SolidPaint s:
                extra = $" {attr}-opacity=\"{N(s.Color.A * alphaMul)}\"";
                return $"{attr}=\"rgb({N(Math.Round(s.Color.R * 255))},{N(Math.Round(s.Color.G * 255))},{N(Math.Round(s.Color.B * 255))})\"";
            case LinearPaint l:
            {
                var id = prefix + "g" + ids++;
                defs.Append($"<linearGradient id=\"{id}\" gradientUnits=\"userSpaceOnUse\" x1=\"{N(l.From.X)}\" y1=\"{N(l.From.Y)}\" x2=\"{N(l.To.X)}\" y2=\"{N(l.To.Y)}\">{Stops(l.Stops, alphaMul)}</linearGradient>");
                return $"{attr}=\"url(#{id})\"";
            }
            case RadialPaint r:
            {
                var id = prefix + "g" + ids++;
                var f = r.EndRadius <= 0 ? 0 : r.StartRadius / r.EndRadius;
                defs.Append($"<radialGradient id=\"{id}\" gradientUnits=\"userSpaceOnUse\" cx=\"{N(r.Center.X)}\" cy=\"{N(r.Center.Y)}\" r=\"{N(r.EndRadius)}\">{Stops(r.Stops.Select(s => new GradStop(f + (1 - f) * s.At, s.Color)).Prepend(new GradStop(0, r.Stops[0].Color)).ToArray(), alphaMul)}</radialGradient>");
                return $"{attr}=\"url(#{id})\"";
            }
        }
        throw new NotSupportedException();
    }

    static string Stops(GradStop[] stops, double alphaMul) =>
        string.Concat(stops.Select(s => $"<stop offset=\"{N(s.At)}\" stop-color=\"rgb({N(Math.Round(s.Color.R * 255))},{N(Math.Round(s.Color.G * 255))},{N(Math.Round(s.Color.B * 255))})\" stop-opacity=\"{N(s.Color.A * alphaMul)}\"/>"));

    void Emit(string element)
    {
        var sb = new StringBuilder();
        foreach (var c in cur.Clips) sb.Append($"<g clip-path=\"url(#{c})\">");
        sb.Append($"<g transform=\"{cur.Matrix()}\">").Append(element).Append("</g>");
        foreach (var _ in cur.Clips) sb.Append("</g>");
        body.Append(sb);
        Draws++;
    }

    public void Fill(PathData path, Paint paint)
    {
        var fill = PaintAttr(paint, "fill", cur.Opacity, out var extra);
        Emit($"<path d=\"{path.ToSvg()}\" {fill}{extra}/>");
    }

    public void Stroke(PathData path, Paint paint, double width, bool roundCaps = true)
    {
        var stroke = PaintAttr(paint, "stroke", cur.Opacity, out var extra);
        Emit($"<path d=\"{path.ToSvg()}\" fill=\"none\" {stroke}{extra} stroke-width=\"{N(width)}\" stroke-linecap=\"{(roundCaps ? "round" : "butt")}\" stroke-linejoin=\"round\"/>");
    }

    /// The recorded drawing as an SVG fragment (defs + body) to place inside an <svg>.
    public string Fragment() => $"<defs>{defs}</defs>{body}";
}
