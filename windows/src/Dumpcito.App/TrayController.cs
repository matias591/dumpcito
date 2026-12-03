using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Media;
using System.Windows.Threading;
using Dumpcito.Core;
using Dumpcito.Core.Work;
using Forms = System.Windows.Forms;

namespace Dumpcito.App;

/// The whole app: a tray icon, a 1 s poll of the state directory, alert cards and the connect window.
public sealed class TrayController : IDisposable
{
    readonly System.Windows.Application app;
    readonly Forms.NotifyIcon icon = new();
    readonly StateStore store = new();
    readonly EventDetector detector = new();
    readonly AgentConnector connector = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    ConnectWindow? connectWindow;
    SetupWindow? setupWindow;
    WorkHost? work;
    readonly Updater updater = new();
    string updateNote = "";

    public TrayController(System.Windows.Application app) => this.app = app;

    public void Start()
    {
        try { store.Prune(); } catch { }
        icon.Icon = MakeIcon();
        icon.Text = "Dumpcito";
        icon.Visible = true;
        icon.ContextMenuStrip = new Forms.ContextMenuStrip();
        icon.ContextMenuStrip.Opening += (_, _) => BuildMenu();
        work = new WorkHost(app.Dispatcher);
        try { work.Start(); } catch { }
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) { if (work!.Enabled) work.TogglePanel(); else ShowConnect(); } };
        timer.Tick += (_, _) => Poll();
        timer.Start();
        _ = UpdateLoop();
        Poll(); // priming poll: existing sessions never alert at startup

        // First run: nothing is set up (no work mode, no coding tool), so open the setup.
        if (!work.Enabled && connector.Status().All(s => !s.Connected)) ShowSetup();
    }

    void Poll()
    {
        try
        {
            var events = detector.Ingest(store.ReadAll(), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            foreach (var e in events)
            {
                (e.Kind == DetectedKind.NeedsAttention ? SystemSounds.Exclamation : SystemSounds.Asterisk).Play();
                new AlertWindow(e).Show();
            }
        }
        catch { /* a bad poll must never crash the app */ }
    }

    void BuildMenu()
    {
        var menu = icon.ContextMenuStrip!;
        menu.Items.Clear();
        AddWorkItems(menu);
        menu.Items.Add(new Forms.ToolStripSeparator());
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var live = store.ReadAll().Where(r => !EventDetector.IsStale(r, now) || r.State is HookState.Done)
            .OrderByDescending(r => r.Touched).Take(6).ToList();
        if (live.Count == 0) menu.Items.Add(new Forms.ToolStripMenuItem("No active sessions") { Enabled = false });
        foreach (var r in live)
        {
            var tool = Enum.TryParse<AgentTool>(r.Tool, true, out var t) ? t.DisplayName() : r.Tool;
            var name = !string.IsNullOrWhiteSpace(r.Title) ? r.Title : System.IO.Path.GetFileName(r.Cwd.TrimEnd('/', '\\'));
            menu.Items.Add(new Forms.ToolStripMenuItem($"{tool}: {EventDetector.DisplayState(r, now).ToString().ToLowerInvariant()}  {Trim(name, 40)}") { Enabled = false });
        }
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Connect agents…", null, (_, _) => ShowConnect());
        var login = new Forms.ToolStripMenuItem("Launch at login") { Checked = AgentConnector.LaunchAtLogin, CheckOnClick = true };
        login.CheckedChanged += (_, _) => { try { AgentConnector.LaunchAtLogin = login.Checked; } catch { } };
        menu.Items.Add(login);
        if (updater.ReadyVersion is { } ready)
            menu.Items.Add($"Restart to update to {ready}", null, (_, _) => InstallUpdate());
        else
            menu.Items.Add(new Forms.ToolStripMenuItem(updateNote.Length > 0 ? "Check for updates: " + updateNote : "Check for updates", null, async (_, _) => await RunUpdateCheck(manual: true)));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit Dumpcito", null, (_, _) => { icon.Visible = false; app.Shutdown(); });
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
        if (manual) updateNote = "checking…";
        var note = await updater.CheckAsync();
        if (note == null)
        {
            updateNote = "";
            icon.ShowBalloonTip(6000, "Dumpcito", $"Dumpcito {updater.ReadyVersion} is ready. Right-click the tray icon to restart.", Forms.ToolTipIcon.Info);
        }
        else updateNote = manual ? note : "";
    }

    void InstallUpdate()
    {
        var problem = updater.Install();
        if (problem != null) { updateNote = problem; System.Windows.MessageBox.Show(problem, "Dumpcito"); return; }
        icon.Visible = false;
        app.Shutdown();
    }

    void AddWorkItems(Forms.ContextMenuStrip menu)
    {
        var w = work!;
        var on = new Forms.ToolStripMenuItem("Work assistant") { Checked = w.Enabled };
        on.Click += (_, _) =>
        {
            if (!w.Enabled && (w.Engine.ClaudePath == null || w.Engine.Auth is not { SignedIn: true })) { ShowSetup(); return; }
            w.SetEnabled(!w.Enabled);
        };
        menu.Items.Add(on);

        var team = new Forms.ToolStripMenuItem("Team");
        foreach (var (id, name) in new[] { ("support", "Support"), ("sales", "Sales"), ("cs", "Customer Success"), ("general", "Other") })
        {
            var item = new Forms.ToolStripMenuItem(name) { Checked = w.Engine.Settings.Team == id };
            item.Click += (_, _) => w.SetTeam(id);
            team.DropDownItems.Add(item);
        }
        menu.Items.Add(team);

        menu.Items.Add("Check now", null, (_, _) => w.CheckNow());

        var conns = new Forms.ToolStripMenuItem("Connections");
        foreach (var s in Enum.GetValues<WorkSource>())
            conns.DropDownItems.Add($"{ConnectorStatus.Label(s)}: {ConnectorStatus.Describe(w.Engine.StatusOf(s))}", null, (_, _) => Ui.OpenUrl(ConnectorStatus.ConnectorsUrl));
        menu.Items.Add(conns);

        menu.Items.Add("Set up…", null, (_, _) => ShowSetup());
        menu.Items.Add("Clear work data", null, (_, _) =>
        {
            var r = System.Windows.MessageBox.Show("Delete the saved work items, meetings, briefs and the run log?", "Dumpcito", System.Windows.MessageBoxButton.OKCancel);
            if (r == System.Windows.MessageBoxResult.OK) w.ClearData();
        });
    }

    void ShowSetup()
    {
        if (setupWindow is { IsLoaded: true }) { setupWindow.Activate(); return; }
        setupWindow = new SetupWindow(work!, ShowConnect);
        setupWindow.Closed += (_, _) => setupWindow = null;
        setupWindow.Show();
        setupWindow.Activate();
    }

    static string Trim(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";

    void ShowConnect()
    {
        if (connectWindow is { IsLoaded: true }) { connectWindow.Activate(); return; }
        connectWindow = new ConnectWindow(connector);
        connectWindow.Closed += (_, _) => connectWindow = null;
        connectWindow.Show();
        connectWindow.Activate();
    }

    /// A small rounded dark square with a green dot, drawn in code so no asset file is needed.
    static Icon MakeIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var bg = new SolidBrush(Color.FromArgb(0x27, 0x27, 0x2A));
            g.FillEllipse(bg, 1, 1, 30, 30);
            using var dot = new SolidBrush(Color.FromArgb(0x4A, 0xDE, 0x80));
            g.FillEllipse(dot, 9, 9, 14, 14);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose() { timer.Stop(); work?.Dispose(); icon.Visible = false; icon.Dispose(); }
}
