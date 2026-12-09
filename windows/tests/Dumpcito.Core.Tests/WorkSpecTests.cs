using System.Text.Json;
using Dumpcito.Core.Work;
using Xunit;

namespace Dumpcito.Core.Tests;

static class SpecDir
{
    public static string Find()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null)
        {
            var p = Path.Combine(d.FullName, "spec", "work");
            if (File.Exists(Path.Combine(p, "profiles.json"))) return p;
            d = d.Parent;
        }
        throw new DirectoryNotFoundException("spec/work not found above " + AppContext.BaseDirectory);
    }
    public static JsonElement Load(string file) => JsonDocument.Parse(File.ReadAllText(Path.Combine(Find(), file))).RootElement.Clone();
}

public class ToolGuardTests
{
    public static IEnumerable<object[]> Cases() =>
        SpecDir.Load("tool-guard-cases.json").GetProperty("cases").EnumerateArray()
            .Select(c => new object[] { c.GetProperty("tool").GetString()!, c.GetProperty("mode").GetString()!, c.GetProperty("expected").GetString()! });

    [Theory, MemberData(nameof(Cases))]
    public void MatchesVector(string tool, string mode, string expected) =>
        Assert.Equal(expected == "allow", ToolGuard.Classify(tool, mode));

    [Fact]
    public void HandleEmitsOneLineAndDeniesBadInput()
    {
        var allow = ToolGuard.Handle("{\"tool_name\":\"mcp__claude_ai_Slack__slack_read_channel\"}", "read");
        Assert.DoesNotContain('\n', allow);
        using var d = JsonDocument.Parse(allow);
        Assert.Equal("allow", d.RootElement.GetProperty("hookSpecificOutput").GetProperty("permissionDecision").GetString());
        Assert.Equal("PreToolUse", d.RootElement.GetProperty("hookSpecificOutput").GetProperty("hookEventName").GetString());
        foreach (var bad in new[] { "", "not json", "{}", "{\"tool_name\":5}", "[]" })
            Assert.Contains("\"deny\"", ToolGuard.Handle(bad, "read"));
        Assert.Contains("\"deny\"", ToolGuard.Handle("{\"tool_name\":\"Bash\"}", "draft"));
    }

    [Fact]
    public void GuardSettingsShape()
    {
        using var d = JsonDocument.Parse(ToolGuard.SettingsJson(@"C:\Users\A B\AppData\Local\Dumpcito\Dumpcito.exe", "draft"));
        var h = d.RootElement.GetProperty("hooks").GetProperty("PreToolUse")[0];
        Assert.Equal("*", h.GetProperty("matcher").GetString());
        var hook = h.GetProperty("hooks")[0];
        Assert.Equal("command", hook.GetProperty("type").GetString());
        Assert.Equal(@"C:\Users\A B\AppData\Local\Dumpcito\Dumpcito.exe", hook.GetProperty("command").GetString());
        Assert.Equal(new[] { "--tool-guard", "draft" }, hook.GetProperty("args").EnumerateArray().Select(x => x.GetString()).ToArray());
        Assert.Equal(10, hook.GetProperty("timeout").GetInt32());
        Assert.Equal("block", hook.GetProperty("onFailure").GetString());
    }
}

public class RenderTests
{
    public static IEnumerable<object[]> Cases() =>
        Enumerable.Range(0, SpecDir.Load("render-cases.json").GetProperty("cases").GetArrayLength()).Select(i => new object[] { i });

    [Theory, MemberData(nameof(Cases))]
    public void ByteExact(int index)
    {
        var c = SpecDir.Load("render-cases.json").GetProperty("cases")[index];
        var vars = c.GetProperty("vars").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
        var actual = WorkProfiles.Bundled().Render(c.GetProperty("template").GetString()!, c.GetProperty("team").GetString()!, vars);
        Assert.Equal(c.GetProperty("expected").GetString(), actual);
    }

    [Fact]
    public void ReplacementValuesAreNotRescanned()
    {
        var r = WorkProfiles.Bundled().Render("ask", "general", new Dictionary<string, string> { ["now"] = "N", ["timezone"] = "Z", ["question"] = "what is {{now}}?" });
        Assert.Contains("what is {{now}}?", r);
    }

    [Fact]
    public void OverrideIgnoredWhenVersionWrong()
    {
        var f = Path.GetTempFileName();
        try { File.WriteAllText(f, "{\"version\":2,\"templates\":{\"x\":\"y\"},\"teams\":[]}"); Assert.True(WorkProfiles.Load(f).Templates.ContainsKey("scan")); }
        finally { File.Delete(f); }
    }

    [Fact]
    public void IsoFormatsOffset() =>
        Assert.Equal("2026-12-01T09:00:00+02:00", WorkProfiles.Iso(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(2))));
}

public class AlertTests
{
    public static IEnumerable<object[]> Scenarios() =>
        Enumerable.Range(0, SpecDir.Load("alert-cases.json").GetProperty("scenarios").GetArrayLength()).Select(i => new object[] { i });

    [Theory, MemberData(nameof(Scenarios))]
    public void Scenario(int index)
    {
        var sc = SpecDir.Load("alert-cases.json").GetProperty("scenarios")[index];
        var state = new WorkState();
        foreach (var step in sc.GetProperty("steps").EnumerateArray())
        {
            var now = DateTimeOffset.Parse(step.GetProperty("now").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
            var items = step.GetProperty("items").EnumerateArray().Select(i => new WorkItem { Id = i.GetProperty("id").GetString()!, Urgency = i.GetProperty("urgency").GetString()! }).ToList();
            var plan = AlertEngine.Process(state, items, now);
            var expect = step.GetProperty("expect");
            Assert.Equal(expect.GetProperty("alerts").EnumerateArray().Select(x => x.GetString()!).ToList(), plan.Alerts.Select(a => a.Id).ToList());
            var digest = expect.GetProperty("digest");
            Assert.Equal(digest.ValueKind == JsonValueKind.Null ? (int?)null : digest.GetInt32(), plan.Digest);
        }
    }
}

public class ScheduleTests
{
    static WorkSettings Settings()
    {
        var s = SpecDir.Load("schedule-cases.json").GetProperty("settings");
        return new WorkSettings
        {
            ActiveDays = s.GetProperty("activeDays").EnumerateArray().Select(x => x.GetInt32()).ToArray(),
            StartHour = s.GetProperty("startHour").GetInt32(), EndHour = s.GetProperty("endHour").GetInt32(), IntervalMinutes = s.GetProperty("intervalMinutes").GetInt32(),
        };
    }

    [Fact]
    public void ActiveHours()
    {
        foreach (var c in SpecDir.Load("schedule-cases.json").GetProperty("active").EnumerateArray())
        {
            var local = DateTime.Parse(c.GetProperty("local").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(c.GetProperty("expected").GetBoolean(), WorkSchedule.IsActive(Settings(), local));
        }
    }

    [Fact]
    public void Backoff()
    {
        foreach (var c in SpecDir.Load("schedule-cases.json").GetProperty("effectiveIntervalMinutes").EnumerateArray())
            Assert.Equal(c.GetProperty("expected").GetInt32(), WorkSchedule.EffectiveIntervalMinutes(15, c.GetProperty("failures").GetInt32()));
    }

    [Fact]
    public void Meetings()
    {
        var s = new WorkSettings { PrepLeadMinutes = 20, MeetingNudgeMinutes = 5 };
        var now = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        foreach (var c in SpecDir.Load("schedule-cases.json").GetProperty("meetings").EnumerateArray())
        {
            var m = new WorkMeeting
            {
                Id = "m", Start = WorkProfiles.Iso(now.AddMinutes(c.GetProperty("minutesToStart").GetInt32())),
                Attendees = Enumerable.Range(0, c.GetProperty("attendees").GetInt32()).Select(i => "p" + i).ToList(),
                External = c.GetProperty("external").GetBoolean(),
            };
            var d = MeetingPlanner.Evaluate(m, now, s, false, false);
            var name = c.GetProperty("name").GetString();
            Assert.True(c.GetProperty("expectPrep").GetBoolean() == d.Prep, name + " prep");
            Assert.True(c.GetProperty("expectNudge").GetBoolean() == d.Nudge, name + " nudge");
        }
    }

    [Fact]
    public void OnceOnlyAndBadTimesDropped()
    {
        var s = new WorkSettings();
        var now = DateTimeOffset.Now;
        var m = new WorkMeeting { Id = "a", Start = WorkProfiles.Iso(now.AddMinutes(3)), Attendees = { "x", "y" } };
        Assert.Equal(new MeetingDecision(false, false), MeetingPlanner.Evaluate(m, now, s, true, true));
        Assert.Equal(new MeetingDecision(false, false), MeetingPlanner.Evaluate(new WorkMeeting { Start = "garbage" }, now, s, false, false));
    }

    [Fact]
    public void DueAndSince()
    {
        var s = new WorkSettings { IntervalMinutes = 15 };
        var now = DateTimeOffset.Now;
        var st = new WorkState { LastScanAttempt = WorkProfiles.Iso(now.AddMinutes(-14)) };
        Assert.False(WorkSchedule.IsDue(st, s, now));
        st.LastScanAttempt = WorkProfiles.Iso(now.AddMinutes(-16));
        Assert.True(WorkSchedule.IsDue(st, s, now));
        st.Failures = 1;
        Assert.False(WorkSchedule.IsDue(st, s, now));
        Assert.True(WorkSchedule.IsDue(new WorkState(), s, now));
        Assert.Equal(now.AddHours(-24).ToUnixTimeSeconds(), WorkSchedule.SinceFor(new WorkState(), now).ToUnixTimeSeconds());
        st.LastScanSuccess = WorkProfiles.Iso(now.AddHours(-30));
        Assert.Equal(now.AddHours(-24).ToUnixTimeSeconds(), WorkSchedule.SinceFor(st, now).ToUnixTimeSeconds());
    }
}

public class RunnerTests
{
    [Fact]
    public void ParsesStructuredResult()
    {
        var p = new StreamParser();
        var progress = new List<string>();
        p.Progress += progress.Add;
        p.Feed("{\"type\":\"system\",\"subtype\":\"init\",\"mcp_servers\":[{\"name\":\"claude.ai Slack\",\"status\":\"connected\"},{\"name\":\"claude.ai Gmail\",\"status\":\"needs-auth\"}]}");
        p.Feed("{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"name\":\"mcp__claude_ai_Salesforce__soqlQuery\"},{\"type\":\"tool_use\",\"name\":\"ToolSearch\"}]}}");
        p.Feed("garbage line");
        p.Feed("{\"type\":\"result\",\"subtype\":\"success\",\"is_error\":false,\"session_id\":\"abc\",\"result\":\"hi\",\"duration_ms\":1234,\"permission_denials\":[{},{}],\"structured_output\":{\"brief\":\"b\",\"links\":[]}}");
        var r = p.ToResult(0, false, true);
        Assert.True(r.Ok); Assert.Equal("abc", r.SessionId); Assert.Equal(2, r.Denials); Assert.Equal(1234, r.DurationMs);
        Assert.Equal("b", r.Structured!.Value.GetProperty("brief").GetString());
        Assert.Equal(new[] { "Looking in Salesforce…" }, progress);
        Assert.Equal(2, r.Servers.Count);
    }

    [Fact]
    public void FallsBackToResultText_AndFailsWithout()
    {
        var p = new StreamParser();
        p.Feed("{\"type\":\"result\",\"is_error\":false,\"result\":\"```json\\n{\\\"brief\\\":\\\"x\\\",\\\"links\\\":[]}\\n```\"}");
        Assert.True(p.ToResult(0, false, true).Ok);
        var q = new StreamParser();
        q.Feed("{\"type\":\"result\",\"is_error\":false,\"result\":\"no json\"}");
        Assert.False(q.ToResult(0, false, true).Ok);
        Assert.True(q.ToResult(0, false, false).Ok);
    }

    [Fact]
    public void ErrorsAndTimeouts()
    {
        var p = new StreamParser();
        p.Feed("{\"type\":\"result\",\"is_error\":true,\"result\":\"boom\"}");
        var r = p.ToResult(1, false, false);
        Assert.False(r.Ok); Assert.Equal("boom", r.Error);
        Assert.False(new StreamParser().ToResult(0, false, false).Ok);
        Assert.True(new StreamParser().ToResult(-1, true, false).TimedOut);
        Assert.False(new StreamParser().ToResult(0, false, true).Ok);
    }

    [Fact]
    public void ArgsAndEnvScrub()
    {
        var req = new RunRequest("claude", "haiku", "g.json", "w", "PROMPT", TimeSpan.FromSeconds(1), "{ \"a\": 1 }", "sess");
        var a = ClaudeRunner.BuildArgs(req);
        Assert.Equal("-p", a[0]);
        Assert.DoesNotContain("PROMPT", a);
        Assert.DoesNotContain("--bare", a); Assert.DoesNotContain("--tools", a);
        Assert.Equal("{\"a\":1}", a[a.IndexOf("--json-schema") + 1]);
        Assert.Equal("sess", a[a.IndexOf("--resume") + 1]);
        Assert.Equal("none", a[a.IndexOf("--permission-prompts") + 1]);
        var env = new Dictionary<string, string?> { ["ANTHROPIC_API_KEY"] = "x", ["claude_code_use_vertex"] = "1", ["PATH"] = "p" };
        ClaudeRunner.ScrubEnv(env);
        Assert.Equal(new[] { "PATH" }, env.Keys.ToArray());
    }
}

public class LocatorTests
{
    [Fact]
    public void WindowsOrderAndFirstExisting()
    {
        var vars = new Dictionary<string, string> { ["USERPROFILE"] = @"C:\Users\a", ["LOCALAPPDATA"] = @"C:\Users\a\AppData\Local" };
        var env = new LocatorEnv { IsWindows = true, GetVar = k => vars.GetValueOrDefault(k), FileExists = f => f.Contains("WinGet") || f.Contains("Programs") };
        var c = ClaudeLocator.Candidates(env);
        Assert.Equal(@"C:\Users\a\.local\bin\claude.exe", c[0]);
        Assert.Equal(@"C:\Users\a\AppData\Local\Microsoft\WinGet\Links\claude.exe", ClaudeLocator.Find(env));
    }

    [Fact]
    public void MacFallsBackToLookup()
    {
        var env = new LocatorEnv { IsWindows = false, Home = "/h", FileExists = f => f == "/x/claude", Lookup = () => "/x/claude" };
        Assert.Equal("/h/.local/bin/claude", ClaudeLocator.Candidates(env)[0]);
        Assert.Equal("/x/claude", ClaudeLocator.Find(env));
        Assert.Null(ClaudeLocator.Find(new LocatorEnv { IsWindows = false, Home = "/h", FileExists = _ => false, Lookup = () => "/nope" }));
    }

    [Fact]
    public void AuthParsing()
    {
        var ok = AuthStatus.Parse(0, "{\"loggedIn\":true,\"authMethod\":\"claude.ai\",\"email\":\"a@b.c\",\"orgName\":\"Org\",\"subscriptionType\":\"max\"}");
        Assert.True(ok.SignedIn); Assert.Equal("Org", ok.OrgName); Assert.True(ok.PlanWarning);
        Assert.False(AuthStatus.Parse(0, "{\"loggedIn\":true,\"authMethod\":\"api_key\"}").SignedIn);
        Assert.False(AuthStatus.Parse(1, "{\"loggedIn\":true,\"authMethod\":\"claude.ai\"}").SignedIn);
        Assert.False(AuthStatus.Parse(0, "nope").SignedIn);
        Assert.False(AuthStatus.Parse(0, "{\"loggedIn\":true,\"authMethod\":\"claude.ai\",\"subscriptionType\":\"team\"}").PlanWarning);
    }

    [Fact]
    public void PowerShellArgs() =>
        Assert.Equal("-NoExit -NoProfile -ExecutionPolicy Bypass -Command \"& 'C:\\a b\\claude.exe' auth login --claudeai\"", TerminalLauncher.PowerShellArguments(TerminalLauncher.SignInCommand(@"C:\a b\claude.exe")));
}

public class ConnectorTests
{
    [Fact]
    public void MapsServersToSources()
    {
        var now = DateTimeOffset.Now;
        var st = new WorkState();
        ConnectorStatus.Record(st, new[] { new McpServer("claude.ai Slack", "connected"), new McpServer("claude.ai Gmail", "needs-auth"), new McpServer("claude.ai Atlassian Rovo", "pending"), new McpServer("claude.ai Google Calendar", "connected") }, now);
        Assert.Equal(SourceStatus.Connected, ConnectorStatus.StatusOf(st, WorkSource.Slack, now));
        Assert.Equal(SourceStatus.NeedsSignIn, ConnectorStatus.StatusOf(st, WorkSource.Email, now));
        Assert.Equal(SourceStatus.Checking, ConnectorStatus.StatusOf(st, WorkSource.Confluence, now));
        Assert.Equal(SourceStatus.Missing, ConnectorStatus.StatusOf(st, WorkSource.Salesforce, now));
        Assert.Equal(SourceStatus.Connected, ConnectorStatus.StatusOf(st, WorkSource.Calendar, now));
        // seen connected within 24 h still counts after a needs-auth run; not after 25 h
        ConnectorStatus.Record(st, new[] { new McpServer("claude.ai Slack", "needs-auth") }, now.AddHours(1));
        Assert.Equal(SourceStatus.Connected, ConnectorStatus.StatusOf(st, WorkSource.Slack, now.AddHours(2)));
        Assert.Equal(SourceStatus.NeedsSignIn, ConnectorStatus.StatusOf(st, WorkSource.Slack, now.AddHours(26)));
    }
}

public class StoreTests
{
    [Fact]
    public void SettingsStateLogRoundTrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dw-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new WorkStore(dir);
            var s = store.LoadSettings();
            Assert.False(s.Enabled); Assert.Equal("haiku", s.Models.Scan);
            s.Enabled = true; s.Team = "sales"; store.SaveSettings(s);
            Assert.Equal("sales", store.LoadSettings().Team);
            Assert.Contains("\"intervalMinutes\"", File.ReadAllText(store.SettingsPath));
            store.Update(st => { st.Items.Add(new WorkItem { Id = "x" }); return 0; });
            Assert.Single(store.LoadState().Items);
            for (var i = 0; i < 320; i++) store.AppendLog("scan", "haiku", 5, true, null, 0);
            Assert.Equal(300, File.ReadAllLines(store.LogPath).Length);
            store.WriteGuardFiles("/x/Dumpcito.exe");
            Assert.True(File.Exists(store.GuardPath("read")) && File.Exists(store.GuardPath("draft")));
            store.ClearData();
            Assert.False(File.Exists(store.StatePath)); Assert.False(File.Exists(store.LogPath));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}


public class McpListSpecTests
{
    [Fact]
    public void ParsesEveryCase()
    {
        foreach (var c in SpecDir.Load("mcp-list-cases.json").GetProperty("cases").EnumerateArray())
        {
            var got = McpListParser.Parse(c.GetProperty("input").GetString()).Select(x => x.Name + "|" + x.Status).ToList();
            var exp = c.GetProperty("expected").EnumerateArray().Select(e => e[0].GetString() + "|" + e[1].GetString()).ToList();
            Assert.Equal(exp, got);
        }
    }

    [Fact]
    public void HealthCheckTurnsPendingIntoConnectedAndClearsStaleConnected()
    {
        var st = new WorkState(); var now = DateTimeOffset.Now;
        ConnectorStatus.Record(st, new[] { new McpServer("claude.ai SalesforceMCP", "pending") }, now);
        Assert.Equal(SourceStatus.Checking, ConnectorStatus.StatusOf(st, WorkSource.Salesforce, now));
        ConnectorStatus.Record(st, new[] { new McpServer("claude.ai SalesforceMCP", "connected") }, now, authoritative: true);
        Assert.Equal(SourceStatus.Connected, ConnectorStatus.StatusOf(st, WorkSource.Salesforce, now));
        ConnectorStatus.Record(st, new[] { new McpServer("claude.ai SalesforceMCP", "needs-auth") }, now, authoritative: true);
        Assert.Equal(SourceStatus.NeedsSignIn, ConnectorStatus.StatusOf(st, WorkSource.Salesforce, now));
    }

    [Fact]
    public void PipelineBuddyConnectorStatus()
    {
        var st = new WorkState(); var now = DateTimeOffset.Now;
        ConnectorStatus.Record(st, new[] { new McpServer("claude.ai Slack", "connected") }, now);
        Assert.Equal(SourceStatus.Missing, ConnectorStatus.StatusOf(st, WorkSource.PipelineBuddy, now));
        ConnectorStatus.Record(st, new[] { new McpServer("claude.ai Pipeline Buddy", "needs-auth") }, now);
        Assert.Equal(SourceStatus.NeedsSignIn, ConnectorStatus.StatusOf(st, WorkSource.PipelineBuddy, now));
        ConnectorStatus.Record(st, new[] { new McpServer("claude.ai Pipeline Buddy", "connected") }, now, authoritative: true);
        Assert.Equal(SourceStatus.Connected, ConnectorStatus.StatusOf(st, WorkSource.PipelineBuddy, now));
        Assert.Equal("Pipeline Buddy", ConnectorStatus.Label(WorkSource.PipelineBuddy));
    }

    [Fact]
    public void OnlySalesMentionsPipelineBuddy()
    {
        var p = WorkProfiles.Bundled();
        var v = new Dictionary<string, string> { ["now"] = "N", ["timezone"] = "Z", ["since"] = "S", ["until"] = "U", ["question"] = "Q", ["start"] = "T", ["title"] = "T", ["meetingId"] = "M", ["attendees"] = "A" };
        foreach (var tpl in new[] { "scan", "prep", "ask" }) Assert.Contains("find_my_opportunities", p.Render(tpl, "sales", v));
        Assert.Contains("waiting for their Save tap in Slack", p.Render("ask", "sales", v));
        foreach (var team in new[] { "support", "cs", "general" })
            foreach (var tpl in new[] { "scan", "prep", "ask", "phoneBrief" }) Assert.DoesNotContain("Pipeline Buddy", p.Render(tpl, team, v));
        Assert.Contains(p.Team("sales").Examples, e => e.Contains("Update next steps"));
    }
}
