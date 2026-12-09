using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Dumpcito.Core.Buddy;
using Dumpcito.Core.Work;

namespace Dumpcito.App;

/// First-run setup: purpose and team, Connect Claude, connections, phone, done.
public sealed class SetupWindow : Window
{
    readonly WorkHost host;
    readonly Action openCodingSetup;
    readonly Border page = new();
    readonly DispatcherTimer poll = new() { Interval = TimeSpan.FromSeconds(3) };
    DateTime pollUntil;
    bool pollBusy;
    int step;
    string team;
    string message = "";

    static readonly (string Id, string Name)[] Teams = { ("support", "Support"), ("sales", "Sales"), ("cs", "Customer Success"), ("ops", "Ops"), ("general", "Other") };

    public SetupWindow(WorkHost host, Action openCodingSetup)
    {
        this.host = host; this.openCodingSetup = openCodingSetup;
        team = host.Engine.Settings.Team;
        Icon = Resilience.WindowIcon(); Title = "Dumpcito setup"; Width = 500; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen; Background = Ui.Bg; FontFamily = Ui.Font;
        Content = page;
        poll.Tick += async (_, _) => await Poll();
        Loaded += (_, _) => Render();
        Closed += (_, _) => poll.Stop();
    }

    void Go(int s) { step = s; message = ""; poll.Stop(); Render(); if (s == 1) StartPolling(); }

    StackPanel Frame(string title, string? sub = null)
    {
        var p = new StackPanel { Margin = new Thickness(28, 24, 28, 24) };
        p.Children.Add(Ui.Text($"Step {Math.Min(step + 1, 5)} of 5", 11, false, Ui.Grey));
        var t = Ui.Text(title, 20, true); t.Margin = new Thickness(0, 4, 0, 6); p.Children.Add(t);
        if (sub != null) { var s = Ui.Text(sub, 12, false, Ui.Dim); s.Margin = new Thickness(0, 0, 0, 14); p.Children.Add(s); }
        return p;
    }

    void Render()
    {
        UIElement content = step switch { 0 => Step0(), 1 => Step1(), 2 => Step2(), 3 => Step3(), _ => Step4() };
        page.Child = content;
    }

    UIElement Footer(Action? back, string nextLabel, Action next, bool nextEnabled = true)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
        if (back != null) row.Children.Add(Ui.Button("Back", back));
        var n = Ui.Button(nextLabel, next, primary: true, minWidth: 80); n.IsEnabled = nextEnabled; row.Children.Add(n);
        return row;
    }

    // 1. purpose + team
    bool work = true;
    UIElement Step0()
    {
        var p = Frame("What do you use Dumpcito for?", "You can change this later from the tray menu.");
        void Choice(string name, string sub, bool isWork)
        {
            var col = new StackPanel();
            col.Children.Add(Ui.Text((work == isWork ? "●  " : "○  ") + name, 14, true));
            col.Children.Add(Ui.Text(sub, 12, false, Ui.Dim));
            var box = Ui.CardBox(col); box.Cursor = System.Windows.Input.Cursors.Hand;
            if (work == isWork) { box.BorderBrush = Brushes.White; box.BorderThickness = new Thickness(1); }
            box.MouseLeftButtonUp += (_, _) => { work = isWork; Render(); };
            p.Children.Add(box);
        }
        Choice("Coding agents", "Get a nudge when Claude Code, Codex or Cursor finishes or needs you.", false);
        Choice("Work", "A desk assistant for Slack, email, calendar, Salesforce and Confluence. Uses your own Claude login.", true);
        if (work)
        {
            var l = Ui.Text("Your team", 12, true); l.Margin = new Thickness(0, 6, 0, 6); p.Children.Add(l);
            var row = new WrapPanel();
            foreach (var (id, name) in Teams)
            {
                var b = Ui.Button(name, () => { team = id; Render(); }, primary: team == id);
                b.Margin = new Thickness(0, 0, 8, 8);
                row.Children.Add(b);
            }
            p.Children.Add(row);
        }
        var orcu = Ui.Text("Meet Orcu, the orca who is Dumpcito's mascot.", 12, false, Ui.Dim); orcu.Margin = new Thickness(0, 10, 0, 4); p.Children.Add(orcu);
        var intro = Ui.Button("Watch Orcu's intro", () => Ui.OpenUrl(BuddySkins.OrcuIntroUrl)); intro.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(intro);
        p.Children.Add(Footer(null, "Next", () =>
        {
            if (!work) { Close(); openCodingSetup(); return; }
            host.SetTeam(team);
            Go(1);
        }));
        return p;
    }

    // 2. Connect Claude
    UIElement Step1()
    {
        var e = host.Engine;
        var p = Frame("Connect Claude", "Dumpcito uses the Claude app on this PC, signed in with your work account. It stores no passwords.");
        var signedIn = e.Auth is { SignedIn: true };
        string status; Action? action = null; string label = "";
        if (e.ClaudePath == null) { status = "Claude is not installed on this PC."; label = "Install Claude"; action = () => { TerminalLauncher.Open(TerminalLauncher.InstallCommand); message = "A terminal opened. Finish the install there; this page updates by itself."; StartPolling(); Render(); }; }
        else if (!signedIn) { status = "Claude is installed. Sign in with your work account."; label = "Sign in"; action = () => { TerminalLauncher.Open(TerminalLauncher.SignInCommand(e.ClaudePath!)); message = "A terminal opened. Finish signing in there; this page updates by itself."; StartPolling(); Render(); }; }
        else status = $"Signed in as {e.Auth!.Email}" + (e.Auth.OrgName.Length > 0 ? $" ({e.Auth.OrgName})" : "") + ". Check this is your company account.";
        var col = new StackPanel();
        col.Children.Add(Ui.Text(status, 13, true));
        if (signedIn && e.Auth!.PlanWarning) col.Children.Add(Ui.Text("This is not a Team or Enterprise plan, so your company connectors may be missing.", 12, false, Ui.Amber));
        if (action != null) { var b = Ui.Button(label, action, primary: true); b.Margin = new Thickness(0, 10, 0, 0); b.HorizontalAlignment = HorizontalAlignment.Left; col.Children.Add(b); }
        if (message.Length > 0) col.Children.Add(Ui.Text(message, 12, false, Ui.Dim));
        p.Children.Add(Ui.CardBox(col));
        p.Children.Add(Footer(() => Go(0), "Next", () => Go(2), signedIn));
        return p;
    }

    void StartPolling() { pollUntil = DateTime.UtcNow.AddMinutes(10); poll.Start(); _ = Poll(); }

    async Task Poll()
    {
        if (pollBusy || step != 1) return;
        if (DateTime.UtcNow > pollUntil) { poll.Stop(); return; }
        pollBusy = true;
        try
        {
            var e = host.Engine;
            var hadPath = e.ClaudePath != null; var wasIn = e.Auth is { SignedIn: true };
            if (e.ClaudePath == null) e.LocateClaude(false);
            if (e.ClaudePath != null) await e.RefreshAuthAsync();
            if (step == 1 && (hadPath != (e.ClaudePath != null) || wasIn != (e.Auth is { SignedIn: true }))) { message = ""; Render(); }
            if (e.Auth is { SignedIn: true }) poll.Stop();
        }
        finally { pollBusy = false; }
    }

    // 3. connections
    bool checking;
    UIElement Step2()
    {
        var p = Frame("Your connections", "Dumpcito can only see what is connected in your Claude account (claude.ai > Settings > Connectors).");
        foreach (var s in Enum.GetValues<WorkSource>())
        {
            var st = host.Engine.StatusOf(s);
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var texts = new StackPanel();
            texts.Children.Add(Ui.Text(ConnectorStatus.Label(s), 14, true));
            texts.Children.Add(Ui.Text(checking && st != SourceStatus.Connected ? "Checking…" : ConnectorStatus.Describe(st), 12, false, st == SourceStatus.Connected ? Ui.Green : st == SourceStatus.NeedsSignIn ? Ui.Amber : Ui.Dim));
            row.Children.Add(texts);
            if (st != SourceStatus.Connected) { var b = Ui.Button("Connect", () => Ui.OpenUrl(ConnectorStatus.ConnectorsUrl)); Grid.SetColumn(b, 1); row.Children.Add(b); }
            p.Children.Add(Ui.CardBox(row));
        }
        var again = Ui.Button(checking ? "Checking…" : "Check again", async () =>
        {
            if (checking) return;
            checking = true; Render();
            await Task.Run(() => host.Engine.CheckAsync());
            checking = false; if (step == 2) Render();
        });
        again.IsEnabled = !checking; again.HorizontalAlignment = HorizontalAlignment.Left;
        p.Children.Add(again);
        var foot = Footer(() => Go(1), "Next", () => Go(3));
        ((StackPanel)foot).Margin = new Thickness(0, 10, 0, 0);
        p.Children.Add(foot);
        return p;
    }

    // 4. phone
    UIElement Step3()
    {
        var p = Frame("On your phone");
        p.Children.Add(Ui.Text("Install the Claude app (App Store or Google Play) and sign in with the same work account. The same connections work there.", 13, false, Ui.Dim));
        var t = Ui.Text("For a morning brief on your phone, create a scheduled task in the Claude app (Cowork) with the prompt below, weekdays at 08:00. Claude notifies your phone when it runs.", 13, false, Ui.Dim);
        t.Margin = new Thickness(0, 10, 0, 10); p.Children.Add(t);
        var prompt = host.Engine.Profiles.Render("phoneBrief", team);
        var box = new TextBox { Text = prompt, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Background = Ui.Card, Foreground = Brushes.White, BorderThickness = new Thickness(0), Padding = new Thickness(10), FontSize = 12, FontFamily = Ui.Font, MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        p.Children.Add(box);
        var copy = Ui.Button("Copy prompt", () => { try { Clipboard.SetText(prompt); message = "Copied."; } catch { message = "Could not copy."; } Render(); });
        copy.Margin = new Thickness(0, 8, 0, 0); copy.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(copy);
        if (message.Length > 0) p.Children.Add(Ui.Text(message, 12, false, Ui.Dim));
        p.Children.Add(Footer(() => Go(2), "Next", () => Go(4)));
        return p;
    }

    // 5. done
    UIElement Step4()
    {
        var p = Frame("All set");
        p.Children.Add(Ui.Text("Dumpcito checks your sources every few minutes during work hours, prepares you for meetings, and answers questions from the panel. It never sends or changes anything on its own.", 13, false, Ui.Dim));
        p.Children.Add(Footer(() => Go(3), "Done", () => { host.SetEnabled(true); Close(); }));
        return p;
    }
}
