using System.Globalization;

namespace Dumpcito.Core.Work;

/// The next meeting as the Today card shows it.
public sealed record TodayNext(WorkMeeting Meeting, int Minutes, string Until, bool CanJoin, bool HasPrep);

/// Everything the Today card renders. Spec: spec/work/today-cases.json (mirrored by BuddyCore/Today.swift).
public sealed record TodaySummary(
    string Header, int MeetingsToday, int NeedYou, bool Empty, TodayNext? Next,
    IReadOnlyList<WorkItem> Top, int More, string BriefLine)
{
    public IEnumerable<string> TopIds => Top.Select(i => i.Id);
}

public static class TodayLogic
{
    public const int TopCount = 3;
    public const string EmptyText = "Nothing needs you right now";

    /// Meetings still to come today (same calendar day as `now`, offset of `now`) are counted;
    /// "need you" = high and normal items (low is for information only).
    public static TodaySummary Summarize(IEnumerable<WorkMeeting> meetings, IEnumerable<WorkItem> items, ISet<string> prepIds, string? brief, DateTimeOffset now)
    {
        var upcoming = meetings
            .Where(m => m.StartTime != null && m.EndTime is { } end && end > now)
            .OrderBy(m => m.StartTime!.Value).ThenBy(m => m.Id, StringComparer.Ordinal).ToList();
        var today = upcoming.Count(m => m.StartTime!.Value.ToOffset(now.Offset).Date == now.Date);

        var ranked = Rank(items);
        var top = ranked.Take(TopCount).ToList();

        TodayNext? next = null;
        if (upcoming.Count > 0)
        {
            var m = upcoming[0];
            var mins = Minutes(m.StartTime!.Value, now);
            next = new TodayNext(m, mins, Until(mins), MeetingPlanner.IsHttps(m.JoinUrl), prepIds.Contains(m.Id));
        }

        return new TodaySummary(Header(today, ranked.Count), today, ranked.Count, ranked.Count == 0, next, top, ranked.Count - top.Count, FirstLine(brief));
    }

    /// High before normal, newest first, unknown time last, then id. Low items are not ranked.
    public static List<WorkItem> Rank(IEnumerable<WorkItem> items) =>
        items.Where(i => i.Urgency is "high" or "normal")
             .OrderBy(i => i.IsHigh ? 0 : 1)
             .ThenByDescending(i => WorkMeeting.Parse(i.At)?.UtcTicks ?? long.MinValue)
             .ThenBy(i => i.Id, StringComparer.Ordinal).ToList();

    public static string Header(int meetings, int needYou)
    {
        var m = meetings == 0 ? "no meetings" : meetings == 1 ? "1 meeting" : $"{meetings} meetings";
        var n = needYou == 0 ? "nothing needs you" : needYou == 1 ? "1 thing needs you" : $"{needYou} things need you";
        return $"Today: {m}, {n}";
    }

    /// Whole minutes until start, rounded up; 0 once started.
    public static int Minutes(DateTimeOffset start, DateTimeOffset now) =>
        start <= now ? 0 : (int)Math.Ceiling((start - now).TotalMinutes);

    public static string Until(int minutes)
    {
        if (minutes <= 0) return "now";
        if (minutes < 60) return $"in {minutes} min";
        if (minutes < 1440) return minutes % 60 == 0 ? $"in {minutes / 60} h" : $"in {minutes / 60} h {minutes % 60} min";
        return $"in {minutes / 1440} d";
    }

    public static string FirstLine(string? text) =>
        (text ?? "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
}
