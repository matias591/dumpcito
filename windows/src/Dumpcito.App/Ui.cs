using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Dumpcito.Core.Work;

namespace Dumpcito.App;

/// Shared look: black, white and grey; amber only for "needs you".
public static class Ui
{
    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");
    public static readonly Color BgColor = Color.FromRgb(0x18, 0x18, 0x1B);
    public static readonly SolidColorBrush Bg = Brush(0x18, 0x18, 0x1B);
    public static readonly SolidColorBrush Card = Brush(0x27, 0x27, 0x2A);
    public static readonly SolidColorBrush Dim = Brush(0xA1, 0xA1, 0xAA);
    public static readonly SolidColorBrush Amber = Brush(0xFF, 0xB8, 0x4D);
    public static readonly SolidColorBrush Grey = Brush(0x71, 0x71, 0x7A);
    public static readonly SolidColorBrush Green = Brush(0x4A, 0xDE, 0x80);
    public static readonly SolidColorBrush Line = new(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));

    static SolidColorBrush Brush(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }

    static Style? primary, quiet;
    public static Style PrimaryButton => primary ??= MakeButton("#FFFFFF", "#18181B");
    public static Style QuietButton => quiet ??= MakeButton("#3F3F46", "#FFFFFF");

    static Style MakeButton(string bg, string fg) => (Style)XamlReader.Parse(
        "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>" +
        $"<Setter Property='Background' Value='{bg}'/><Setter Property='Foreground' Value='{fg}'/><Setter Property='FontSize' Value='12'/>" +
        "<Setter Property='Cursor' Value='Hand'/><Setter Property='Padding' Value='12,5,12,5'/>" +
        "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>" +
        "<Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='8' Padding='{TemplateBinding Padding}'>" +
        "<ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>" +
        "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.85'/></Trigger>" +
        "<Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.4'/></Trigger></ControlTemplate.Triggers>" +
        "</ControlTemplate></Setter.Value></Setter></Style>");

    public static TextBlock Text(string text, double size = 12, bool bold = false, Brush? color = null, double maxWidth = double.PositiveInfinity) => new()
    {
        Text = text, FontSize = size, FontFamily = Font, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = color ?? Brushes.White, TextWrapping = TextWrapping.Wrap, MaxWidth = maxWidth,
    };

    public static Button Button(string text, Action onClick, bool primary = false, double minWidth = 0)
    {
        var b = new Button { Content = text, Style = primary ? PrimaryButton : QuietButton, FontFamily = Font, MinWidth = minWidth, Margin = new Thickness(0, 0, 8, 0) };
        b.Click += (_, e) => { e.Handled = true; onClick(); };
        return b;
    }

    public static Border CardBox(UIElement child, double radius = 12, Thickness? pad = null) => new()
    {
        Background = Card, CornerRadius = new CornerRadius(radius), Padding = pad ?? new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 8), Child = child,
    };

    public static System.Windows.Shapes.Ellipse Dot(bool amber) => new()
    {
        Width = 9, Height = 9, Margin = new Thickness(0, 5, 10, 0), VerticalAlignment = VerticalAlignment.Top, Fill = amber ? Amber : Grey,
    };

    /// Only https links are ever opened.
    public static void OpenUrl(string? url)
    {
        if (!MeetingPlanner.IsHttps(url)) return;
        try { Process.Start(new ProcessStartInfo(url!) { UseShellExecute = true }); } catch { }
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

    public static string Clock(DateTimeOffset t) => t.ToLocalTime().ToString("HH:mm");

    public static string SourceName(string s) => s switch
    {
        "slack" => "Slack", "email" => "Email", "calendar" => "Calendar", "salesforce" => "Salesforce", "confluence" => "Confluence", "jira" => "Jira", _ => "Other",
    };

    /// Space kept free at the bottom-right for the floating character while it is shown, so panels and alert cards sit above it.
    public static double CharacterReserve { get; set; }

    /// Bottom-right of the work area, above the taskbar (and above the floating character).
    public static void PlaceBottomRight(Window w, double extraBottom = 0)
    {
        var area = SystemParameters.WorkArea;
        w.Left = area.Right - w.ActualWidth - 8;
        w.Top = area.Bottom - w.ActualHeight - 8 - extraBottom - CharacterReserve;
    }
}
