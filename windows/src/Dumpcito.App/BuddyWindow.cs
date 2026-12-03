using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Dumpcito.Core.Buddy;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Dumpcito.App;

/// The floating character: a borderless, transparent, topmost window in the bottom-right corner that never takes focus.
public sealed class BuddyWindow : Window
{
    const double WindowSize = 112;   // DIP; the body is centred so glow and sparkles can spill
    const double BodySize = 56;      // characterSize
    const double DesignSize = 58;    // design units
    const double EdgeGap = 16;        // DIP from the work area corner
    const double DragThresholdPx = 4;

    /// Left click without a drag.
    public Action? Clicked { get; set; }
    /// Right click: the owner shows its context menu.
    public Action? ContextRequested { get; set; }

    readonly MoodTracker mood;
    readonly BuddyView view = new();
    readonly DispatcherTimer timer = new(DispatcherPriority.Render);
    ISkinEngine engine;
    bool disposed;

    // drag state (screen pixels)
    bool pressed, dragging;
    (int X, int Y) pressCursor, pressWindow;

    public BuddyWindow(MoodTracker mood, BuddySkin skin)
    {
        this.mood = mood;
        engine = SkinFactory.Make(skin);
        view.Engine = engine;

        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        Topmost = true; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
        Width = WindowSize; Height = WindowSize; SizeToContent = SizeToContent.Manual;
        Focusable = false; UseLayoutRounding = false; SnapsToDevicePixels = false;
        Title = "Dumpcito character";
        WindowStartupLocation = WindowStartupLocation.Manual;
        Content = view;

        view.MouseLeftButtonDown += OnDown;
        view.MouseMove += OnMove;
        view.MouseLeftButtonUp += OnUp;
        view.LostMouseCapture += (_, _) => { pressed = false; dragging = false; };
        view.MouseRightButtonUp += (_, e) => { e.Handled = true; ContextRequested?.Invoke(); };

        timer.Interval = TimeSpan.FromSeconds(1.0 / 30);
        timer.Tick += Tick;
        IsVisibleChanged += (_, _) => { if (IsVisible) timer.Start(); else timer.Stop(); };
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
    }

    public void SetSkin(BuddySkin skin)
    {
        var e = SkinFactory.Make(skin);
        engine = e;
        view.Engine = e;
        view.InvalidateVisual();
    }

    /// Show or hide without closing the window.
    public void SetShown(bool on)
    {
        if (disposed) return;
        if (on) { if (!IsVisible) { Show(); Place(); } }
        else if (IsVisible) Hide();
    }

    public void DisposeWindow()
    {
        if (disposed) return;
        disposed = true;
        try { timer.Stop(); } catch { }
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        try { Close(); } catch { }
    }

    // ---- window setup ----

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        // No activation on click, and keep it out of Alt+Tab.
        var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        Place();
    }

    static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_MOUSEACTIVATE) { handled = true; return (IntPtr)MA_NOACTIVATE; }
        return IntPtr.Zero;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Dispatcher.BeginInvoke(new Action(Place), DispatcherPriority.Background);
    }

    void OnDisplayChanged(object? s, EventArgs e)
    {
        // Raised on a system thread.
        try { Dispatcher.BeginInvoke(new Action(Place), DispatcherPriority.Background); } catch { }
    }

    /// Bottom-right of the primary work area (never on the taskbar), 16 DIP from the edges. Works in physical pixels.
    void Place()
    {
        if (disposed) return;
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            var wa = Forms.Screen.PrimaryScreen?.WorkingArea ?? new System.Drawing.Rectangle(0, 0, 1280, 720);
            int w = (int)Math.Round(WindowSize * scale), h = w;
            if (GetWindowRect(hwnd, out var r) && r.Right - r.Left > 0) { w = r.Right - r.Left; h = r.Bottom - r.Top; }
            var m = (int)Math.Round(EdgeGap * scale);
            SetWindowPos(hwnd, IntPtr.Zero, wa.Right - w - m, wa.Bottom - h - m, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        }
        catch { }
    }

    // ---- frame loop ----

    void Tick(object? s, EventArgs e)
    {
        if (disposed) return;
        var next = 0.5;
        try
        {
            var now = DateTimeOffset.Now;
            var vis = IsVisible && WindowState != WindowState.Minimized;
            var eng = engine;
            eng.Visible = vis;
            eng.Pointer = vis ? ReadPointer() : null;
            eng.Advance(now, mood.Current, SystemParameters.ClientAreaAnimation);
            view.InvalidateVisual();
            next = eng.NextInterval(now);
            if (double.IsNaN(next)) next = 1.0 / 30;
        }
        catch { /* a skin bug must never take the app down */ }
        timer.Interval = TimeSpan.FromSeconds(Math.Clamp(next, 1.0 / 60, 1.0));
    }

    (double, double)? ReadPointer()
    {
        try
        {
            if (PresentationSource.FromVisual(this) == null) return null;
            var c = PointToScreen(new Point(ActualWidth / 2, ActualHeight / 2)); // physical px
            var p = Forms.Cursor.Position;
            return (p.X - c.X, p.Y - c.Y);
        }
        catch { return null; }
    }

    // ---- mouse ----

    void OnDown(object sender, MouseButtonEventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !GetCursorPos(out var c) || !GetWindowRect(hwnd, out var r)) return;
        pressed = true; dragging = false;
        pressCursor = (c.X, c.Y); pressWindow = (r.Left, r.Top);
        view.CaptureMouse();
        e.Handled = true;
    }

    void OnMove(object sender, MouseEventArgs e)
    {
        if (!pressed || e.LeftButton != MouseButtonState.Pressed || !GetCursorPos(out var c)) return;
        int dx = c.X - pressCursor.X, dy = c.Y - pressCursor.Y;
        if (!dragging && Math.Sqrt((double)dx * dx + (double)dy * dy) < DragThresholdPx) return;
        dragging = true;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
            SetWindowPos(hwnd, IntPtr.Zero, pressWindow.X + dx, pressWindow.Y + dy, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    void OnUp(object sender, MouseButtonEventArgs e)
    {
        var wasClick = pressed && !dragging;
        pressed = false; dragging = false;
        view.ReleaseMouseCapture();
        e.Handled = true;
        if (!wasClick) return;
        try { engine.Poke(); } catch { }
        Clicked?.Invoke();
    }

    /// The window is NOACTIVATE; for the WinForms menu to close on an outside click it needs the foreground briefly.
    public void PrepareForMenu()
    {
        try { var h = new WindowInteropHelper(this).Handle; if (h != IntPtr.Zero) SetForegroundWindow(h); } catch { }
    }

    // ---- the drawn element ----

    sealed class BuddyView : FrameworkElement
    {
        static readonly Brush HitBrush = MakeHit();
        static Brush MakeHit() { var b = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); b.Freeze(); return b; }
        const double HitSize = 64;

        public ISkinEngine? Engine { get; set; }

        protected override void OnRender(DrawingContext dc)
        {
            var w = ActualWidth; var h = ActualHeight;
            // Alpha 1/255: invisible, but not fully transparent, so the OS delivers clicks here (alpha 0 pixels pass clicks through).
            dc.DrawRoundedRectangle(HitBrush, null, new Rect((w - HitSize) / 2, (h - HitSize) / 2, HitSize, HitSize), 24, 24);
            var eng = Engine;
            if (eng == null) return;
            var canvas = new WpfCanvas(dc);
            var k = BodySize / DesignSize;
            var t = new TranslateTransform(w / 2, h / 2); t.Freeze();
            var sc = new ScaleTransform(k, k); sc.Freeze();
            dc.PushTransform(t);
            dc.PushTransform(sc);
            try { eng.Draw(canvas); }
            catch { }
            finally { canvas.PopAll(); dc.Pop(); dc.Pop(); }
        }

        // Only the central body area takes clicks; glow and sparkle margins do not.
        protected override HitTestResult? HitTestCore(PointHitTestParameters p)
        {
            var c = p.HitPoint;
            var inside = Math.Abs(c.X - ActualWidth / 2) <= HitSize / 2 && Math.Abs(c.Y - ActualHeight / 2) <= HitSize / 2;
            return inside ? new PointHitTestResult(this, c) : null;
        }
    }

    // ---- interop ----

    const int GWL_EXSTYLE = -20;
    const int WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x00000080;
    const int WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;
    const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool SetForegroundWindow(IntPtr hWnd);
}
