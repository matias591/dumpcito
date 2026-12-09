using System.Globalization;

namespace Dumpcito.Core.Work;

public sealed record AlertPlan(List<WorkItem> Alerts, int? Digest);

/// Spec: "Alerts". Mutates state.Seen and state.ScanProcessed.
public static class AlertEngine
{
    public static AlertPlan Process(WorkState state, IReadOnlyList<WorkItem> items, DateTimeOffset now)
    {
        foreach (var k in state.Seen.Where(kv => !(DateTimeOffset.TryParse(kv.Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) && now - t <= TimeSpan.FromDays(14))).Select(kv => kv.Key).ToList())
            state.Seen.Remove(k);

        var fresh = items.Where(i => i.Urgency is "high" or "normal" && !state.Seen.ContainsKey(i.Id)).ToList();
        var ordered = fresh.Where(i => i.Urgency == "high").Concat(fresh.Where(i => i.Urgency == "normal")).ToList();

        var stamp = WorkProfiles.Iso(now);
        foreach (var i in items) state.Seen[i.Id] = stamp;

        var first = !state.ScanProcessed;
        state.ScanProcessed = true;
        if (ordered.Count == 0) return new AlertPlan(new(), null);
        if (first || ordered.Count > 3) return new AlertPlan(new(), ordered.Count);
        return new AlertPlan(ordered, null);
    }
}

/// Spec: "Scan" (active hours, backoff) and "Meetings".
public static class WorkSchedule
{
    public static bool IsActive(WorkSettings s, DateTime local)
    {
        var iso = local.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)local.DayOfWeek;
        return s.ActiveDays.Contains(iso) && local.Hour >= s.StartHour && local.Hour < s.EndHour;
    }

    public static int EffectiveIntervalMinutes(int interval, int failures)
    {
        var f = Math.Clamp(failures, 0, 10);
        return (int)Math.Min(60, interval * Math.Pow(2, f));
    }

    public static bool IsDue(WorkState state, WorkSettings s, DateTimeOffset now)
    {
        if (!DateTimeOffset.TryParse(state.LastScanAttempt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var last)) return true;
        return (now - last).TotalMinutes >= EffectiveIntervalMinutes(s.IntervalMinutes, state.Failures);
    }

    public static DateTimeOffset SinceFor(WorkState state, DateTimeOffset now)
    {
        var floor = now - TimeSpan.FromHours(24);
        if (DateTimeOffset.TryParse(state.LastScanSuccess, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
            return t < floor ? floor : t;
        return floor;
    }
}

public sealed record MeetingDecision(bool Nudge, bool Prep);

public static class MeetingPlanner
{
    public static MeetingDecision Evaluate(WorkMeeting m, DateTimeOffset now, WorkSettings s, bool alreadyNudged, bool alreadyPrepAttempted)
    {
        if (m.StartTime is not { } start) return new(false, false);
        var minutes = (start - now).TotalMinutes;
        var nudge = !alreadyNudged && minutes > 0 && minutes <= s.MeetingNudgeMinutes;
        var prep = !alreadyPrepAttempted && minutes > 0 && minutes <= s.PrepLeadMinutes && (m.External || m.Attendees.Count >= 2);
        return new(nudge, prep);
    }

    /// Only https links may be opened.
    public static bool IsHttps(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps;
}

/// Spec: "Friday recap". Pure rules, no I/O. Times are converted into the given zone (default: the machine's).
public static class RecapSchedule
{
    public const int Weekday = 5;          // ISO Friday
    public const int Hour = 16;            // local, inclusive
    public const int RetryMinutes = 60;    // after an attempt that produced no recap
    public const int VisibleHours = 72;
    public const int MaxLines = 12;
    public const int MaxOpenItems = 20;

    static DateTimeOffset In(DateTimeOffset t, TimeZoneInfo? tz) => TimeZoneInfo.ConvertTime(t, tz ?? TimeZoneInfo.Local);

    /// ISO week of the local date, e.g. `2026-W50`.
    public static string WeekKey(DateTimeOffset t, TimeZoneInfo? tz = null)
    {
        var l = In(t, tz).DateTime;
        return $"{System.Globalization.ISOWeek.GetYear(l):D4}-W{System.Globalization.ISOWeek.GetWeekOfYear(l):D2}";
    }

    /// Monday 00:00 of the local ISO week.
    public static DateTimeOffset WeekStart(DateTimeOffset t, TimeZoneInfo? tz = null)
    {
        var zone = tz ?? TimeZoneInfo.Local;
        var l = In(t, zone).DateTime.Date;
        var monday = DateTime.SpecifyKind(l.AddDays(-(((int)l.DayOfWeek + 6) % 7)), DateTimeKind.Unspecified);
        return new DateTimeOffset(monday, zone.GetUtcOffset(monday));
    }

    public static bool IsDue(bool enabled, DateTimeOffset now, DateTimeOffset? lastSuccess, string recapWeek, DateTimeOffset? lastAttempt, TimeZoneInfo? tz = null)
    {
        if (!enabled) return false;
        var l = In(now, tz);
        var iso = l.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)l.DayOfWeek;
        if (iso != Weekday || l.Hour < Hour) return false;
        var key = WeekKey(now, tz);
        if (recapWeek == key) return false;
        if (lastSuccess is not { } ok || WeekKey(ok, tz) != key) return false;
        if (lastAttempt is { } a && (now - a).TotalMinutes < RetryMinutes) return false;
        return true;
    }

    /// The recap shows for 72 hours after it was made (Friday evening through Monday evening).
    public static bool IsVisible(string? recap, DateTimeOffset? recapAt, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(recap) || recapAt is not { } at) return false;
        var age = now - at;
        return age >= TimeSpan.Zero && age <= TimeSpan.FromHours(VisibleHours);
    }

    /// Trim, drop blank lines, keep the first 12.
    public static string Clean(string? text) =>
        string.Join("\n", (text ?? "").Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).Take(MaxLines));

    /// `openItems` prompt variable: `- title (from)` per stored item, first 20, or `(none)`.
    public static string OpenItemsText(IEnumerable<WorkItem> items)
    {
        var lines = items.Take(MaxOpenItems).Select(i => "- " + i.Title + (string.IsNullOrEmpty(i.From) ? "" : " (" + i.From + ")")).ToList();
        return lines.Count == 0 ? "(none)" : string.Join("\n", lines);
    }

    /// Convenience for the app: is the stored recap still showing?
    public static bool IsVisible(WorkState st, DateTimeOffset now) =>
        IsVisible(st.Recap, DateTimeOffset.TryParse(st.RecapAt, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t) ? t : null, now);
}

public enum WorkSource { Slack, Email, Calendar, Confluence, Salesforce, PipelineBuddy, OpsPortal }
public enum SourceStatus { Connected, NeedsSignIn, Checking, Missing }

/// Parses `claude mcp list`. Spec: spec/work/mcp-list-cases.json.
public static class McpListParser
{
    public static List<McpServer> Parse(string? text)
    {
        var res = new List<McpServer>();
        foreach (var line in (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var dash = line.LastIndexOf(" - ", StringComparison.Ordinal);
            var colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (dash < 0 || colon < 0 || colon >= dash) continue;
            var name = line[..colon].Trim();
            if (name.Length == 0) continue;
            var label = line[(dash + 3)..].ToLowerInvariant();
            string status;
            if (label.Contains("needs auth")) status = "needs-auth";
            else if (label.Contains("connected") && !label.Contains("not connected") && !label.Contains("failed")) status = "connected";
            else status = "failed";
            res.Add(new McpServer(name, status));
        }
        return res;
    }
}

/// Spec: "Connector status".
public static class ConnectorStatus
{
    public const string ConnectorsUrl = "https://claude.ai/settings/connectors";

    static readonly Dictionary<WorkSource, string[]> Matches = new()
    {
        [WorkSource.Slack] = new[] { "slack" },
        [WorkSource.Email] = new[] { "gmail", "outlook", "microsoft 365" },
        [WorkSource.Calendar] = new[] { "calendar", "microsoft 365" },
        [WorkSource.Confluence] = new[] { "atlassian", "confluence" },
        [WorkSource.Salesforce] = new[] { "salesforce" },
        [WorkSource.PipelineBuddy] = new[] { "pipeline buddy", "pipeline_buddy" },
        [WorkSource.OpsPortal] = new[] { "ops portal", "ops_portal" },
    };

    public static string Label(WorkSource s) => s switch { WorkSource.Email => "Email", WorkSource.PipelineBuddy => "Pipeline Buddy", WorkSource.OpsPortal => "Ops Portal", _ => s.ToString() };

    /// `authoritative` is a real health check (`claude mcp list`): it also clears an old "connected" memory when a server is not connected now.
    /// A run's init event is only a snapshot taken before slow servers have connected, so it can say "pending" for a healthy one.
    public static void Record(WorkState state, IEnumerable<McpServer> servers, DateTimeOffset now, bool authoritative = false)
    {
        foreach (var sv in servers)
        {
            if (!state.Connectors.TryGetValue(sv.Name, out var st)) state.Connectors[sv.Name] = st = new ServerState();
            st.Status = sv.Status;
            if (sv.Status == "connected") st.LastConnected = WorkProfiles.Iso(now);
            else if (authoritative) st.LastConnected = null;
        }
    }

    public static SourceStatus StatusOf(WorkState state, WorkSource source, DateTimeOffset now)
    {
        var hits = state.Connectors.Where(kv => Matches[source].Any(m => kv.Key.Contains(m, StringComparison.OrdinalIgnoreCase))).Select(kv => kv.Value).ToList();
        if (hits.Any(h => h.Status == "connected" ||
            (DateTimeOffset.TryParse(h.LastConnected, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) && now - t <= TimeSpan.FromHours(24)))) return SourceStatus.Connected;
        if (hits.Any(h => h.Status == "needs-auth")) return SourceStatus.NeedsSignIn;
        if (hits.Any(h => h.Status == "pending")) return SourceStatus.Checking;
        return SourceStatus.Missing;
    }

    public static string Describe(SourceStatus s) => s switch
    {
        SourceStatus.Connected => "Connected",
        SourceStatus.NeedsSignIn => "Needs sign-in",
        SourceStatus.Checking => "Checking",
        _ => "Not connected",
    };
}
