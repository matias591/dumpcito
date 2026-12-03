using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;
using Dumpcito.Core.Buddy;

namespace Dumpcito.Linux;

/// Draws a skin onto an Avalonia DrawingContext. Create one per frame, draw, then Dispose (unwinds any unbalanced Save).
/// UI thread only.
public sealed class AvaloniaCanvas : ICanvas, IDisposable
{
    readonly DrawingContext ctx;
    // Every transform/clip push goes here; Save records the depth and Restore pops back to it.
    readonly List<DrawingContext.PushedState> pushed = new();
    readonly Stack<(int Depth, double Opacity)> saves = new();
    double opacity = 1;

    public AvaloniaCanvas(DrawingContext ctx) => this.ctx = ctx;

    public double Opacity
    {
        get => opacity;
        set => opacity = Math.Clamp(value, 0, 1);
    }

    public void Save() => saves.Push((pushed.Count, opacity));

    public void Restore()
    {
        if (saves.Count == 0) return; // unbalanced Restore: ignore
        var (depth, op) = saves.Pop();
        PopTo(depth);
        opacity = op;
    }

    void PopTo(int depth)
    {
        for (var i = pushed.Count - 1; i >= depth; i--)
        {
            pushed[i].Dispose();
            pushed.RemoveAt(i);
        }
    }

    // PushTransform applies the matrix in the current local space, so successive pushes compose exactly like successive Translate/Rotate/Scale calls.
    public void Translate(double dx, double dy) => pushed.Add(ctx.PushTransform(Matrix.CreateTranslation(dx, dy)));
    public void Rotate(double radians) => pushed.Add(ctx.PushTransform(Matrix.CreateRotation(radians)));
    public void Scale(double sx, double sy) => pushed.Add(ctx.PushTransform(Matrix.CreateScale(sx, sy)));
    public void Clip(PathData path) => pushed.Add(ctx.PushGeometryClip(ToGeometry(path, true)));

    public void Fill(PathData path, Paint paint)
    {
        var brush = ToBrush(paint);
        if (brush == null) return;
        ctx.DrawGeometry(brush, null, ToGeometry(path, true));
    }

    public void Stroke(PathData path, Paint paint, double width, bool roundCaps = true)
    {
        var brush = ToBrush(paint);
        if (brush == null || width <= 0) return;
        var pen = new Pen(brush, width, null, roundCaps ? PenLineCap.Round : PenLineCap.Flat, PenLineJoin.Round);
        ctx.DrawGeometry(null, pen, ToGeometry(path, false));
    }

    public void Dispose()
    {
        PopTo(0);
        saves.Clear();
    }

    static Point P(Pt p) => new(p.X, p.Y);

    static StreamGeometry ToGeometry(PathData path, bool filled)
    {
        var g = new StreamGeometry();
        using (var s = g.Open())
        {
            var open = false;
            foreach (var seg in path.Segs)
            {
                switch (seg.Kind)
                {
                    case SegKind.Move:
                        if (open) s.EndFigure(false);
                        s.BeginFigure(P(seg.A), filled);
                        open = true;
                        break;
                    case SegKind.Line:
                        if (!open) { s.BeginFigure(P(seg.A), filled); open = true; } else s.LineTo(P(seg.A));
                        break;
                    case SegKind.Quad:
                        if (open) s.QuadraticBezierTo(P(seg.A), P(seg.B));
                        break;
                    case SegKind.Cubic:
                        if (open) s.CubicBezierTo(P(seg.A), P(seg.B), P(seg.C));
                        break;
                    case SegKind.Close:
                        if (open) { s.EndFigure(true); open = false; }
                        break;
                }
            }
            if (open) s.EndFigure(false);
        }
        return g;
    }

    Color Col(Rgba c)
    {
        static byte B(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        return Color.FromArgb(B(c.A * opacity), B(c.R), B(c.G), B(c.B));
    }

    IBrush? ToBrush(Paint paint)
    {
        if (opacity <= 0) return null;
        switch (paint)
        {
            case SolidPaint sp:
                return new SolidColorBrush(Col(sp.Color));
            case LinearPaint lp:
            {
                var b = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(P(lp.From), RelativeUnit.Absolute),
                    EndPoint = new RelativePoint(P(lp.To), RelativeUnit.Absolute),
                };
                foreach (var st in lp.Stops) b.GradientStops.Add(new GradientStop(Col(st.Color), Math.Clamp(st.At, 0, 1)));
                return b;
            }
            case RadialPaint rp:
            {
                var end = Math.Max(rp.EndRadius, 0.0001);
                var b = new RadialGradientBrush
                {
                    Center = new RelativePoint(P(rp.Center), RelativeUnit.Absolute),
                    GradientOrigin = new RelativePoint(P(rp.Center), RelativeUnit.Absolute),
                    RadiusX = new RelativeScalar(end, RelativeUnit.Absolute),
                    RadiusY = new RelativeScalar(end, RelativeUnit.Absolute),
                };
                // The brush always starts at radius 0: remap so everything below StartRadius holds the first colour.
                var k = Math.Clamp(rp.StartRadius / end, 0, 0.999);
                if (rp.Stops.Length > 0 && k > 0) b.GradientStops.Add(new GradientStop(Col(rp.Stops[0].Color), 0));
                foreach (var st in rp.Stops) b.GradientStops.Add(new GradientStop(Col(st.Color), k + Math.Clamp(st.At, 0, 1) * (1 - k)));
                return b;
            }
            default:
                return null;
        }
    }
}
