using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Dumpcito.Core.Work;

namespace Dumpcito.Linux;

public sealed record CardButton(string Id, string Label, Action OnClick);

/// What an alert shows. High urgency = critical notification (amber dot, 20 s on the popup); otherwise 8 s.
public sealed record CardSpec(string Headline, string Detail, bool High, IReadOnlyList<CardButton> Buttons, Action? OnBody = null);

/// Desktop notifications through `notify-send`; a small popup window when it is missing.
public static class Notifier
{
    static bool? available;

    public static bool NotifySendAvailable => available ??= (Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(':', StringSplitOptions.RemoveEmptyEntries).Any(d => File.Exists(Path.Combine(d, "notify-send")));

    /// Call on the UI thread.
    public static void Show(CardSpec spec)
    {
        if (NotifySendAvailable && TryNotifySend(spec)) return;
        new AlertPopup(spec).Show();
    }

    static bool TryNotifySend(CardSpec spec)
    {
        try
        {
            var buttons = spec.Buttons.ToList();
            if (buttons.Count == 0 && spec.OnBody != null) buttons.Add(new CardButton("open", "Open", spec.OnBody));
            var psi = new ProcessStartInfo("notify-send") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in LinuxNotify.Args(spec.Headline, spec.Detail, spec.High, buttons.Select(b => (b.Id, b.Label)).ToList())) psi.ArgumentList.Add(a);
            var p = Process.Start(psi);
            if (p == null) return false;
            // --wait keeps it alive until the user acts or dismisses; read the chosen action in the background.
            _ = System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var chosen = p.StandardOutput.ReadToEnd().Trim();
                    p.WaitForExit();
                    var hit = buttons.FirstOrDefault(b => b.Id == chosen);
                    if (hit != null) Dispatcher.UIThread.Post(hit.OnClick);
                }
                catch { }
                finally { p.Dispose(); }
            });
            return true;
        }
        catch { return false; }
    }
}

/// Fallback card: bottom-right, never steals focus, stacks upward, click the body to act, x to dismiss.
public sealed class AlertPopup : Window
{
    static readonly List<AlertPopup> OpenCards = new();
    readonly DispatcherTimer timer = new();
    const double CardWidth = 340;

    public AlertPopup(CardSpec spec)
    {
        SystemDecorations = SystemDecorations.None; ShowInTaskbar = false; Topmost = true; CanResize = false; ShowActivated = false;
        Width = CardWidth; SizeToContent = SizeToContent.Height; Background = Ui.Bg;

        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(Ui.Text(spec.Headline, 13, true, maxWidth: 250));
        if (!string.IsNullOrWhiteSpace(spec.Detail)) text.Children.Add(Ui.Text(spec.Detail, 12, false, Ui.Dim, 250));
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Dot(spec.High)); row.Children.Add(text);

        var close = Ui.Text("✕", 12, false, Ui.Grey);
        close.Cursor = Ui.Hand; close.HorizontalAlignment = HorizontalAlignment.Right; close.VerticalAlignment = VerticalAlignment.Top;
        close.PointerReleased += (_, e) => { e.Handled = true; Close(); };

        var col = new StackPanel { Spacing = 8 };
        var top = new Grid();
        top.Children.Add(row); top.Children.Add(close);
        col.Children.Add(top);
        if (spec.Buttons.Count > 0)
        {
            var btns = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var b in spec.Buttons) btns.Children.Add(Ui.Button(b.Label, () => { Close(); b.OnClick(); }, primary: true));
            col.Children.Add(btns);
        }
        var box = new Border { Background = Ui.Card, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10), Margin = new Thickness(8), Child = col };
        if (spec.OnBody != null) { box.Cursor = Ui.Hand; box.PointerReleased += (_, _) => { Close(); spec.OnBody(); }; }
        Content = box;

        timer.Interval = TimeSpan.FromSeconds(spec.High ? 20 : 8);
        timer.Tick += (_, _) => Close();
        Opened += (_, _) => { OpenCards.Add(this); timer.Start(); Restack(); };
        SizeChanged += (_, _) => Restack();
        Closed += (_, _) => { timer.Stop(); OpenCards.Remove(this); Restack(); };
    }

    static void Restack()
    {
        double above = 0;
        foreach (var c in OpenCards.ToList())
        {
            var s = c.Screens.Primary ?? c.Screens.All[0];
            var wa = s.WorkingArea;
            var h = c.Bounds.Height > 0 ? c.Bounds.Height : 90;
            c.Position = new PixelPoint(wa.Right - (int)((CardWidth + 8) * s.Scaling), wa.Bottom - (int)((h + 8 + above) * s.Scaling));
            above += h + 4;
        }
    }
}
