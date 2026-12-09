import Foundation

/// The next meeting as the Today card shows it.
public struct TodayNext: Equatable, Sendable {
    public var meeting: MeetingEvent
    public var minutes: Int
    public var until: String
    public var canJoin: Bool
    public var hasPrep: Bool
}

/// Everything the Today card renders. Spec: spec/work/today-cases.json (mirrored by TodayLogic.cs).
public struct TodaySummary: Equatable, Sendable {
    public var header: String
    public var meetingsToday: Int
    public var needYou: Int
    public var empty: Bool
    public var next: TodayNext?
    public var top: [WorkItem]
    public var more: Int
    public var briefLine: String
}

public enum TodayLogic {
    public static let topCount = 3
    public static let emptyText = "Nothing needs you right now"

    /// Meetings still to come today (same calendar day as `now` in `calendar`) are counted;
    /// "need you" = high and normal items (low is for information only).
    public static func summarize(meetings: [MeetingEvent], items: [WorkItem], prepIDs: Set<String>, brief: String?,
                                 now: Date, calendar: Calendar = .current) -> TodaySummary {
        let upcoming = meetings.filter { $0.end > now }
            .sorted { $0.start != $1.start ? $0.start < $1.start : $0.id < $1.id }
        let today = upcoming.filter { calendar.isDate($0.start, inSameDayAs: now) }.count
        let ranked = rank(items)
        let top = Array(ranked.prefix(topCount))
        var next: TodayNext?
        if let m = upcoming.first {
            let mins = minutes(until: m.start, now: now)
            next = TodayNext(meeting: m, minutes: mins, until: until(mins),
                             canJoin: m.joinURL.flatMap { WorkItem.httpsURL($0.absoluteString) } != nil,
                             hasPrep: prepIDs.contains(m.id))
        }
        return TodaySummary(header: header(meetings: today, needYou: ranked.count), meetingsToday: today, needYou: ranked.count,
                            empty: ranked.isEmpty, next: next, top: top, more: ranked.count - top.count, briefLine: firstLine(brief))
    }

    /// High before normal, newest first, unknown time last, then id. Low items are not ranked.
    public static func rank(_ items: [WorkItem]) -> [WorkItem] {
        items.filter { $0.urgency != .low }.sorted { a, b in
            if a.urgency != b.urgency { return a.urgency == .high }
            if a.at != b.at { return (a.at ?? .distantPast) > (b.at ?? .distantPast) }
            return a.id < b.id
        }
    }

    public static func header(meetings: Int, needYou: Int) -> String {
        let m = meetings == 0 ? "no meetings" : meetings == 1 ? "1 meeting" : "\(meetings) meetings"
        let n = needYou == 0 ? "nothing needs you" : needYou == 1 ? "1 thing needs you" : "\(needYou) things need you"
        return "Today: \(m), \(n)"
    }

    /// Whole minutes until start, rounded up; 0 once started.
    public static func minutes(until start: Date, now: Date) -> Int {
        start <= now ? 0 : Int((start.timeIntervalSince(now) / 60).rounded(.up))
    }

    public static func until(_ minutes: Int) -> String {
        if minutes <= 0 { return "now" }
        if minutes < 60 { return "in \(minutes) min" }
        if minutes < 1440 { return minutes % 60 == 0 ? "in \(minutes / 60) h" : "in \(minutes / 60) h \(minutes % 60) min" }
        return "in \(minutes / 1440) d"
    }

    public static func firstLine(_ text: String?) -> String {
        (text ?? "").split(separator: "\n", omittingEmptySubsequences: false)
            .map { $0.trimmingCharacters(in: .whitespaces) }.first { !$0.isEmpty } ?? ""
    }
}
