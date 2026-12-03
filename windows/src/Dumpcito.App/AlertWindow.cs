using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Dumpcito.Core;

namespace Dumpcito.App;

public sealed record CardButton(string Label, Action OnClick);

/// What a card shows. High urgency = amber dot and 20 s on screen; otherwise 8 s.
public sealed record CardSpec(string Headline, string Detail, bool High, bool Neutral = false, Action? OnBody = null, IReadOnlyList<CardButton>? Buttons = null)
{
    public static CardSpec FromEvent(DetectedEvent e)
    {
        var tool = Enum.TryParse<AgentTool>(e.Record.Tool, true, out var t) ? t.DisplayName() : e.Record.Tool;
        var needs = e.Kind == DetectedKind.NeedsAttention;
        var detail = !string.IsNullOrWhiteSpace(e.Record.Title) ? e.Record.Title
            : !string.IsNullOrWhiteSpace(e.Record.Cwd) ? System.IO.Path.GetFileName(e.Record.Cwd.TrimEnd('/', '\\')) : "";
        return new CardSpec(needs ? $"{tool} needs you" : $"{tool} finished", detail, needs, Neutral: !needs);
    }
}

/// A small dark card in the bottom-right corner. Never steals focus; stacks upward; click the body to act, x to dismiss.
public sealed class AlertWindow : Window
{
    static readonly List<AlertWindow> Open = new();
    readonly DispatcherTimer timer = new();
    readonly CardSpec spec;

    public AlertWindow(DetectedEvent e) : this(CardSpec.FromEvent(e)) { }

    public AlertWindow(CardSpec spec)
    {
        this.spec = spec;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; Topmost = true; ShowActivated = false; ResizeMode = ResizeMode.NoResize; Focusable = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        timer.Interval = TimeSpan.FromSeconds(spec.High ? 20 : 8);

        var close = new TextBlock { Text = "✕", Foreground = Ui.Grey, FontSize = 11, Cursor = System.Windows.Input.Cursors.Hand, Margin = new Thickness(12, 2, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        close.MouseLeftButtonUp += (_, ev) => { ev.Handled = true; Close(); };

        var text = new StackPanel { MaxWidth = 300 };
        text.Children.Add(Ui.Text(spec.Headline, 15, true));
        if (spec.Detail.Length > 0)
        {
            var d = Ui.Text(spec.Detail, 12, false, Ui.Dim, 300);
            d.TextTrimming = TextTrimming.CharacterEllipsis; d.TextWrapping = TextWrapping.Wrap; d.MaxHeight = 52; d.Margin = new Thickness(0, 2, 0, 0);
            text.Children.Add(d);
        }
        if (spec.Buttons is { Count: > 0 })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            foreach (var b in spec.Buttons)
                row.Children.Add(Ui.Button(b.Label, () => { try { b.OnClick(); } catch { } Close(); }, primary: row.Children.Count == 0));
            text.Children.Add(row);
        }

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var dot = Ui.Dot(spec.High);
        dot.Fill = spec.High ? Ui.Amber : spec.Neutral ? Ui.Green : Ui.Grey;
        dot.Margin = new Thickness(0, 5, 12, 0);
        grid.Children.Add(dot);
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        Grid.SetColumn(close, 2); grid.Children.Add(close);

        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x18, 0x18, 0x1B)),
            BorderBrush = Ui.Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 14, 16, 14), Margin = new Thickness(12),
            Child = grid, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.35 },
            Cursor = spec.OnBody != null ? System.Windows.Input.Cursors.Hand : null,
        };

        MouseLeftButtonUp += (_, _) => { if (spec.OnBody != null) { try { spec.OnBody(); } catch { } } Close(); };
        MouseEnter += (_, _) => timer.Stop();
        MouseLeave += (_, _) => { timer.Stop(); timer.Start(); };
        SourceInitialized += (_, _) => NoActivate();
        Loaded += (_, _) => { Open.Add(this); Reflow(); timer.Start(); };
        timer.Tick += (_, _) => { timer.Stop(); Close(); };
        Closed += (_, _) => { timer.Stop(); Open.Remove(this); Reflow(); };
    }

    /// Stack cards upward from the bottom-right corner, oldest at the bottom.
    static void Reflow()
    {
        var area = SystemParameters.WorkArea;
        var bottom = area.Bottom - 8 - Ui.CharacterReserve;
        foreach (var w in Open.ToList())
        {
            w.Left = area.Right - w.ActualWidth - 8;
            w.Top = bottom - w.ActualHeight;
            bottom = w.Top - 2;
        }
    }

    const int GWL_EXSTYLE = -20, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80;
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    void NoActivate()
    {
        try
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        }
        catch { }
    }
}
