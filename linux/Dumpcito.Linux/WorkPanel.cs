using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Dumpcito.Core.Work;

namespace Dumpcito.Linux;

/// The small dark panel: next meeting, items for you, morning brief, Ask Claude.
public sealed class WorkPanel : Window
{
    const double PanelWidth = 404;
    readonly WorkHost host;
    readonly StackPanel body = new();
    readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromSeconds(30) };
    readonly TextBlock status = Ui.Text("", 11, false, Ui.Grey);
    string? prepOpen; bool briefOpen;

    // The ask area is built once so refreshes never steal focus from the box.
    readonly TextBox askBox = new();
    readonly TextBlock example = Ui.Text("", 11, false, Ui.Grey);
    readonly TextBlock progress = Ui.Text("", 12, false, Ui.Dim);
    readonly TextBox answerBox = new();
    readonly StackPanel answerActions = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), IsVisible = false };
    string? lastSession;
    bool followUp, asking;

    public WorkPanel(WorkHost host, string? prepId, bool brief)
    {
        this.host = host; prepOpen = prepId; briefOpen = brief;
        SystemDecorations = SystemDecorations.None; ShowInTaskbar = false; Topmost = true; CanResize = false;
        SizeToContent = SizeToContent.Height; Width = PanelWidth; Background = Ui.Bg; Title = "Dumpcito";
        Icon = App.AppIcon;

        var title = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        title.Children.Add(Ui.Text("Dumpcito", 15, true));
        status.HorizontalAlignment = HorizontalAlignment.Right; status.VerticalAlignment = VerticalAlignment.Center;
        title.Children.Add(status);

        var outer = new StackPanel();
        outer.Children.Add(title);
        outer.Children.Add(body);
        outer.Children.Add(BuildAsk());

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = outer };
        Content = new Border
        {
            Background = Ui.Bg, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16),
            Padding = new Thickness(16), Child = scroll,
        };

        if (host.AnswerText != null) { answerBox.Text = host.AnswerText; answerBox.IsVisible = true; answerActions.IsVisible = true; lastSession = host.AnswerSession; }

        Deactivated += (_, _) => { if (!asking) Close(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Opened += (_, _) =>
        {
            MaxHeight = Math.Max(300, Ui.WorkAreaHeight(this) - 24);
            Position = Ui.TopRight(this, PanelWidth);
            Refresh(); refresh.Start(); askBox.Focus();
        };
        refresh.Tick += (_, _) => Refresh();
        host.Engine.Changed += OnChanged;
        Closed += (_, _) => { refresh.Stop(); host.Engine.Changed -= OnChanged; };
    }

    void OnChanged() => Dispatcher.UIThread.Post(Refresh);

    public void Expand(string? prepId, bool brief) { prepOpen = prepId; briefOpen = brief; Refresh(); }

    Control BuildAsk()
    {
        var col = new StackPanel();
        col.Children.Add(Section("ASK CLAUDE"));

        askBox.Classes.Add("field");
        askBox.Padding = new Thickness(10, 8); askBox.FontSize = 13; askBox.TextWrapping = TextWrapping.Wrap; askBox.AcceptsReturn = false; askBox.MaxHeight = 80;
        askBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Ask(); } };

        answerBox.Classes.Add("field");
        answerBox.IsReadOnly = true; answerBox.Background = Brushes.Transparent; answerBox.TextWrapping = TextWrapping.Wrap; answerBox.FontSize = 13;
        answerBox.IsVisible = false; answerBox.MaxHeight = 260; answerBox.AcceptsReturn = true;
        ScrollViewer.SetVerticalScrollBarVisibility(answerBox, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);

        answerActions.Children.Add(Ui.Button("Copy", () => Ui.Copy(this, answerBox.Text ?? "")));
        answerActions.Children.Add(Ui.Button("Follow up", () => { followUp = true; askBox.Text = ""; ToolTip.SetTip(askBox, "Follow up on the last answer"); askBox.Focus(); }));
        answerActions.Children.Add(Ui.Button("Dismiss", () =>
        {
            answerBox.Text = ""; answerBox.IsVisible = false; answerActions.IsVisible = false; progress.Text = "";
            lastSession = null; host.AnswerText = null; host.AnswerSession = null; followUp = false; ToolTip.SetTip(askBox, null);
        }));

        var askRow = new Grid { ColumnDefinitions = { new ColumnDefinition(1, GridUnitType.Star), new ColumnDefinition(GridLength.Auto) } };
        askRow.Children.Add(askBox);
        var go = Ui.Button("Ask", Ask, primary: true);
        go.Margin = new Thickness(8, 0, 0, 0); go.VerticalAlignment = VerticalAlignment.Stretch; go.VerticalContentAlignment = VerticalAlignment.Center;
        Grid.SetColumn(go, 1); askRow.Children.Add(go);
        col.Children.Add(askRow);
        col.Children.Add(example);
        progress.Margin = new Thickness(0, 6, 0, 0);
        col.Children.Add(progress);
        col.Children.Add(answerBox);
        col.Children.Add(answerActions);
        return col;
    }

    async void Ask()
    {
        var q = (askBox.Text ?? "").Trim();
        if (q.Length == 0 || asking) return;
        if (!host.Engine.Settings.Enabled || host.Engine.ClaudePath == null) { progress.Text = "Work assistant is not set up. Use Set up… in the tray menu."; return; }
        asking = true; askBox.IsEnabled = false;
        answerBox.IsVisible = false; answerActions.IsVisible = false;
        progress.Text = "Working…";
        App.Mood.Set(Dumpcito.Core.Buddy.MoodKind.AskThinking, 300);
        var resume = followUp ? lastSession : null;
        followUp = false; ToolTip.SetTip(askBox, null);
        try
        {
            var res = await System.Threading.Tasks.Task.Run(() => host.Engine.AskAsync(q, resume, p => Dispatcher.UIThread.Post(() => progress.Text = p)));
            if (res.Ok)
            {
                lastSession = res.SessionId; host.AnswerText = res.Text.Trim(); host.AnswerSession = res.SessionId;
                answerBox.Text = res.Text.Trim(); answerBox.IsVisible = true; answerActions.IsVisible = true;
                progress.Text = ""; askBox.Text = "";
                App.Mood.Set(Dumpcito.Core.Buddy.MoodKind.AskAnswer, 6);
            }
            else { App.Mood.Clear(); progress.Text = res.TimedOut ? "That took too long. Try a narrower question." : "Could not answer: " + res.Error; }
        }
        catch (Exception e) { App.Mood.Clear(); progress.Text = "Could not answer: " + e.Message; }
        finally { asking = false; askBox.IsEnabled = true; askBox.Focus(); }
    }

    public void Refresh()
    {
        var e = host.Engine;
        var st = e.Snapshot();
        var now = DateTimeOffset.Now;
        body.Children.Clear();

        status.Text = e.ScanRunning ? "Checking…" : st.LastScanSuccess != null ? "Checked " + Ui.Ago(st.LastScanSuccess) + " ago" : "";
        var ex = e.Profiles.Team(e.Settings.Team).Examples.FirstOrDefault();
        example.Text = ex != null && string.IsNullOrEmpty(askBox.Text) ? "e.g. " + ex : "";
        example.IsVisible = example.Text.Length > 0;

        if (!e.Settings.Enabled) body.Children.Add(Ui.Text("Work assistant is off. Turn it on from the tray menu.", 12, false, Ui.Dim));

        // NEXT
        var next = st.Meetings.Where(m => m.EndTime is { } end && end > now && m.StartTime != null).OrderBy(m => m.StartTime).FirstOrDefault();
        if (next != null)
        {
            body.Children.Add(Section("NEXT"));
            var col = new StackPanel();
            var start = next.StartTime!.Value;
            var mins = (start - now).TotalMinutes;
            col.Children.Add(Ui.Text(next.Title, 14, true));
            col.Children.Add(Ui.Text(mins > 0 ? $"{Ui.Clock(start)} · in {(mins < 60 ? $"{(int)Math.Ceiling(mins)} min" : $"{(int)(mins / 60)} h {(int)(mins % 60)} min")}" : $"{Ui.Clock(start)} · now", 12, false, Ui.Dim));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            if (MeetingPlanner.IsHttps(next.JoinUrl)) row.Children.Add(Ui.Button("Join", () => Ui.OpenUrl(next.JoinUrl), primary: true));
            if (st.Preps.ContainsKey(next.Id)) row.Children.Add(Ui.Button(prepOpen == next.Id ? "Hide prep" : "Prep", () => { prepOpen = prepOpen == next.Id ? null : next.Id; Refresh(); }));
            col.Children.Add(row);
            if (prepOpen == next.Id && st.Preps.TryGetValue(next.Id, out var prep)) col.Children.Add(PrepView(prep));
            body.Children.Add(Ui.CardBox(col));
        }
        else if (prepOpen != null && st.Preps.TryGetValue(prepOpen, out var p2))
        {
            body.Children.Add(Section("PREP"));
            body.Children.Add(Ui.CardBox(PrepView(p2)));
        }

        // FOR YOU
        body.Children.Add(Section("FOR YOU"));
        var items = st.Items.OrderBy(i => i.Urgency == "high" ? 0 : i.Urgency == "normal" ? 1 : 2).ToList();
        if (items.Count == 0) body.Children.Add(Ui.Text(st.LastScanSuccess == null ? "Nothing yet." : "Nothing needs you right now.", 12, false, Ui.Dim));
        foreach (var i in items.Take(12)) body.Children.Add(ItemRow(i));
        if (items.Count > 12) body.Children.Add(Ui.Text($"+{items.Count - 12} more", 11, false, Ui.Grey));

        // Morning brief
        if (!string.IsNullOrWhiteSpace(st.Brief))
        {
            body.Children.Add(Section("MORNING BRIEF"));
            var col = new StackPanel();
            var head = Ui.Text(briefOpen ? "Hide" : FirstLine(st.Brief) + "  ▸", 12, false, Ui.Dim);
            head.Cursor = Ui.Hand;
            head.PointerReleased += (_, _) => { briefOpen = !briefOpen; Refresh(); };
            col.Children.Add(head);
            if (briefOpen) col.Children.Add(Ui.Text(st.Brief, 12, false, Ui.White));
            body.Children.Add(Ui.CardBox(col));
        }
    }

    static string FirstLine(string t) => t.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";

    static TextBlock Section(string t) { var x = Ui.Text(t, 10, true, Ui.Grey); x.Margin = new Thickness(0, 12, 0, 6); return x; }

    static Control PrepView(PrepEntry p)
    {
        var col = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        col.Children.Add(Ui.Text(p.Brief, 12));
        foreach (var l in p.Links.Where(l => MeetingPlanner.IsHttps(l.Url)))
        {
            var t = Ui.Text(l.Title.Length > 0 ? l.Title : l.Url, 12, false, Ui.Dim);
            t.TextDecorations = TextDecorations.Underline; t.Cursor = Ui.Hand; t.Margin = new Thickness(0, 4, 0, 0);
            var url = l.Url; t.PointerReleased += (_, _) => Ui.OpenUrl(url);
            col.Children.Add(t);
        }
        return col;
    }

    static Control ItemRow(WorkItem i)
    {
        var text = new StackPanel { MaxWidth = 330 };
        text.Children.Add(Ui.Text(i.Title, 13, true));
        var meta = string.Join(" · ", new[] { i.From, Ui.SourceName(i.Source), Ui.Ago(i.At) }.Where(x => !string.IsNullOrWhiteSpace(x)));
        text.Children.Add(Ui.Text(meta, 11, false, Ui.Dim));
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Dot(i.IsHigh)); row.Children.Add(text);
        var box = Ui.CardBox(row, 10, new Thickness(12, 8, 12, 8));
        box.Margin = new Thickness(0, 0, 0, 6);
        if (MeetingPlanner.IsHttps(i.Url)) { box.Cursor = Ui.Hand; var url = i.Url; box.PointerReleased += (_, _) => Ui.OpenUrl(url); }
        return box;
    }
}
