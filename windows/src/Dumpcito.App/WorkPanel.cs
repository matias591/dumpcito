using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Dumpcito.Core.Work;

namespace Dumpcito.App;

/// The small dark panel near the tray: next meeting, items for you, morning brief, Ask Claude.
public sealed class WorkPanel : Window
{
    readonly WorkHost host;
    readonly StackPanel body = new();
    readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromSeconds(30) };
    string? prepOpen; bool briefOpen;

    // Ask state survives refreshes.
    readonly TextBox askBox = new();
    readonly TextBlock progress = Ui.Text("", 12, false, Ui.Dim);
    readonly TextBox answerBox = new();
    readonly StackPanel answerActions = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
    string? lastSession;
    bool followUp, asking;

    public WorkPanel(WorkHost host, string? prepId, bool brief)
    {
        this.host = host; prepOpen = prepId; briefOpen = brief;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; Topmost = true; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.Height; Width = 404;
        MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 24);
        FontFamily = Ui.Font;

        BuildAsk();
        if (host.AnswerText != null) { answerBox.Text = host.AnswerText; answerBox.Visibility = Visibility.Visible; answerActions.Visibility = Visibility.Visible; lastSession = host.AnswerSession; }
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body, MaxHeight = MaxHeight - 28 };
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xF4, 0x18, 0x18, 0x1B)), BorderBrush = Ui.Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16), Padding = new Thickness(16), Margin = new Thickness(12), Child = scroll,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 3, Opacity = 0.4 },
        };

        Deactivated += (_, _) => { if (!asking) Close(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => { Refresh(); Reposition(); refresh.Start(); askBox.Focus(); };
        LayoutUpdated += (_, _) => Reposition();
        refresh.Tick += (_, _) => Refresh();
        host.Engine.Changed += OnChanged;
        Closed += (_, _) => { refresh.Stop(); host.Engine.Changed -= OnChanged; };
    }

    void OnChanged() => Dispatcher.BeginInvoke(Refresh);

    void Reposition() => Ui.PlaceBottomRight(this);

    public void Expand(string? prepId, bool brief) { prepOpen = prepId; briefOpen = brief; Refresh(); }

    void BuildAsk()
    {
        askBox.Background = Ui.Card; askBox.Foreground = Brushes.White; askBox.CaretBrush = Brushes.White; askBox.BorderThickness = new Thickness(0);
        askBox.Padding = new Thickness(10, 8, 10, 8); askBox.FontSize = 13; askBox.FontFamily = Ui.Font; askBox.TextWrapping = TextWrapping.Wrap;
        askBox.AcceptsReturn = false; askBox.MaxHeight = 80;
        askBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Ask(); } };

        answerBox.IsReadOnly = true; answerBox.Background = Brushes.Transparent; answerBox.Foreground = Brushes.White; answerBox.BorderThickness = new Thickness(0);
        answerBox.TextWrapping = TextWrapping.Wrap; answerBox.FontSize = 13; answerBox.FontFamily = Ui.Font; answerBox.Visibility = Visibility.Collapsed;
        answerBox.MaxHeight = 260; answerBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;

        answerActions.Children.Add(Ui.Button("Copy", () => { try { Clipboard.SetText(answerBox.Text); } catch { } }));
        answerActions.Children.Add(Ui.Button("Follow up", () => { followUp = true; askBox.Text = ""; Hint(); askBox.Focus(); }));
        answerActions.Children.Add(Ui.Button("Dismiss", () => { answerBox.Text = ""; answerBox.Visibility = Visibility.Collapsed; answerActions.Visibility = Visibility.Collapsed; progress.Text = ""; lastSession = null; host.AnswerText = null; host.AnswerSession = null; followUp = false; Hint(); }));
    }

    void Hint() => askBox.ToolTip = followUp ? "Follow up on the last answer" : null;

    async void Ask()
    {
        var q = askBox.Text.Trim();
        if (q.Length == 0 || asking) return;
        if (!host.Engine.Settings.Enabled || host.Engine.ClaudePath == null) { progress.Text = "Work assistant is not set up. Use Set up… in the tray menu."; return; }
        asking = true; askBox.IsEnabled = false;
        answerBox.Visibility = Visibility.Collapsed; answerActions.Visibility = Visibility.Collapsed;
        progress.Text = "Working…";
        host.SetMood(Dumpcito.Core.Buddy.MoodKind.AskThinking, 0);
        var mood = Dumpcito.Core.Buddy.MoodKind.Error;
        var resume = followUp ? lastSession : null;
        followUp = false;
        try
        {
            var res = await System.Threading.Tasks.Task.Run(() => host.Engine.AskAsync(q, resume, p => Dispatcher.BeginInvoke(() => progress.Text = p)));
            if (res.Ok)
            {
                lastSession = res.SessionId; host.AnswerText = res.Text.Trim(); host.AnswerSession = res.SessionId;
                answerBox.Text = res.Text.Trim(); answerBox.Visibility = Visibility.Visible; answerActions.Visibility = Visibility.Visible;
                progress.Text = "";
                askBox.Text = "";
                mood = Dumpcito.Core.Buddy.MoodKind.AskAnswer;
            }
            else progress.Text = res.TimedOut ? "That took too long. Try a narrower question." : "Could not answer: " + res.Error;
        }
        catch (Exception e) { progress.Text = "Could not answer: " + e.Message; }
        finally { asking = false; askBox.IsEnabled = true; askBox.Focus(); host.SetMood(mood, 6); }
    }

    public void Refresh()
    {
        var e = host.Engine;
        var st = e.Snapshot();
        var now = DateTimeOffset.Now;
        // Detach the persistent ask controls before rebuilding.
        foreach (var c in new UIElement[] { askBox, progress, answerBox, answerActions })
            if (VisualTreeHelper.GetParent(c) is Panel p) p.Children.Remove(c);
        body.Children.Clear();

        var title = new Grid();
        title.Children.Add(Ui.Text("Dumpcito", 15, true));
        var status = Ui.Text(e.ScanRunning ? "Checking…" : st.LastScanSuccess != null ? "Checked " + Ui.Ago(st.LastScanSuccess) + " ago" : "", 11, false, Ui.Grey);
        status.HorizontalAlignment = HorizontalAlignment.Right; status.VerticalAlignment = VerticalAlignment.Center;
        title.Children.Add(status);
        title.Margin = new Thickness(0, 0, 0, 12);
        body.Children.Add(title);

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
            head.Cursor = Cursors.Hand;
            head.MouseLeftButtonUp += (_, _) => { briefOpen = !briefOpen; Refresh(); };
            col.Children.Add(head);
            if (briefOpen) col.Children.Add(Ui.Text(st.Brief, 12, false, Brushes.White));
            body.Children.Add(Ui.CardBox(col));
        }

        // Ask
        body.Children.Add(Section("ASK CLAUDE"));
        var ex = e.Profiles.Team(e.Settings.Team).Examples.FirstOrDefault();
        var askRow = new Grid();
        askRow.ColumnDefinitions.Add(new ColumnDefinition());
        askRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        askRow.Children.Add(askBox);
        var go = Ui.Button("Ask", Ask, primary: true); go.Margin = new Thickness(8, 0, 0, 0); go.VerticalAlignment = VerticalAlignment.Stretch;
        Grid.SetColumn(go, 1); askRow.Children.Add(go);
        body.Children.Add(askRow);
        if (ex != null && string.IsNullOrEmpty(askBox.Text)) body.Children.Add(Ui.Text("e.g. " + ex, 11, false, Ui.Grey));
        body.Children.Add(progress);
        progress.Margin = new Thickness(0, 6, 0, 0);
        body.Children.Add(answerBox);
        body.Children.Add(answerActions);
    }

    static string FirstLine(string t) => t.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";

    static TextBlock Section(string t) { var x = Ui.Text(t, 10, true, Ui.Grey); x.Margin = new Thickness(0, 12, 0, 6); return x; }

    UIElement PrepView(PrepEntry p)
    {
        var col = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        col.Children.Add(Ui.Text(p.Brief, 12));
        foreach (var l in p.Links.Where(l => MeetingPlanner.IsHttps(l.Url)))
        {
            var t = Ui.Text(l.Title.Length > 0 ? l.Title : l.Url, 12, false, Ui.Dim);
            t.TextDecorations = TextDecorations.Underline; t.Cursor = Cursors.Hand; t.Margin = new Thickness(0, 4, 0, 0);
            var url = l.Url; t.MouseLeftButtonUp += (_, _) => Ui.OpenUrl(url);
            col.Children.Add(t);
        }
        return col;
    }

    UIElement ItemRow(WorkItem i)
    {
        var text = new StackPanel();
        text.Children.Add(Ui.Text(i.Title, 13, true));
        var meta = string.Join(" · ", new[] { i.From, Ui.SourceName(i.Source), Ui.Ago(i.At) }.Where(x => !string.IsNullOrWhiteSpace(x)));
        text.Children.Add(Ui.Text(meta, 11, false, Ui.Dim));
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Dot(i.IsHigh)); row.Children.Add(text);
        var box = Ui.CardBox(row, 10, new Thickness(12, 8, 12, 8));
        box.Margin = new Thickness(0, 0, 0, 6);
        if (MeetingPlanner.IsHttps(i.Url)) { box.Cursor = Cursors.Hand; var url = i.Url; box.MouseLeftButtonUp += (_, _) => Ui.OpenUrl(url); }
        text.MaxWidth = 330;
        return box;
    }
}
