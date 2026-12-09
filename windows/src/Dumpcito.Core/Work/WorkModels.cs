using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dumpcito.Core.Work;

public static class WorkJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };
}

public sealed class WorkModelSettings
{
    public string Scan { get; set; } = "haiku";
    public string Prep { get; set; } = "sonnet";
    public string Ask { get; set; } = "sonnet";
    public string Recap { get; set; } = "sonnet";
}

public sealed class WorkSettings
{
    public bool Enabled { get; set; }
    public string Team { get; set; } = "general";
    public int IntervalMinutes { get; set; } = 15;
    public int[] ActiveDays { get; set; } = { 1, 2, 3, 4, 5 };
    public int StartHour { get; set; } = 8;
    public int EndHour { get; set; } = 19;
    public int PrepLeadMinutes { get; set; } = 20;
    public int MeetingNudgeMinutes { get; set; } = 5;
    public WorkModelSettings Models { get; set; } = new();

    public void Normalize()
    {
        if (IntervalMinutes is not (10 or 15 or 30 or 60)) IntervalMinutes = 15;
        if (string.IsNullOrWhiteSpace(Team)) Team = "general";
        ActiveDays ??= new[] { 1, 2, 3, 4, 5 };
        Models ??= new();
    }
}

public sealed class WorkItem
{
    public string Id { get; set; } = "";
    public string Source { get; set; } = "other";
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string From { get; set; } = "";
    public string Url { get; set; } = "";
    public string Urgency { get; set; } = "normal";
    public string At { get; set; } = "";
    public bool IsHigh => Urgency == "high";
}

public sealed class WorkMeeting
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Start { get; set; } = "";
    public string End { get; set; } = "";
    public string JoinUrl { get; set; } = "";
    public List<string> Attendees { get; set; } = new();
    public bool External { get; set; }

    [JsonIgnore]
    public DateTimeOffset? StartTime => Parse(Start);
    [JsonIgnore]
    public DateTimeOffset? EndTime => Parse(End);

    public static DateTimeOffset? Parse(string? s) =>
        DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
}

public sealed class WorkLink
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
}

public sealed class ScanResult
{
    public List<WorkItem> Items { get; set; } = new();
    public List<WorkMeeting> Meetings { get; set; } = new();
    public string Brief { get; set; } = "";
    public List<string> Unavailable { get; set; } = new();
}

public sealed class RecapResult
{
    public string Recap { get; set; } = "";
}

public sealed class PrepResult
{
    public string Brief { get; set; } = "";
    public List<WorkLink> Links { get; set; } = new();
}

public sealed class PrepEntry
{
    public string Brief { get; set; } = "";
    public List<WorkLink> Links { get; set; } = new();
    public string End { get; set; } = "";
}

public sealed class ServerState
{
    public string Status { get; set; } = "";
    public string? LastConnected { get; set; }
}

public sealed class WorkState
{
    public Dictionary<string, string> Seen { get; set; } = new();
    public List<WorkItem> Items { get; set; } = new();
    public List<WorkMeeting> Meetings { get; set; } = new();
    public Dictionary<string, PrepEntry> Preps { get; set; } = new();
    public string Brief { get; set; } = "";
    public string BriefDate { get; set; } = "";
    /// The Friday recap ("what I handled this week"), the ISO week key of the last one made (2026-W50), when it was made, and the last attempt.
    public string Recap { get; set; } = "";
    public string RecapWeek { get; set; } = "";
    public string? RecapAt { get; set; }
    public string? LastRecapAttempt { get; set; }
    public List<string> Unavailable { get; set; } = new();
    public Dictionary<string, ServerState> Connectors { get; set; } = new();
    public string? LastScanAttempt { get; set; }
    public string? LastScanSuccess { get; set; }
    public int Failures { get; set; }
    public bool ScanProcessed { get; set; }
    public Dictionary<string, string> Nudged { get; set; } = new();
    public Dictionary<string, string> PrepAttempted { get; set; } = new();
}
