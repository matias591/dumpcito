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
    string? prepOpen; bool briefOpen, recapOpen;
    TextBlock? forYou, briefAnchor;

    // Ask state survives refreshes.
    readonly TextBox askBox = new();
    readonly TextBlock progress = Ui.Text("", 12, false, Ui.Dim);
    readonly TextBox answerBox = new();
    readonly StackPanel answerActions = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
    string? lastSession;
    bool followUp, asking;

    public WorkPanel(WorkHost host, string? prepId, bool brief)
    {
        this.host = host; prepOpen = prepId; briefOpen = brief; recapOpen = host.RecapRequested;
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

    public void Expand(string? prepId, bool brief) { prepOpen = prepId; briefOpen = brief; recapOpen = host.RecapRequested; Refresh(); }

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

        // TODAY: next meeting, top open items, brief line.
        var sum = TodayLogic.Summarize(st.Meetings, st.Items, st.Preps.Keys.ToHashSet(), st.Brief, now);
        body.Children.Add(TodayCard(sum, st));
        if (sum.Next == null && prepOpen != null && st.Preps.TryGetValue(prepOpen, out var p2))
        {
            body.Children.Add(Section("PREP"));
            body.Children.Add(Ui.CardBox(PrepView(p2)));
        }

        // FOR YOU
        forYou = Section("FOR YOU");
        body.Children.Add(forYou);
        var items = st.Items.OrderBy(i => i.Urgency == "high" ? 0 : i.Urgency == "normal" ? 1 : 2).ToList();
        if (items.Count == 0) body.Children.Add(Ui.Text(st.LastScanSuccess == null ? "Nothing yet." : "Nothing needs you right now.", 12, false, Ui.Dim));
        foreach (var i in items.Take(12)) body.Children.Add(ItemRow(i));
        if (items.Count > 12) body.Children.Add(Ui.Text($"+{items.Count - 12} more", 11, false, Ui.Grey));

        // Friday recap (visible 72 hours after it was made)
        if (Dumpcito.Core.Work.RecapSchedule.IsVisible(st, DateTimeOffset.Now))
        {
            body.Children.Add(Section("FRIDAY RECAP"));
            var rcol = new StackPanel();
            var rhead = Ui.Text(recapOpen ? "Hide" : FirstLine(st.Recap!) + "  ▸", 12, false, Ui.Dim);
            rhead.Cursor = Cursors.Hand;
            rhead.MouseLeftButtonUp += (_, _) => { recapOpen = !recapOpen; Refresh(); };
            rcol.Children.Add(rhead);
            if (recapOpen) rcol.Children.Add(Ui.Text(st.Recap!, 12, false, Brushes.White));
            body.Children.Add(Ui.CardBox(rcol));
        }

        // Morning brief
        if (!string.IsNullOrWhiteSpace(st.Brief))
        {
            briefAnchor = Section("MORNING BRIEF");
            body.Children.Add(briefAnchor);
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

    UIElement TodayCard(TodaySummary sum, WorkState st)
    {
        var col = new StackPanel();
        col.Children.Add(Ui.Text(sum.Header, 14, true));

        if (sum.Next is { } n)
        {
            var start = n.Meeting.StartTime!.Value;
            var meet = new StackPanel();
            meet.Children.Add(Ui.Text(n.Meeting.Title, 14, true));
            meet.Children.Add(Ui.Text($"{Ui.Clock(start)} · {n.Until}", 12, false, Ui.Dim));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            if (n.CanJoin) row.Children.Add(Ui.Button("Join", () => Ui.OpenUrl(n.Meeting.JoinUrl), primary: true));
            // The panel has no manual prep action, so Prep appears once a prep exists.
            if (n.HasPrep) row.Children.Add(Ui.Button(prepOpen == n.Meeting.Id ? "Hide prep" : "Prep", () => { prepOpen = prepOpen == n.Meeting.Id ? null : n.Meeting.Id; Refresh(); }));
            meet.Children.Add(row);
            if (prepOpen == n.Meeting.Id && st.Preps.TryGetValue(n.Meeting.Id, out var prep)) meet.Children.Add(PrepView(prep));
            var card = Ui.CardBox(meet); card.Margin = new Thickness(0, 10, 0, 6);
            col.Children.Add(card);
        }

        var items = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        if (sum.Empty)
        {
            var empty = new StackPanel { Orientation = Orientation.Horizontal };
            empty.Children.Add(Ui.Dot(false));
            empty.Children.Add(Ui.Text(st.LastScanSuccess == null ? "Nothing yet." : TodayLogic.EmptyText, 12, false, Ui.Dim));
            items.Children.Add(empty);
        }
        else
        {
            foreach (var i in sum.Top) items.Children.Add(ItemRow(i, openLink: true));
            if (sum.More > 0)
            {
                var more = Ui.Text($"{sum.More} more", 12, false, Ui.Dim);
                more.TextDecorations = TextDecorations.Underline; more.Cursor = Cursors.Hand;
                more.MouseLeftButtonUp += (_, _) => forYou?.BringIntoView();
                items.Children.Add(more);
            }
        }
        col.Children.Add(items);

        if (sum.BriefLine.Length > 0)
        {
            var line = Ui.Text("Brief: " + sum.BriefLine, 11, false, Ui.Grey);
            line.Margin = new Thickness(0, 6, 0, 0); line.Cursor = Cursors.Hand;
            line.MouseLeftButtonUp += (_, _) => { briefOpen = true; Refresh(); briefAnchor?.BringIntoView(); };
            col.Children.Add(line);
        }
        col.Margin = new Thickness(0, 0, 0, 4);
        return col;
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

    UIElement ItemRow(WorkItem i, bool openLink = false)
    {
        var text = new StackPanel();
        text.Children.Add(Ui.Text(i.Title, 13, true));
        var meta = string.Join(" · ", new[] { i.From, Ui.SourceName(i.Source), Ui.Ago(i.At) }.Where(x => !string.IsNullOrWhiteSpace(x)));
        text.Children.Add(Ui.Text(meta, 11, false, Ui.Dim));
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Dot(i.IsHigh)); row.Children.Add(text);
        UIElement content = row;
        if (openLink && MeetingPlanner.IsHttps(i.Url))
        {
            var url0 = i.Url;
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(row);
            var open = Ui.Button("Open", () => Ui.OpenUrl(url0)); open.Margin = new Thickness(8, 0, 0, 0); open.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(open, 1); g.Children.Add(open);
            content = g;
        }
        var box = Ui.CardBox(content, 10, new Thickness(12, 8, 12, 8));
        box.Margin = new Thickness(0, 0, 0, 6);
        if (MeetingPlanner.IsHttps(i.Url)) { box.Cursor = Cursors.Hand; var url = i.Url; box.MouseLeftButtonUp += (_, _) => Ui.OpenUrl(url); }
        text.MaxWidth = 270;
        return box;
    }
}
