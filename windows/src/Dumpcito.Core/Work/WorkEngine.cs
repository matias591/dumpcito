using System.Globalization;
using System.Text.Json;

namespace Dumpcito.Core.Work;

public enum AlertKind { Item, Digest, Brief, MeetingNudge, PrepReady, Recap }

public sealed record WorkAlert(AlertKind Kind, WorkItem? Item = null, WorkMeeting? Meeting = null, int Count = 0, string? Text = null);

/// Orchestrates scan, prep, ask and the quick check. Shared by the app and the `--work-run` debug command.
public sealed class WorkEngine
{
    public WorkStore Store { get; }
    public string ExePath { get; }
    public WorkProfiles Profiles { get; private set; }
    public WorkSettings Settings { get; private set; }
    public string? ClaudePath { get; private set; }
    public AuthStatus? Auth { get; private set; }

    public event Action<WorkAlert>? Alert;
    public event Action? Changed;

    readonly SemaphoreSlim scanGate = new(1, 1);
    DateTimeOffset authChecked = DateTimeOffset.MinValue;
    string? scanSchema, prepSchema, recapSchema;
    int recapQueued;

    public bool ScanRunning { get; private set; }
    public bool CheckRunning { get; private set; }
    public Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.Now;

    public WorkEngine(WorkStore store, string exePath)
    {
        Store = store; ExePath = exePath;
        Settings = store.LoadSettings();
        Profiles = WorkProfiles.Load(store.ProfilesPath);
    }

    public void Initialize()
    {
        try { Store.WriteGuardFiles(ExePath); } catch { }
        Profiles = WorkProfiles.Load(Store.ProfilesPath);
        LocateClaude(false);
    }

    public void SaveSettings() { Store.SaveSettings(Settings); Changed?.Invoke(); }

    public string? LocateClaude(bool allowLookup)
    {
        ClaudePath = ClaudeLocator.FindDefault(allowLookup) ?? ClaudePath;
        if (ClaudePath != null && !File.Exists(ClaudePath)) ClaudePath = null;
        return ClaudePath;
    }

    public async Task<AuthStatus> RefreshAuthAsync()
    {
        if (ClaudePath == null) { Auth = AuthStatus.NotSignedIn; return Auth; }
        var (exit, output) = await ClaudeRunner.CaptureAsync(ClaudePath, new[] { "auth", "status", "--json" }, TimeSpan.FromSeconds(30));
        Auth = AuthStatus.Parse(exit, output);
        authChecked = Clock();
        Changed?.Invoke();
        return Auth;
    }

    public WorkState Snapshot() => JsonSerializer.Deserialize<WorkState>(JsonSerializer.Serialize(Store.LoadState(), WorkJson.Options), WorkJson.Options) ?? new WorkState();

    public SourceStatus StatusOf(WorkSource s) => ConnectorStatus.StatusOf(Store.LoadState(), s, Clock());

    static string Today(DateTimeOffset now) => now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // ---- running ----

    async Task<RunResult> RunAsync(string kind, string model, string prompt, string mode, string? schema, string? resume, TimeSpan timeout, Action<string>? progress)
    {
        if (ClaudePath == null) return new RunResult { Error = "Claude is not installed" };
        var req = new RunRequest(ClaudePath, model, Store.GuardPath(mode), Store.RunDir, prompt, timeout, schema, resume);
        var res = await ClaudeRunner.RunAsync(req, progress);
        Store.AppendLog(kind, model, res.DurationMs, res.Ok, res.Error, res.Denials);
        try { Store.Update(st => { ConnectorStatus.Record(st, res.Servers, Clock()); return 0; }); } catch { }
        return res;
    }

    string Schema(ref string? cache, string name) => cache ??= WorkProfiles.Resource(name);

    Dictionary<string, string> BaseVars(DateTimeOffset now) => new() { ["now"] = WorkProfiles.Iso(now), ["timezone"] = WorkProfiles.TimezoneId() };

    /// Real connector health from `claude mcp list` (about 15 s, no model call). False when it gave no usable answer.
    async Task<bool> RefreshConnectorsAsync()
    {
        if (ClaudePath == null) return false;
        var (exit, output) = await ClaudeRunner.CaptureAsync(ClaudePath, new[] { "mcp", "list" }, TimeSpan.FromSeconds(90));
        var servers = McpListParser.Parse(output);
        if (exit != 0 || servers.Count == 0) return false;
        try { Store.Update(st => { ConnectorStatus.Record(st, servers, Clock(), authoritative: true); return 0; }); } catch { return false; }
        return true;
    }

    /// Connector check: `claude mcp list`; if that gives nothing usable, a tiny Haiku run ("Reply with OK.") and the servers it reports.
    public async Task<RunResult> CheckAsync()
    {
        CheckRunning = true; Changed?.Invoke();
        try
        {
            if (await RefreshConnectorsAsync()) return new RunResult { Ok = true };
            return await RunAsync("check", Settings.Models.Scan, "Reply with OK.", "read", null, null, TimeSpan.FromSeconds(120), null);
        }
        finally { CheckRunning = false; Changed?.Invoke(); }
    }

    public async Task<RunResult> AskAsync(string question, string? resumeSession, Action<string>? progress)
    {
        var vars = BaseVars(Clock()); vars["question"] = question;
        var prompt = resumeSession == null ? Profiles.Render("ask", Settings.Team, vars) : question;
        return await RunAsync("ask", Settings.Models.Ask, prompt, "draft", null, resumeSession, TimeSpan.FromSeconds(300), progress);
    }

    public async Task<RunResult?> ScanAsync(bool force)
    {
        await scanGate.WaitAsync();
        try
        {
            var now = Clock();
            if (ClaudePath == null) return null;
            if (!force && !(Settings.Enabled && WorkSchedule.IsActive(Settings, now.LocalDateTime) && WorkSchedule.IsDue(Store.LoadState(), Settings, now))) return null;
            ScanRunning = true; Changed?.Invoke();

            var state = Store.LoadState();
            var vars = BaseVars(now);
            vars["since"] = WorkProfiles.Iso(WorkSchedule.SinceFor(state, now));
            vars["until"] = WorkProfiles.Iso(now.AddHours(12));
            vars["briefInstruction"] = Profiles.Render(state.BriefDate == Today(now) ? "briefOff" : "briefOn", Settings.Team, vars);
            var prompt = Profiles.Render("scan", Settings.Team, vars);

            Store.Update(st => { st.LastScanAttempt = WorkProfiles.Iso(now); return 0; });
            var res = await RunAsync("scan", Settings.Models.Scan, prompt, "read", Schema(ref scanSchema, "work.scan.schema.json"), null, TimeSpan.FromSeconds(240), null);

            ScanResult? scan = null;
            if (res.Ok && res.Structured is { } so)
            {
                try { scan = JsonSerializer.Deserialize<ScanResult>(so.GetRawText(), WorkJson.Options); } catch { }
            }
            var done = Clock();
            if (scan == null)
            {
                Store.Update(st => { st.Failures++; return 0; });
                return res;
            }

            var alerts = new List<WorkAlert>();
            Store.Update(st =>
            {
                st.Failures = 0;
                st.LastScanSuccess = WorkProfiles.Iso(done);
                st.Items = scan.Items.Where(i => !string.IsNullOrEmpty(i.Id)).ToList();
                st.Meetings = scan.Meetings.Where(m => m.StartTime != null && !string.IsNullOrEmpty(m.Id)).ToList();
                st.Unavailable = scan.Unavailable;
                var firstEver = !st.ScanProcessed;
                if (!string.IsNullOrWhiteSpace(scan.Brief))
                {
                    st.Brief = scan.Brief.Trim(); st.BriefDate = Today(done);
                    if (!firstEver) alerts.Add(new WorkAlert(AlertKind.Brief, Text: st.Brief));
                }
                var plan = AlertEngine.Process(st, st.Items, done);
                if (plan.Digest is { } n) alerts.Insert(0, new WorkAlert(AlertKind.Digest, Count: n));
                foreach (var it in plan.Alerts) alerts.Insert(alerts.Count(a => a.Kind == AlertKind.Item), new WorkAlert(AlertKind.Item, Item: it));
                return 0;
            });
            Changed?.Invoke();
            foreach (var a in alerts) Alert?.Invoke(a);
            // A run only sees connector status at its start; confirm anything not connected with a real health check.
            if (Enum.GetValues<WorkSource>().Any(src => StatusOf(src) != SourceStatus.Connected)) { await RefreshConnectorsAsync(); Changed?.Invoke(); }
            return res;
        }
        finally { ScanRunning = false; scanGate.Release(); Changed?.Invoke(); }
    }

    public async Task PrepAsync(WorkMeeting m)
    {
        await scanGate.WaitAsync();
        try
        {
            if (ClaudePath == null) return;
            var now = Clock();
            var vars = BaseVars(now);
            vars["start"] = m.StartTime is { } s ? WorkProfiles.Iso(s) : m.Start;
            vars["title"] = m.Title; vars["meetingId"] = m.Id; vars["attendees"] = string.Join(", ", m.Attendees);
            var res = await RunAsync("prep", Settings.Models.Prep, Profiles.Render("prep", Settings.Team, vars), "read", Schema(ref prepSchema, "work.prep.schema.json"), null, TimeSpan.FromSeconds(300), null);
            if (!res.Ok || res.Structured is not { } so) return;
            PrepResult? prep = null;
            try { prep = JsonSerializer.Deserialize<PrepResult>(so.GetRawText(), WorkJson.Options); } catch { }
            if (prep == null) return;
            Store.Update(st => { st.Preps[m.Id] = new PrepEntry { Brief = prep.Brief, Links = prep.Links, End = m.End }; return 0; });
            Changed?.Invoke();
            Alert?.Invoke(new WorkAlert(AlertKind.PrepReady, Meeting: m));
        }
        finally { scanGate.Release(); }
    }

    // ---- Friday recap ----

    /// Spec: "Friday recap". True when the weekly recap should run now.
    public bool RecapDue(DateTimeOffset now, TimeZoneInfo? tz = null)
    {
        var st = Store.LoadState();
        return RecapSchedule.IsDue(Settings.Enabled, now, WorkMeeting.Parse(st.LastScanSuccess), st.RecapWeek, WorkMeeting.Parse(st.LastRecapAttempt), tz);
    }

    /// One extra read-only Sonnet run that writes "what I handled this week". Stored next to the brief; shows an alert when ready.
    public async Task<bool> RecapAsync()
    {
        await scanGate.WaitAsync();
        try
        {
            var now = Clock();
            if (ClaudePath == null || !RecapDue(now)) return false;   // re-checked inside the gate: a second caller must not run it again
            var state = Store.LoadState();
            Store.Update(st => { st.LastRecapAttempt = WorkProfiles.Iso(now); return 0; });
            if (!Profiles.Templates.TryGetValue("recap", out var tpl) || string.IsNullOrEmpty(tpl)) return false;
            var vars = BaseVars(now);
            vars["weekStart"] = WorkProfiles.Iso(RecapSchedule.WeekStart(now));
            vars["openItems"] = RecapSchedule.OpenItemsText(state.Items);
            var res = await RunAsync("recap", Settings.Models.Recap, Profiles.Render("recap", Settings.Team, vars), "read", Schema(ref recapSchema, "work.recap.schema.json"), null, TimeSpan.FromSeconds(300), null);
            if (!res.Ok || res.Structured is not { } so) return false;
            RecapResult? r = null;
            try { r = JsonSerializer.Deserialize<RecapResult>(so.GetRawText(), WorkJson.Options); } catch { }
            var text = RecapSchedule.Clean(r?.Recap);
            if (text.Length == 0) return false;
            var done = Clock();
            Store.Update(st => { st.Recap = text; st.RecapWeek = RecapSchedule.WeekKey(done); st.RecapAt = WorkProfiles.Iso(done); return 0; });
            Changed?.Invoke();
            Alert?.Invoke(new WorkAlert(AlertKind.Recap, Text: text));
            return true;
        }
        finally { scanGate.Release(); }
    }

    // ---- scheduler tick (every 30 s, no Claude call unless a scan or prep is due) ----

    public void Tick()
    {
        try { TickCore(); } catch { }
    }

    void TickCore()
    {
        if (!Settings.Enabled) return;
        var now = Clock();
        if (ClaudePath == null) { LocateClaude(false); if (ClaudePath == null) return; }

        MeetingTick(now);

        if (scanGate.CurrentCount == 0) return;
        if (RecapDue(now) && Interlocked.Exchange(ref recapQueued, 1) == 0)
            _ = Task.Run(async () =>
            {
                try
                {
                    if (Auth == null || !Auth.SignedIn || now - authChecked > TimeSpan.FromMinutes(10)) await RefreshAuthAsync();
                    if (Auth is { SignedIn: true }) await RecapAsync();
                }
                finally { Interlocked.Exchange(ref recapQueued, 0); }
            });
        var state = Store.LoadState();
        if (!WorkSchedule.IsActive(Settings, now.LocalDateTime) || !WorkSchedule.IsDue(state, Settings, now)) return;
        _ = Task.Run(async () =>
        {
            if (Auth == null || !Auth.SignedIn || now - authChecked > TimeSpan.FromMinutes(10)) await RefreshAuthAsync();
            if (Auth is { SignedIn: true }) await ScanAsync(false);
        });
    }

    void MeetingTick(DateTimeOffset now)
    {
        var toPrep = new List<WorkMeeting>();
        var alerts = new List<WorkAlert>();
        Store.Update(st =>
        {
            foreach (var m in st.Meetings)
            {
                var d = MeetingPlanner.Evaluate(m, now, Settings, st.Nudged.ContainsKey(m.Id), st.PrepAttempted.ContainsKey(m.Id));
                var stamp = WorkProfiles.Iso(now);
                if (d.Nudge) { st.Nudged[m.Id] = stamp; alerts.Add(new WorkAlert(AlertKind.MeetingNudge, Meeting: m)); }
                if (d.Prep) { st.PrepAttempted[m.Id] = stamp; toPrep.Add(m); }
            }
            // Privacy: drop preps (and their bookkeeping) for meetings that ended more than a day ago.
            foreach (var k in st.Preps.Where(p => WorkMeeting.Parse(p.Value.End) is { } e && now - e > TimeSpan.FromDays(1)).Select(p => p.Key).ToList()) st.Preps.Remove(k);
            foreach (var d in new[] { st.Nudged, st.PrepAttempted })
                foreach (var k in d.Where(p => DateTimeOffset.TryParse(p.Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) && now - t > TimeSpan.FromDays(3)).Select(p => p.Key).ToList()) d.Remove(k);
            return 0;
        });
        foreach (var a in alerts) Alert?.Invoke(a);
        foreach (var m in toPrep) _ = Task.Run(() => PrepAsync(m));
    }

    public void ClearData()
    {
        Store.ClearData();
        Changed?.Invoke();
    }
}
