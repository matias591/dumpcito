import BuddyCore
import Foundation

/// Spec: Scan (active hours, backoff, since/until), Meetings (timing), Alerts.
public enum WorkSchedule {
    public static func isActive(weekday: Int, hour: Int, settings: WorkSettings) -> Bool {
        settings.activeDays.contains(weekday) && hour >= settings.startHour && hour < settings.endHour
    }

    public static func isActive(_ date: Date, settings: WorkSettings, calendar: Calendar = .current) -> Bool {
        let c = calendar.dateComponents([.weekday, .hour], from: date)
        let iso = ((c.weekday ?? 1) + 5) % 7 + 1   // Calendar: 1 = Sunday -> ISO: 7
        return isActive(weekday: iso, hour: c.hour ?? 0, settings: settings)
    }

    public static func effectiveIntervalMinutes(failures: Int, intervalMinutes: Int) -> Int {
        min(60, intervalMinutes * (1 << max(0, min(failures, 10))))
    }

    public static func isDue(lastAttempt: Date?, now: Date, failures: Int, intervalMinutes: Int) -> Bool {
        guard let last = lastAttempt else { return true }
        return now.timeIntervalSince(last) / 60 >= Double(effectiveIntervalMinutes(failures: failures, intervalMinutes: intervalMinutes))
    }

    /// Last successful scan, or now - 24 h, never earlier than now - 24 h.
    public static func since(lastSuccess: Date?, now: Date) -> Date {
        let floor = now.addingTimeInterval(-24 * 3600)
        guard let s = lastSuccess else { return floor }
        return max(s, floor)
    }

    public static func until(now: Date) -> Date { now.addingTimeInterval(12 * 3600) }

    public static func dayKey(_ date: Date, calendar: Calendar = .current) -> String {
        let c = calendar.dateComponents([.year, .month, .day], from: date)
        return String(format: "%04d-%02d-%02d", c.year ?? 0, c.month ?? 0, c.day ?? 0)
    }

    public static func needsBrief(briefDay: String, now: Date, calendar: Calendar = .current) -> Bool {
        briefDay != dayKey(now, calendar: calendar)
    }

    public static func shouldScan(settings: WorkSettings, state: WorkState, now: Date, manual: Bool, calendar: Calendar = .current) -> Bool {
        if manual { return true }
        return isActive(now, settings: settings, calendar: calendar)
            && isDue(lastAttempt: state.lastAttempt, now: now, failures: state.failures, intervalMinutes: settings.intervalMinutes)
    }
}

public enum MeetingPlanner {
    public struct Decision: Equatable, Sendable { public var nudge: Bool; public var prep: Bool }

    /// Pure timing rule. `m` = minutes until start.
    public static func decide(minutesToStart m: Double, attendees: Int, external: Bool, settings: WorkSettings) -> Decision {
        let nudge = m > 0 && m <= Double(settings.meetingNudgeMinutes)
        let prep = m > 0 && m <= Double(settings.prepLeadMinutes) && (external || attendees >= 2)
        return Decision(nudge: nudge, prep: prep)
    }

    public struct Tick: Sendable { public var nudge: [WorkMeeting] = []; public var prep: [WorkMeeting] = [] }

    /// One 30 s local check. Marks ids so each meeting nudges once and attempts a prep once.
    public static func tick(state: inout WorkState, now: Date, settings: WorkSettings) -> Tick {
        var out = Tick()
        for m in state.meetings.sorted(by: { $0.start < $1.start }) {
            let mins = m.start.timeIntervalSince(now) / 60
            let d = decide(minutesToStart: mins, attendees: m.attendees.count, external: m.external, settings: settings)
            if d.nudge, !state.nudged.contains(m.id) { state.nudged.insert(m.id); out.nudge.append(m) }
            if d.prep, !state.prepAttempted.contains(m.id) { state.prepAttempted.insert(m.id); out.prep.append(m) }
        }
        return out
    }
}

public struct AlertDecision: Equatable, Sendable {
    public var alerts: [String]
    public var digest: Int?
}

public enum AlertEngine {
    /// Spec: Alerts. `items` keeps the scan order. Mutates `seen`.
    public static func process(items: [(id: String, urgency: WorkUrgency)], now: Date, seen: inout [String: Date], firstEver: Bool) -> AlertDecision {
        let cutoff = now.addingTimeInterval(-14 * 24 * 3600)
        seen = seen.filter { $0.value >= cutoff }
        var seenNow = Set<String>()
        var fresh: [(id: String, urgency: WorkUrgency)] = []
        for it in items where it.urgency != .low && seen[it.id] == nil && seenNow.insert(it.id).inserted { fresh.append(it) }
        fresh = fresh.filter { $0.urgency == .high } + fresh.filter { $0.urgency == .normal }
        for it in items { seen[it.id] = now }
        if firstEver { return AlertDecision(alerts: [], digest: fresh.isEmpty ? nil : fresh.count) }
        if fresh.count > 3 { return AlertDecision(alerts: [], digest: fresh.count) }
        return AlertDecision(alerts: fresh.map(\.id), digest: nil)
    }
}

/// Parses `claude mcp list`. Spec: spec/work/mcp-list-cases.json.
public enum McpList {
    public static func parse(_ text: String) -> [(name: String, status: String)] {
        var out: [(name: String, status: String)] = []
        for raw in text.split(whereSeparator: \.isNewline) {
            let line = String(raw)
            guard let dash = line.range(of: " - ", options: .backwards), let colon = line.range(of: ": "), colon.lowerBound < dash.lowerBound else { continue }
            let name = String(line[..<colon.lowerBound]).trimmingCharacters(in: .whitespaces)
            guard !name.isEmpty else { continue }
            let label = line[dash.upperBound...].lowercased()
            let status: String
            if label.contains("needs auth") { status = "needs-auth" }
            else if label.contains("connected") && !label.contains("not connected") && !label.contains("failed") { status = "connected" }
            else { status = "failed" }
            out.append((name, status))
        }
        return out
    }
}

/// Spec: Connector status.
public enum ConnectorMapper {
    static let matches: [(WorkSource, [String])] = [
        (.slack, ["slack"]), (.email, ["gmail", "outlook", "microsoft 365"]), (.calendar, ["calendar", "microsoft 365"]),
        (.confluence, ["atlassian", "confluence"]), (.salesforce, ["salesforce"]), (.pipelineBuddy, ["pipeline buddy"]),
    ]

    static func normalize(_ s: String) -> String { s.lowercased().replacingOccurrences(of: "_", with: " ") }

    /// Merge an init event's servers into the records.
    /// `authoritative` is a real health check (`claude mcp list`): it also clears an old "connected" memory when a server is not connected now.
    /// A run's init event is only a snapshot taken before slow servers have connected, so it can say "pending" for a healthy one.
    public static func merge(_ servers: [(name: String, status: String)], into records: inout [String: ConnectorRecord], now: Date, authoritative: Bool = false) {
        for s in servers {
            var r = records[s.name] ?? ConnectorRecord(status: s.status, statusAt: now, connectedAt: nil)
            r.status = s.status; r.statusAt = now
            if s.status == "connected" { r.connectedAt = now } else if authoritative { r.connectedAt = nil }
            records[s.name] = r
        }
    }

    public static func states(records: [String: ConnectorRecord], now: Date) -> [WorkSource: ConnectorState] {
        var out: [WorkSource: ConnectorState] = [:]
        for (source, keys) in matches {
            let rel = records.filter { n, _ in keys.contains { normalize(n).contains($0) } }.map(\.value)
            if rel.contains(where: { r in r.connectedAt.map { now.timeIntervalSince($0) <= 24 * 3600 } ?? false }) { out[source] = .connected }
            else if rel.contains(where: { $0.status == "needs-auth" }) { out[source] = .needsAuth }
            else if rel.contains(where: { $0.status == "pending" }) { out[source] = .pending }
            else { out[source] = .missing }
        }
        return out
    }
}

public enum WorkDates {
    private static func iso(_ tz: TimeZone = .current) -> DateFormatter {
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.timeZone = tz
        f.dateFormat = "yyyy-MM-dd'T'HH:mm:ssxxxxx"
        return f
    }
    /// `2026-12-01T09:00:00+02:00`
    public static func string(_ d: Date, timeZone: TimeZone = .current) -> String { iso(timeZone).string(from: d) }

    public static func parse(_ s: String) -> Date? {
        let t = s.trimmingCharacters(in: .whitespaces)
        guard !t.isEmpty else { return nil }
        let a = ISO8601DateFormatter(); a.formatOptions = [.withInternetDateTime]
        if let d = a.date(from: t) { return d }
        let b = ISO8601DateFormatter(); b.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return b.date(from: t)
    }
}
