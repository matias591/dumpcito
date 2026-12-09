using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Dumpcito.Core.Buddy;
using Dumpcito.Core.Work;

namespace Dumpcito.Linux;

/// Setup: team, Connect Claude, connections, phone, done.
public sealed class SetupWindow : Window
{
    readonly WorkHost host;
    readonly Border page = new();
    readonly DispatcherTimer poll = new() { Interval = TimeSpan.FromSeconds(3) };
    DateTime pollUntil;
    bool pollBusy, checking;
    int step;
    string team;
    string message = "";

    static readonly (string Id, string Name)[] Teams = { ("support", "Support"), ("sales", "Sales"), ("cs", "Customer Success"), ("ops", "Ops"), ("general", "Other") };

    public SetupWindow(WorkHost host)
    {
        this.host = host;
        team = host.Engine.Settings.Team;
        Title = "Dumpcito setup"; Width = 500; SizeToContent = SizeToContent.Height; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen; Background = Ui.Bg; Icon = App.AppIcon;
        Content = page;
        poll.Tick += async (_, _) => await Poll();
        Opened += (_, _) => Render();
        Closed += (_, _) => poll.Stop();
    }

    void Go(int s) { step = s; message = ""; poll.Stop(); Render(); if (s == 1) StartPolling(); }

    StackPanel Frame(string title, string? sub = null)
    {
        var p = new StackPanel { Margin = new Thickness(28, 24) };
        p.Children.Add(Ui.Text($"Step {Math.Min(step + 1, 5)} of 5", 11, false, Ui.Grey));
        var t = Ui.Text(title, 20, true); t.Margin = new Thickness(0, 4, 0, 6); p.Children.Add(t);
        if (sub != null) { var s = Ui.Text(sub, 12, false, Ui.Dim); s.Margin = new Thickness(0, 0, 0, 14); p.Children.Add(s); }
        return p;
    }

    void Render() => page.Child = step switch { 0 => Step0(), 1 => Step1(), 2 => Step2(), 3 => Step3(), _ => Step4() };

    static Control Footer(Action? back, string nextLabel, Action next, bool nextEnabled = true)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
        if (back != null) row.Children.Add(Ui.Button("Back", back));
        var n = Ui.Button(nextLabel, next, primary: true, minWidth: 80); n.IsEnabled = nextEnabled; row.Children.Add(n);
        return row;
    }

    // 1. team
    Control Step0()
    {
        var p = Frame("Your team", "Dumpcito checks Slack, email, your calendar and Salesforce through your own Claude login. Pick the team that fits. You can change it later from the tray menu.");
        var row = new WrapPanel();
        foreach (var (id, name) in Teams)
        {
            var b = Ui.Button(name, () => { team = id; Render(); }, primary: team == id);
            b.Margin = new Thickness(0, 0, 8, 8);
            row.Children.Add(b);
        }
        p.Children.Add(row);
        var orcu = Ui.Text("Meet Orcu, the orca who is Dumpcito's mascot.", 12, false, Ui.Dim); orcu.Margin = new Thickness(0, 10, 0, 4); p.Children.Add(orcu);
        var intro = Ui.Button("Watch Orcu's intro", () => Ui.OpenUrl(BuddySkins.OrcuIntroUrl)); intro.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(intro);
        p.Children.Add(Footer(null, "Next", () => { host.SetTeam(team); Go(1); }));
        return p;
    }

    // 2. Connect Claude
    Control Step1()
    {
        var e = host.Engine;
        var p = Frame("Connect Claude", "Dumpcito uses the Claude app on this computer, signed in with your work account. It stores no passwords.");
        var signedIn = e.Auth is { SignedIn: true };
        string status; Action? action = null; string label = "";
        if (e.ClaudePath == null)
        {
            status = "Claude is not installed on this computer."; label = "Install Claude";
            action = () => { Launch(TerminalLauncher.LinuxInstallCommand, "Finish the install there; this page updates by itself."); };
        }
        else if (!signedIn)
        {
            status = "Claude is installed. Sign in with your work account."; label = "Sign in";
            action = () => { Launch(TerminalLauncher.LinuxSignInCommand(e.ClaudePath!), "Finish signing in there; this page updates by itself."); };
        }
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

    void Launch(string command, string then)
    {
        var ok = TerminalLauncher.OpenLinux(command);
        message = ok ? "A terminal opened. " + then : "No terminal found. Run this in a terminal yourself: " + command;
        StartPolling(); Render();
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
    Control Step2()
    {
        var p = Frame("Your connections", "Dumpcito can only see what is connected in your Claude account (claude.ai > Settings > Connectors).");
        foreach (var s in Enum.GetValues<WorkSource>())
        {
            var st = host.Engine.StatusOf(s);
            var row = new Grid { ColumnDefinitions = { new ColumnDefinition(1, GridUnitType.Star), new ColumnDefinition(GridLength.Auto) } };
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
        foot.Margin = new Thickness(0, 10, 0, 0);
        p.Children.Add(foot);
        return p;
    }

    // 4. phone
    Control Step3()
    {
        var p = Frame("On your phone");
        p.Children.Add(Ui.Text("Install the Claude app (App Store or Google Play) and sign in with the same work account. The same connections work there.", 13, false, Ui.Dim));
        var t = Ui.Text("For a morning brief on your phone, create a scheduled task in the Claude app (Cowork) with the prompt below, weekdays at 08:00. Claude notifies your phone when it runs.", 13, false, Ui.Dim);
        t.Margin = new Thickness(0, 10, 0, 10); p.Children.Add(t);
        var prompt = host.Engine.Profiles.Render("phoneBrief", team);
        var box = new TextBox { Text = prompt, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(10), FontSize = 12, MaxHeight = 150, AcceptsReturn = true };
        box.Classes.Add("field");
        ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        p.Children.Add(box);
        var copy = Ui.Button("Copy prompt", () => { Ui.Copy(this, prompt); message = "Copied."; Render(); });
        copy.Margin = new Thickness(0, 8, 0, 0); copy.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(copy);
        if (message.Length > 0) p.Children.Add(Ui.Text(message, 12, false, Ui.Dim));
        p.Children.Add(Footer(() => Go(2), "Next", () => Go(4)));
        return p;
    }

    // 5. done
    Control Step4()
    {
        var p = Frame("All set");
        p.Children.Add(Ui.Text("Dumpcito checks your sources every few minutes during work hours, prepares you for meetings, and answers questions from the panel. It never sends or changes anything on its own.", 13, false, Ui.Dim));
        p.Children.Add(Footer(() => Go(3), "Done", () => { host.SetEnabled(true); Close(); }));
        return p;
    }
}

/// Minimal OK / Cancel dialog (Avalonia has no built-in message box).
public sealed class ConfirmWindow : Window
{
    public ConfirmWindow(string message, Action onOk)
    {
        Title = "Dumpcito"; Width = 380; SizeToContent = SizeToContent.Height; CanResize = false; Background = Ui.Bg;
        WindowStartupLocation = WindowStartupLocation.CenterScreen; Topmost = true; Icon = App.AppIcon;
        var p = new StackPanel { Margin = new Thickness(24) };
        p.Children.Add(Ui.Text(message, 13));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
        row.Children.Add(Ui.Button("OK", () => { Close(); onOk(); }, primary: true, minWidth: 70));
        row.Children.Add(Ui.Button("Cancel", Close, minWidth: 70));
        p.Children.Add(row);
        Content = p;
    }
}
