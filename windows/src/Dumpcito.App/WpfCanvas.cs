using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Dumpcito.Core.Buddy;

namespace Dumpcito.App;

/// Draws the shared, UI-free skins onto a WPF DrawingContext. One instance per render pass; not thread safe.
public sealed class WpfCanvas : ICanvas
{
    readonly DrawingContext dc;
    // Each Save() remembers how many pushes the enclosing level made and its opacity.
    readonly Stack<(int Pushes, double Opacity)> levels = new();
    int pushes;

    public WpfCanvas(DrawingContext dc) { this.dc = dc; }

    public double Opacity { get; set; } = 1;

    public void Save() { levels.Push((pushes, Opacity)); pushes = 0; }

    public void Restore()
    {
        if (levels.Count == 0) return;
        PopN(pushes);
        (pushes, var o) = levels.Pop();
        Opacity = o;
    }

    /// Pops everything still pushed (used when a skin throws half way, so the context stays balanced).
    public void PopAll()
    {
        while (true)
        {
            PopN(pushes);
            pushes = 0;
            if (levels.Count == 0) break;
            pushes = levels.Pop().Pushes;
        }
    }

    void PopN(int n) { for (var i = 0; i < n; i++) dc.Pop(); }

    void PushT(Transform t) { t.Freeze(); dc.PushTransform(t); pushes++; }

    public void Translate(double dx, double dy) => PushT(new TranslateTransform(dx, dy));
    public void Rotate(double radians) => PushT(new RotateTransform(radians * 180.0 / Math.PI));
    public void Scale(double sx, double sy) => PushT(new ScaleTransform(sx, sy));

    public void Clip(PathData path)
    {
        var g = ToGeometry(path);
        if (g == null) return;
        dc.PushClip(g);
        pushes++;
    }

    public void Fill(PathData path, Paint paint)
    {
        var g = ToGeometry(path);
        var b = ToBrush(paint);
        if (g == null || b == null) return;
        dc.DrawGeometry(b, null, g);
    }

    public void Stroke(PathData path, Paint paint, double width, bool roundCaps = true)
    {
        if (width <= 0) return;
        var g = ToGeometry(path);
        var b = ToBrush(paint);
        if (g == null || b == null) return;
        var cap = roundCaps ? PenLineCap.Round : PenLineCap.Flat;
        var pen = new Pen(b, width) { StartLineCap = cap, EndLineCap = cap, DashCap = cap, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, g);
    }

    // ---- conversion ----

    static Point P(Pt p) => new(p.X, p.Y);

    static StreamGeometry? ToGeometry(PathData path)
    {
        if (path.Segs.Count == 0) return null;
        var geo = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var ctx = geo.Open())
        {
            var open = false;
            Point start = default, cur = default;
            // Figures are closed lazily: we only know at the next Move / Close / end whether to close, so we buffer the figure start.
            var segs = path.Segs;
            for (var i = 0; i < segs.Count; i++)
            {
                var s = segs[i];
                switch (s.Kind)
                {
                    case SegKind.Move:
                        start = cur = P(s.A);
                        // begin lazily on first drawing segment
                        open = false;
                        break;
                    case SegKind.Close:
                        // Closing a figure that never drew anything is a no-op.
                        if (open) { open = false; cur = start; }
                        break;
                    default:
                    {
                        if (!open)
                        {
                            var closed = WillClose(segs, i);
                            ctx.BeginFigure(cur, true, closed);
                            open = true;
                        }
                        switch (s.Kind)
                        {
                            case SegKind.Line: cur = P(s.A); ctx.LineTo(cur, true, false); break;
                            case SegKind.Quad: cur = P(s.B); ctx.QuadraticBezierTo(P(s.A), cur, true, false); break;
                            case SegKind.Cubic: cur = P(s.C); ctx.BezierTo(P(s.A), P(s.B), cur, true, false); break;
                        }
                        break;
                    }
                }
            }
        }
        geo.Freeze();
        return geo;
    }

    /// True when the figure that starts drawing at index i is ended by a Close (before the next Move).
    static bool WillClose(List<Seg> segs, int i)
    {
        for (var j = i; j < segs.Count; j++)
        {
            if (segs[j].Kind == SegKind.Close) return true;
            if (segs[j].Kind == SegKind.Move) return false;
        }
        return false;
    }

    static Color C(Rgba c, double opacity)
    {
        static byte B(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        return Color.FromArgb(B(c.A * opacity), B(c.R), B(c.G), B(c.B));
    }

    Brush? ToBrush(Paint paint)
    {
        Brush b;
        var op = Opacity;
        switch (paint)
        {
            case SolidPaint s:
                b = new SolidColorBrush(C(s.Color, op));
                break;
            case LinearPaint l:
            {
                if (l.Stops.Length == 0) return null;
                if (l.Stops.Length == 1) { b = new SolidColorBrush(C(l.Stops[0].Color, op)); break; }
                var lb = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = P(l.From), EndPoint = P(l.To) };
                foreach (var st in l.Stops.OrderBy(x => x.At)) lb.GradientStops.Add(new GradientStop(C(st.Color, op), Math.Clamp(st.At, 0, 1)));
                b = lb;
                break;
            }
            case RadialPaint r:
            {
                if (r.Stops.Length == 0) return null;
                if (r.Stops.Length == 1 || r.EndRadius <= 0) { b = new SolidColorBrush(C(r.Stops[^1].Color, op)); break; }
                var rb = new RadialGradientBrush
                {
                    MappingMode = BrushMappingMode.Absolute,
                    Center = P(r.Center), GradientOrigin = P(r.Center),
                    RadiusX = r.EndRadius, RadiusY = r.EndRadius,
                };
                var sorted = r.Stops.OrderBy(x => x.At).ToList();
                var f = Math.Clamp(r.StartRadius / r.EndRadius, 0, 0.999);
                if (f > 0)
                {
                    // Inside the start radius the first stop colour is flat; real stops are squeezed into f..1.
                    rb.GradientStops.Add(new GradientStop(C(sorted[0].Color, op), 0));
                    rb.GradientStops.Add(new GradientStop(C(sorted[0].Color, op), f));
                }
                foreach (var st in sorted) rb.GradientStops.Add(new GradientStop(C(st.Color, op), Math.Clamp(f + Math.Clamp(st.At, 0, 1) * (1 - f), 0, 1)));
                b = rb;
                break;
            }
            default: return null;
        }
        b.Freeze();
        return b;
    }
}
