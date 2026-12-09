using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using Dumpcito.Core.Buddy;
using Dumpcito.Core.Work;

namespace Dumpcito.Linux;

public partial class App : Application
{
    public static WindowIcon? AppIcon { get; private set; }

    WorkHost? work;
    TrayIcon? tray;
    SetupWindow? setup;
    readonly Updater updater = new();
    string updateNote = "";
    IClassicDesktopStyleApplicationLifetime? lifetime;
    BuddyWindow? buddy;
    BuddyPrefs buddyPrefs = new();

    /// Drives the floating character's expression. UI thread only. The work panel sets it while Ask runs.
    public static MoodTracker Mood { get; } = new();

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            lifetime = desktop;
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try { AppIcon = new WindowIcon(AssetLoader.Open(new Uri("avares://Dumpcito/Assets/dumpcito.png"))); } catch { }

            work = new WorkHost();
            try { work.Start(Program.Smoke); } catch { }
            if (Program.Smoke) RunSmoke();
            else
            {
                // No tray host (some desktops) must not stop the app: the window still opens.
                try { StartTray(); }
                catch (Exception e)
                {
                    Console.Error.WriteLine("Dumpcito: tray unavailable: " + e.Message);
                    try { File.AppendAllText(Path.Combine(WorkStore.DefaultDataDir, "startup-error.log"), DateTime.Now.ToString("o") + " tray unavailable: " + e + "\n"); } catch { }
                }
            }
            work.Engine.Changed += () => Dispatcher.UIThread.Post(RebuildMenu);
            work.Engine.Alert += a => Dispatcher.UIThread.Post(() => MoodFromAlert(a));
            if (!Program.Smoke) StartBuddy();
            var menuTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            menuTimer.Tick += (_, _) => RebuildMenu();
            menuTimer.Start();

            if (!Program.Smoke) _ = UpdateLoop();

            if (!Program.Smoke)
            {
                // A launch from the app menu always opens a window (setup, or the panel once Work is on); only the login autostart stays in the tray.
                // Before this, a user who already had Claude installed got no window at all and a tray icon some desktops do not show.
                if (!Program.Autostart) OpenMain();
                // A second launch leaves a request file; this copy opens its window.
                var showTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                showTimer.Tick += (_, _) =>
                {
                    try { if (File.Exists(Program.ShowRequestFile)) { File.Delete(Program.ShowRequestFile); if (!buddyPrefs.Visible) SetBuddyVisible(true); OpenMain(); } } catch { }
                };
                showTimer.Start();
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// Hidden CI flag: create the tray and the panel, wait about 5 s, exit 0. A throw anywhere fails the run.
    void RunSmoke()
    {
        try { StartTray(); } catch (Exception e) { Console.Error.WriteLine("smoke: tray unavailable: " + e.Message); }
        work!.ShowPanel();
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        t.Tick += (_, _) => { t.Stop(); Console.WriteLine("smoke ok"); lifetime!.Shutdown(0); };
        t.Start();
    }

    // ---- floating character ----

    void StartBuddy()
    {
        if (Environment.GetEnvironmentVariable("DUMPCITO_NO_BUDDY") == "1") return;
        buddyPrefs = BuddyPrefs.Load();
        try
        {
            buddy = new BuddyWindow(buddyPrefs.SkinValue, Mood, new BuddyActions(
                () => buddyPrefs.SkinValue, SetBuddySkin, OpenMain, () => SetBuddyVisible(false), Quit));
            buddy.Failed += () => Dispatcher.UIThread.Post(() => { buddy?.Shutdown(); buddy = null; RebuildMenu(); });
            if (buddyPrefs.Visible) buddy.ShowCharacter();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Dumpcito: character unavailable: " + e.Message);
            try { buddy?.Shutdown(); } catch { }
            buddy = null;
        }
    }

    void SetBuddySkin(BuddySkin s)
    {
        buddyPrefs.SkinValue = s;
        buddyPrefs.Save();
        buddy?.SetSkin(s);
        RebuildMenu();
    }

    void SetBuddyVisible(bool on)
    {
        buddyPrefs.Visible = on;
        buddyPrefs.Save();
        try { if (on) buddy?.ShowCharacter(); else buddy?.HideCharacter(); } catch (Exception e) { Console.Error.WriteLine("Dumpcito: character: " + e.Message); }
        RebuildMenu();
    }

    /// Work alerts colour the character; the notifications themselves are unchanged (WorkHost shows those).
    void MoodFromAlert(WorkAlert a)
    {
        if (work == null || !work.Enabled) return;
        switch (a.Kind)
        {
            case AlertKind.Item: if (a.Item is { IsHigh: true }) Mood.Set(MoodKind.WorkHigh, 12); else Mood.Set(MoodKind.Work, 8); break;
            case AlertKind.MeetingNudge: Mood.Set(MoodKind.Meeting, 10); break;
            default: Mood.Set(MoodKind.Work, 8); break;
        }
    }

    void Quit()
    {
        if (tray != null) tray.IsVisible = false;
        buddy?.Shutdown(); buddy = null;
        work?.Dispose();
        lifetime?.Shutdown();
    }

    void StartTray()
    {
        tray = new TrayIcon
        {
            ToolTipText = "Dumpcito", IsVisible = true,
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Dumpcito/Assets/tray.png"))),
        };
        // With the AppIndicator extension a left click may only open the menu, so the menu has "Open Dumpcito" too.
        tray.Clicked += (_, _) => { if (work!.Enabled) work.TogglePanel(); else ShowSetup(); };
        TrayIcon.SetIcons(this, new TrayIcons { tray });
        RebuildMenu();
    }

    void RebuildMenu()
    {
        if (tray == null || work == null) return;
        var w = work;
        var menu = new NativeMenu();

        menu.Add(Item("Open Dumpcito", () => { if (w.Enabled) w.ShowPanel(); else ShowSetup(); }));
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(new NativeMenuItem("Work assistant")
        {
            ToggleType = NativeMenuItemToggleType.CheckBox, IsChecked = w.Enabled,
            Command = new Cmd(() =>
            {
                if (!w.Enabled && (w.Engine.ClaudePath == null || w.Engine.Auth is not { SignedIn: true })) { ShowSetup(); return; }
                w.SetEnabled(!w.Enabled);
            }),
        });

        var more = new NativeMenu();
        menu.Add(new NativeMenuItem("Work options") { Menu = more });

        var team = new NativeMenu();
        foreach (var (id, name) in new[] { ("support", "Support"), ("sales", "Sales"), ("cs", "Customer Success"), ("ops", "Ops"), ("general", "Other") })
            team.Add(new NativeMenuItem(name) { ToggleType = NativeMenuItemToggleType.Radio, IsChecked = w.Engine.Settings.Team == id, Command = new Cmd(() => { w.SetTeam(id); RebuildMenu(); }) });
        more.Add(new NativeMenuItem("Team") { Menu = team });

        more.Add(Item("Check now", w.CheckNow));

        var conns = new NativeMenu();
        foreach (var s in Enum.GetValues<WorkSource>())
            conns.Add(Item($"{ConnectorStatus.Label(s)}: {ConnectorStatus.Describe(w.Engine.StatusOf(s))}", () => Ui.OpenUrl(ConnectorStatus.ConnectorsUrl)));
        more.Add(new NativeMenuItem("Connections") { Menu = conns });

        if (buddy != null)
        {
            var character = new NativeMenu();
            foreach (var s in Enum.GetValues<BuddySkin>())
            {
                var skin = s;
                character.Add(new NativeMenuItem(BuddySkins.DisplayName(skin)) { ToggleType = NativeMenuItemToggleType.Radio, IsChecked = buddyPrefs.SkinValue == skin, Command = new Cmd(() => SetBuddySkin(skin)) });
            }
            character.Add(new NativeMenuItemSeparator());
            character.Add(new NativeMenuItem("Show character") { ToggleType = NativeMenuItemToggleType.CheckBox, IsChecked = buddyPrefs.Visible, Command = new Cmd(() => SetBuddyVisible(!buddyPrefs.Visible)) });
            menu.Add(new NativeMenuItem("Character") { Menu = character });
        }

        menu.Add(Item("Set up…", ShowSetup));
        if (updater.ReadyVersion is { } ready) menu.Add(Item($"Update to {ready}…", () => _ = InstallUpdate()));
        else menu.Add(Item(updateNote.Length > 0 ? "Check for updates: " + updateNote : "Check for updates", () => _ = RunUpdateCheck(manual: true)));
        more.Add(Item("Clear work data", () => new ConfirmWindow("Delete the saved work items, meetings, briefs and the run log?", w.ClearData).Show()));
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item("Quit", Quit));
        tray.Menu = menu;
    }

    /// First check a minute after launch, then every six hours.
    async System.Threading.Tasks.Task UpdateLoop()
    {
        await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(60));
        while (true)
        {
            await RunUpdateCheck(manual: false);
            await System.Threading.Tasks.Task.Delay(TimeSpan.FromHours(6));
        }
    }

    async System.Threading.Tasks.Task RunUpdateCheck(bool manual)
    {
        if (manual) { updateNote = "checking…"; RebuildMenu(); }
        var note = await updater.CheckAsync();
        if (note == null)
        {
            updateNote = "";
            Notifier.Show(new CardSpec($"Dumpcito {updater.ReadyVersion} is ready", "Install it now. Your password is asked once.", false,
                new[] { new CardButton("update", "Update now", () => _ = InstallUpdate()) }));
        }
        else updateNote = manual ? note : "";
        RebuildMenu();
    }

    async System.Threading.Tasks.Task InstallUpdate()
    {
        updateNote = "installing…"; RebuildMenu();
        var problem = await updater.InstallAsync();
        if (problem != null) { updateNote = problem; RebuildMenu(); return; }
        Quit();
    }

    static NativeMenuItem Item(string header, Action act) => new(header) { Command = new Cmd(act) };

    void OpenMain()
    {
        if (work != null && work.Enabled) work.ShowPanel(); else ShowSetup();
    }

    void ShowSetup()
    {
        if (setup != null) { setup.Activate(); return; }
        setup = new SetupWindow(work!);
        setup.Closed += (_, _) => { setup = null; RebuildMenu(); };
        setup.Show();
        setup.Activate();
    }

    sealed class Cmd : System.Windows.Input.ICommand
    {
        readonly Action act;
        public Cmd(Action act) => this.act = act;
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => act();
    }
}
