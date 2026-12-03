using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Dumpcito.Core.Buddy;

namespace Dumpcito.Linux;

/// What the character window asks of the app. All called on the UI thread.
public sealed record BuddyActions(Func<BuddySkin> CurrentSkin, Action<BuddySkin> SetSkin, Action Open, Action Hide, Action Quit);

/// The floating character: a small borderless, transparent, always-on-top window that draws the current skin.
/// UI thread only.
public sealed class BuddyWindow : Window
{
    public const double Size = 112;         // window, DIP
    const double CharacterPx = 56;          // body width, DIP; skins draw 58 design points wide
    const int EdgeMargin = 16;                  // px from the screen edge
    const double DragThreshold = 4;

    readonly MoodTracker mood;
    readonly BuddyActions actions;
    readonly DispatcherTimer timer = new();
    readonly BuddyView view;
    readonly bool allowMotion = Environment.GetEnvironmentVariable("DUMPCITO_REDUCE_MOTION") != "1";
    ISkinEngine engine;

    bool userMoved;
    bool disposed;
    // Left press state: a click is a press + release that never passed the drag threshold.
    bool pressed, dragStarted;
    Point pressPoint;
    PointerPressedEventArgs? pressArgs;

    public BuddyWindow(BuddySkin skin, MoodTracker mood, BuddyActions actions)
    {
        this.mood = mood; this.actions = actions;
        engine = SkinFactory.Make(skin);

        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        Topmost = true; ShowInTaskbar = false; ShowActivated = false; CanResize = false;
        Width = Size; Height = Size;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Focusable = false;
        Title = "Dumpcito";
        if (App.AppIcon != null) Icon = App.AppIcon;

        view = new BuddyView(this) { Background = Brushes.Transparent };
        Content = view;

        var menu = new ContextMenu();
        menu.Opening += (_, _) => FillMenu(menu);
        view.ContextMenu = menu;

        PointerPressed += OnPressed;
        PointerMoved += OnMoved;
        PointerReleased += OnReleased;
        PointerExited += (_, _) => { engine.Pointer = null; };
        PointerCaptureLost += (_, _) => { pressed = false; pressArgs = null; };
        Opened += OnOpened;

        timer.Tick += (_, _) => Frame();
        try { Screens.Changed += OnScreensChanged; } catch { }
    }

    /// True once the platform really gave us a transparent surface. False means the desktop has no compositor and the window would be a black box.
    public bool TransparencyOk =>
        ActualTransparencyLevel != WindowTransparencyLevel.None || Environment.GetEnvironmentVariable("DUMPCITO_BUDDY_FORCE") == "1";

    public void SetSkin(BuddySkin skin)
    {
        if (disposed) return;
        var e = SkinFactory.Make(skin);
        e.Visible = IsVisible;
        engine = e;
        view.InvalidateVisual();
    }

    public void ShowCharacter()
    {
        if (disposed) return;
        Place();
        if (!IsVisible) Show();
        StartLoop();
    }

    public void HideCharacter()
    {
        if (disposed) return;
        timer.Stop();
        engine.Visible = false;
        engine.Pointer = null;
        if (IsVisible) Hide();
    }

    public void Shutdown()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        try { Screens.Changed -= OnScreensChanged; } catch { }
        try { Close(); } catch { }
    }

    /// Raised (once) when the window cannot be shown properly, e.g. no compositor so transparency is unavailable. The host drops the character.
    public event Action? Failed;

    void OnOpened(object? sender, EventArgs e)
    {
        if (!TransparencyOk)
        {
            Console.Error.WriteLine("Dumpcito: character disabled: this desktop has no compositor (no transparent windows).");
            HideCharacter();
            Failed?.Invoke();
            return;
        }
        Place();
        StartLoop();
    }

    void OnScreensChanged(object? sender, EventArgs e)
    {
        if (disposed || !IsVisible || userMoved) return;
        Dispatcher.UIThread.Post(Place);
    }

    void StartLoop()
    {
        engine.Visible = true;
        timer.Interval = TimeSpan.FromMilliseconds(16);
        if (!timer.IsEnabled) timer.Start();
    }

    void Frame()
    {
        if (disposed) { timer.Stop(); return; }
        try
        {
            var now = DateTimeOffset.Now;
            engine.Visible = IsVisible && WindowState != WindowState.Minimized;
            engine.Advance(now, mood.Current, allowMotion);
            view.InvalidateVisual();
            var next = engine.NextInterval(now);
            if (double.IsNaN(next)) next = 1.0 / 30;
            timer.Interval = TimeSpan.FromSeconds(Math.Clamp(next, 1.0 / 60, 1.0));
        }
        catch (Exception ex)
        {
            // A skin bug must not take the app down: stop animating and say so once.
            timer.Stop();
            Console.Error.WriteLine("Dumpcito: character stopped: " + ex.Message);
        }
    }

    /// Bottom-right of the primary screen's working area, 16 px in. Skipped once the user has dragged it somewhere.
    void Place()
    {
        if (userMoved) return;
        try
        {
            var screen = Screens.Primary ?? (Screens.All.Count > 0 ? Screens.All[0] : null);
            if (screen == null) return;
            var scale = screen.Scaling > 0 ? screen.Scaling : 1.0;
            var wa = screen.WorkingArea;
            var px = (int)Math.Round(Size * scale);
            Position = new PixelPoint(wa.Right - px - EdgeMargin, wa.Bottom - px - EdgeMargin);
        }
        catch { }
    }

    // ---- pointer ----

    // Position relative to the window centre, in device pixels.
    (double X, double Y) FromCentre(Point p) => ((p.X - Size / 2) * RenderScaling, (p.Y - Size / 2) * RenderScaling);

    void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsLeftButtonPressed)
        {
            pressed = true; dragStarted = false;
            pressPoint = e.GetPosition(this);
            pressArgs = e;
        }
    }

    void OnMoved(object? sender, PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        if (pressed && !dragStarted && pressArgs != null)
        {
            var dx = p.X - pressPoint.X; var dy = p.Y - pressPoint.Y;
            if (Math.Sqrt(dx * dx + dy * dy) > DragThreshold)
            {
                dragStarted = true;
                engine.Pointer = null;
                try { BeginMoveDrag(pressArgs); userMoved = true; } catch { }
                // The window manager owns the pointer now; the release may never reach us.
                pressed = false; pressArgs = null;
                return;
            }
        }
        if (!dragStarted) engine.Pointer = FromCentre(p);
    }

    void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        var wasClick = pressed && !dragStarted;
        pressed = false; pressArgs = null;
        if (!wasClick) return;
        engine.Poke();
        try { actions.Open(); } catch (Exception ex) { Console.Error.WriteLine("Dumpcito: open failed: " + ex.Message); }
    }

    // ---- right-click menu ----

    void FillMenu(ContextMenu menu)
    {
        menu.Items.Clear();
        var current = actions.CurrentSkin();
        foreach (var s in Enum.GetValues<BuddySkin>())
        {
            var skin = s;
            var item = new MenuItem { Header = BuddySkins.DisplayName(skin), ToggleType = MenuItemToggleType.Radio, GroupName = "buddy-skin", IsChecked = skin == current };
            item.Click += (_, _) => actions.SetSkin(skin);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(Entry("Open Dumpcito", actions.Open));
        menu.Items.Add(Entry("Hide character", actions.Hide));
        menu.Items.Add(new Separator());
        menu.Items.Add(Entry("Quit", actions.Quit));
    }

    static MenuItem Entry(string header, Action act)
    {
        var m = new MenuItem { Header = header };
        m.Click += (_, _) => act();
        return m;
    }

    /// The only visual: renders the engine centred and scaled to 56/58.
    sealed class BuddyView : Control
    {
        readonly BuddyWindow owner;
        public BuddyView(BuddyWindow owner) { this.owner = owner; IsHitTestVisible = true; Focusable = false; }
        public IBrush? Background { get; set; }

        public override void Render(DrawingContext context)
        {
            // An invisible fill so the whole square receives pointer events.
            if (Background != null) context.DrawRectangle(Background, null, new Rect(Bounds.Size));
            using var canvas = new AvaloniaCanvas(context);
            canvas.Translate(Bounds.Width / 2, Bounds.Height / 2);
            canvas.Scale(CharacterPx / 58.0, CharacterPx / 58.0);
            try { owner.engine.Draw(canvas); } catch { }
        }
    }
}
