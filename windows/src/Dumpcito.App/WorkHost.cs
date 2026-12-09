using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using Dumpcito.Core.Work;
using Microsoft.Win32;

namespace Dumpcito.App;

/// Owns the work engine, the 30 s scheduler, the work panel and work alert cards.
public sealed class WorkHost : IDisposable
{
    public WorkEngine Engine { get; }
    readonly Dispatcher ui;
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromSeconds(30) };
    WorkPanel? panel;
    DateTime panelClosedAt = DateTime.MinValue;

    public WorkHost(Dispatcher ui)
    {
        this.ui = ui;
        Engine = new WorkEngine(new WorkStore(), Environment.ProcessPath ?? AgentConnector.InstalledExe);
    }

    public bool Enabled => Engine.Settings.Enabled;

    /// Lets the floating character react: (mood, seconds; 0 = until changed). Always called on the UI thread.
    public Action<Dumpcito.Core.Buddy.MoodKind, double>? OnMood { get; set; }
    public void SetMood(Dumpcito.Core.Buddy.MoodKind kind, double seconds) { try { OnMood?.Invoke(kind, seconds); } catch { } }

    /// Last answer survives the panel closing.
    public string? AnswerText { get; set; }
    public string? AnswerSession { get; set; }

    public void Start()
    {
        Engine.Initialize();
        Engine.Alert += a => ui.BeginInvoke(() => ShowAlert(a));
        SystemEvents.PowerModeChanged += OnPower;
        tick.Tick += (_, _) => Engine.Tick();
        tick.Start();
        var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        first.Tick += (_, _) => { first.Stop(); Engine.Tick(); };
        first.Start();
    }

    void OnPower(object? s, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;
        ui.BeginInvoke(() =>
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) }; // let the network come back
            t.Tick += (_, _) => { t.Stop(); Engine.Tick(); };
            t.Start();
        });
    }

    public void SetEnabled(bool on)
    {
        Engine.Settings.Enabled = on;
        Engine.SaveSettings();
        if (on) CheckNow();
    }

    public void SetTeam(string id) { Engine.Settings.Team = id; Engine.SaveSettings(); }

    public void CheckNow() => _ = System.Threading.Tasks.Task.Run(async () =>
    {
        Engine.LocateClaude(true);
        if ((await Engine.RefreshAuthAsync()).SignedIn) await Engine.ScanAsync(true);
    });

    public void ClearData()
    {
        Engine.ClearData();
        panel?.Refresh();
    }

    // ---- panel ----

    public void TogglePanel(string? openPrepId = null, bool openBrief = false)
    {
        if (panel != null) { panel.Close(); return; }
        // A tray click deactivates (and so closes) the panel just before this runs: treat it as a toggle off.
        if ((DateTime.UtcNow - panelClosedAt).TotalMilliseconds < 400 && openPrepId == null && !openBrief) return;
        panel = new WorkPanel(this, openPrepId, openBrief);
        panel.Closed += (_, _) => { panel = null; panelClosedAt = DateTime.UtcNow; };
        panel.Show();
        panel.Activate();
    }

    /// Set by the Friday recap card's Open action before the panel is shown or expanded; the panel reads it to open the recap in its brief area.
    public bool RecapRequested { get; private set; }

    public void ShowPanel(string? prepId = null, bool brief = false, bool recap = false)
    {
        RecapRequested = recap;
        if (panel != null) { panel.Expand(prepId, brief); panel.Activate(); return; }
        panel = new WorkPanel(this, prepId, brief);
        panel.Closed += (_, _) => { panel = null; panelClosedAt = DateTime.UtcNow; };
        panel.Show();
        panel.Activate();
    }

    // ---- alerts ----

    void ShowAlert(WorkAlert a)
    {
        if (!Engine.Settings.Enabled) return;
        try { Build(a).Show(); } catch { }
        System.Media.SystemSounds.Asterisk.Play();
        MoodFor(a);
    }

    void MoodFor(WorkAlert a)
    {
        switch (a.Kind)
        {
            case AlertKind.Item: if (a.Item is { IsHigh: true }) SetMood(Dumpcito.Core.Buddy.MoodKind.WorkHigh, 12); else SetMood(Dumpcito.Core.Buddy.MoodKind.Work, 8); break;
            case AlertKind.MeetingNudge: SetMood(Dumpcito.Core.Buddy.MoodKind.Meeting, 10); break;
            default: SetMood(Dumpcito.Core.Buddy.MoodKind.Work, 8); break; // digest, brief, prep ready
        }
    }

    AlertWindow Build(WorkAlert a)
    {
        switch (a.Kind)
        {
            case AlertKind.Item:
            {
                var i = a.Item!;
                var line = string.Join(" · ", new[] { i.From, Ui.SourceName(i.Source) }.Where(x => !string.IsNullOrWhiteSpace(x)));
                var detail = string.IsNullOrWhiteSpace(i.Detail) ? line : line + "\n" + i.Detail;
                return new AlertWindow(new CardSpec(i.Title, detail, i.IsHigh, OnBody: () => Ui.OpenUrl(i.Url),
                    Buttons: MeetingPlanner.IsHttps(i.Url) ? new[] { new CardButton("Open", () => Ui.OpenUrl(i.Url)) } : null));
            }
            case AlertKind.Digest:
                return new AlertWindow(new CardSpec($"{a.Count} thing{(a.Count == 1 ? "" : "s")} for you", "Click to see them.", false, OnBody: () => ShowPanel()));
            case AlertKind.Brief:
                return new AlertWindow(new CardSpec("Morning brief", FirstLine(a.Text), false, OnBody: () => ShowPanel(brief: true)));
            case AlertKind.Recap:
                return RecapCard(a.Text);
            case AlertKind.MeetingNudge:
            {
                var m = a.Meeting!;
                var buttons = new List<CardButton>();
                if (MeetingPlanner.IsHttps(m.JoinUrl)) buttons.Add(new CardButton("Join", () => Ui.OpenUrl(m.JoinUrl)));
                if (Engine.Snapshot().Preps.ContainsKey(m.Id)) buttons.Add(new CardButton("Prep", () => ShowPanel(prepId: m.Id)));
                var start = m.StartTime is { } s ? Ui.Clock(s) : "";
                return new AlertWindow(new CardSpec(m.Title, $"Starts at {start}", false, OnBody: () => ShowPanel(), Buttons: buttons));
            }
            default:
            {
                var m = a.Meeting!;
                return new AlertWindow(new CardSpec("Prep ready", m.Title, false, OnBody: () => ShowPanel(prepId: m.Id),
                    Buttons: new[] { new CardButton("Prep", () => ShowPanel(prepId: m.Id)) }));
            }
        }
    }

    AlertWindow RecapCard(string? text) =>
        new AlertWindow(new CardSpec("Friday recap", FirstLine(text), false, OnBody: () => ShowPanel(recap: true),
            Buttons: new[] { new CardButton("Open", () => ShowPanel(recap: true)) }));

    static string FirstLine(string? t) => (t ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";

    public void Dispose() { tick.Stop(); SystemEvents.PowerModeChanged -= OnPower; panel?.Close(); }
}
