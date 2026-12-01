using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Dumpcito.Core.Work;

namespace Dumpcito.Linux;

/// Shared look: black, white and grey; amber only for "needs you".
public static class Ui
{
    static IBrush Hex(string h) => new SolidColorBrush(Color.Parse(h));
    public static readonly IBrush Bg = Hex("#18181B");
    public static readonly IBrush Card = Hex("#27272A");
    public static readonly IBrush Dim = Hex("#A1A1AA");
    public static readonly IBrush Amber = Hex("#FFB84D");
    public static readonly IBrush Grey = Hex("#71717A");
    public static readonly IBrush Green = Hex("#4ADE80");
    public static readonly IBrush White = Brushes.White;
    public static readonly IBrush Line = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));

    public static TextBlock Text(string text, double size = 12, bool bold = false, IBrush? color = null, double maxWidth = double.PositiveInfinity) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        Foreground = color ?? White, TextWrapping = TextWrapping.Wrap, MaxWidth = maxWidth,
    };

    public static Button Button(string text, Action onClick, bool primary = false, double minWidth = 0)
    {
        var b = new Button { Content = text, MinWidth = minWidth, Margin = new Thickness(0, 0, 8, 0), HorizontalContentAlignment = HorizontalAlignment.Center };
        b.Classes.Add(primary ? "primary" : "quiet");
        b.Click += (_, e) => { e.Handled = true; onClick(); };
        return b;
    }

    public static Border CardBox(Control child, double radius = 12, Thickness? pad = null) => new()
    {
        Background = Card, CornerRadius = new CornerRadius(radius), Padding = pad ?? new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 8), Child = child,
    };

    public static Avalonia.Controls.Shapes.Ellipse Dot(bool amber) => new()
    {
        Width = 9, Height = 9, Margin = new Thickness(0, 5, 10, 0), VerticalAlignment = VerticalAlignment.Top, Fill = amber ? Amber : Grey,
    };

    public static readonly Cursor Hand = new(StandardCursorType.Hand);

    /// Only https links are ever opened.
    public static void OpenUrl(string? url)
    {
        if (!MeetingPlanner.IsHttps(url)) return;
        try
        {
            var psi = new ProcessStartInfo("xdg-open") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            psi.ArgumentList.Add(url!);
            Process.Start(psi)?.Dispose();
        }
        catch { }
    }

    public static string Ago(string? iso)
    {
        if (!DateTimeOffset.TryParse(iso, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t)) return "";
        var d = DateTimeOffset.Now - t;
        if (d.TotalMinutes < 1) return "now";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes}m";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours}h";
        return $"{(int)d.TotalDays}d";
    }

    public static string Clock(DateTimeOffset t) => t.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    public static string SourceName(string s) => s switch
    {
        "slack" => "Slack", "email" => "Email", "calendar" => "Calendar", "salesforce" => "Salesforce", "confluence" => "Confluence", "jira" => "Jira", _ => "Other",
    };

    public static async void Copy(Visual from, string text)
    {
        try { if (TopLevel.GetTopLevel(from)?.Clipboard is { } c) await c.SetTextAsync(text); } catch { }
    }

    /// Top-right of the primary work area (where the GNOME top bar and tray live), in device pixels.
    public static PixelPoint TopRight(Window w, double width)
    {
        var s = w.Screens.Primary ?? w.Screens.All[0];
        var wa = s.WorkingArea;
        return new PixelPoint(wa.Right - (int)((width + 8) * s.Scaling), wa.Y + (int)(8 * s.Scaling));
    }

    public static double WorkAreaHeight(Window w)
    {
        var s = w.Screens.Primary ?? w.Screens.All[0];
        return s.WorkingArea.Height / s.Scaling;
    }
}
