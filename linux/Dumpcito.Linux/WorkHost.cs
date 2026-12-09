using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Threading;
using Dumpcito.Core.Work;

namespace Dumpcito.Linux;

/// Owns the work engine, the 30 s scheduler, the work panel and the alerts.
public sealed class WorkHost : IDisposable
{
    public WorkEngine Engine { get; }
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromSeconds(30) };
    WorkPanel? panel;
    DateTime panelClosedAt = DateTime.MinValue;
    DateTime lastTick = DateTime.UtcNow;

    public WorkHost() => Engine = new WorkEngine(new WorkStore(), Environment.ProcessPath ?? "/opt/dumpcito/Dumpcito");

    public bool Enabled => Engine.Settings.Enabled;
    public string? AnswerText { get; set; }
    public string? AnswerSession { get; set; }

    public void Start(bool smoke)
    {
        Engine.Initialize();
        Engine.Alert += a => Dispatcher.UIThread.Post(() => ShowAlert(a));
        if (smoke) return; // the smoke run must not touch the network
        tick.Tick += (_, _) => OnTick();
        tick.Start();
        var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        first.Tick += (_, _) => { first.Stop(); Engine.Tick(); };
        first.Start();
    }

    void OnTick()
    {
        // A long gap between ticks means the machine was asleep: let the network come back first.
        var gap = DateTime.UtcNow - lastTick;
        lastTick = DateTime.UtcNow;
        if (gap > TimeSpan.FromSeconds(90))
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            t.Tick += (_, _) => { t.Stop(); Engine.Tick(); };
            t.Start();
            return;
        }
        Engine.Tick();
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

    public void ClearData() { Engine.ClearData(); panel?.Refresh(); }

    // ---- panel ----

    public void TogglePanel()
    {
        if (panel != null) { panel.Close(); return; }
        // A tray click deactivates (and so closes) the panel just before this runs: treat it as a toggle off.
        if ((DateTime.UtcNow - panelClosedAt).TotalMilliseconds < 400) return;
        ShowPanel();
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
        try { Notifier.Show(Build(a)); } catch { }
    }

    CardSpec Build(WorkAlert a)
    {
        switch (a.Kind)
        {
            case AlertKind.Item:
            {
                var i = a.Item!;
                var line = string.Join(" · ", new[] { i.From, Ui.SourceName(i.Source) }.Where(x => !string.IsNullOrWhiteSpace(x)));
                var detail = string.IsNullOrWhiteSpace(i.Detail) ? line : line + "\n" + i.Detail;
                var buttons = MeetingPlanner.IsHttps(i.Url) ? new[] { new CardButton("open", "Open", () => Ui.OpenUrl(i.Url)) } : Array.Empty<CardButton>();
                return new CardSpec(i.Title, detail, i.IsHigh, buttons, buttons.Length > 0 ? () => Ui.OpenUrl(i.Url) : null);
            }
            case AlertKind.Digest:
                return new CardSpec($"{a.Count} thing{(a.Count == 1 ? "" : "s")} for you", "Click to see them.", false,
                    new[] { new CardButton("show", "Show", () => ShowPanel()) }, () => ShowPanel());
            case AlertKind.Brief:
                return new CardSpec("Morning brief", FirstLine(a.Text), false,
                    new[] { new CardButton("show", "Show", () => ShowPanel(brief: true)) }, () => ShowPanel(brief: true));
            case AlertKind.Recap:
                return RecapCard(a.Text);
            case AlertKind.MeetingNudge:
            {
                var m = a.Meeting!;
                var buttons = new List<CardButton>();
                if (MeetingPlanner.IsHttps(m.JoinUrl)) buttons.Add(new CardButton("join", "Join", () => Ui.OpenUrl(m.JoinUrl)));
                if (Engine.Snapshot().Preps.ContainsKey(m.Id)) buttons.Add(new CardButton("prep", "Prep", () => ShowPanel(prepId: m.Id)));
                var start = m.StartTime is { } s ? Ui.Clock(s) : "";
                return new CardSpec(m.Title, $"Starts at {start}", false, buttons, () => ShowPanel());
            }
            default:
            {
                var m = a.Meeting!;
                return new CardSpec("Prep ready", m.Title, false, new[] { new CardButton("prep", "Prep", () => ShowPanel(prepId: m.Id)) }, () => ShowPanel(prepId: m.Id));
            }
        }
    }

    CardSpec RecapCard(string? text) =>
        new CardSpec("Friday recap", FirstLine(text), false,
            new[] { new CardButton("open", "Open", () => ShowPanel(recap: true)) }, () => ShowPanel(recap: true));

    static string FirstLine(string? t) => (t ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";

    public void Dispose() { tick.Stop(); panel?.Close(); }
}
