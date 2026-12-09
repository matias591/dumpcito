import BuddyCore
import Foundation

public struct WorkPaths: Sendable {
    public let data: URL
    public init(data: URL) { self.data = data }
    public static var `default`: WorkPaths {
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        return WorkPaths(data: base.appendingPathComponent("Dumpcito", isDirectory: true))
    }
    public var work: URL { data.appendingPathComponent("work", isDirectory: true) }
    public var run: URL { work.appendingPathComponent("run", isDirectory: true) }
    public var guardRead: URL { work.appendingPathComponent("guard-read.json") }
    public var guardDraft: URL { work.appendingPathComponent("guard-draft.json") }
    public var settings: URL { work.appendingPathComponent("settings.json") }
    public var state: URL { work.appendingPathComponent("state.json") }
    public var log: URL { work.appendingPathComponent("work.log") }
    public var profilesOverride: URL { work.appendingPathComponent("profiles.json") }
    public func guardFile(_ mode: GuardMode) -> URL { mode == .read ? guardRead : guardDraft }
}

public struct WorkSettings: Codable, Equatable, Sendable {
    public struct Models: Codable, Equatable, Sendable {
        public var scan = "haiku", prep = "sonnet", ask = "sonnet", recap = "sonnet"
        public init() {}
        public init(from d: Decoder) throws {
            let c = try d.container(keyedBy: K.self)
            scan = try c.decodeIfPresent(String.self, forKey: .scan) ?? "haiku"
            prep = try c.decodeIfPresent(String.self, forKey: .prep) ?? "sonnet"
            ask = try c.decodeIfPresent(String.self, forKey: .ask) ?? "sonnet"
            recap = try c.decodeIfPresent(String.self, forKey: .recap) ?? "sonnet"
        }
        enum K: String, CodingKey { case scan, prep, ask, recap }
    }
    public var enabled = false
    public var team = "general"
    public var intervalMinutes = 15
    public var activeDays = [1, 2, 3, 4, 5]
    public var startHour = 8
    public var endHour = 19
    public var prepLeadMinutes = 20
    public var meetingNudgeMinutes = 5
    public var models = Models()

    public init() {}
    public init(from d: Decoder) throws {
        let c = try d.container(keyedBy: K.self)
        let def = WorkSettings()
        enabled = try c.decodeIfPresent(Bool.self, forKey: .enabled) ?? def.enabled
        team = try c.decodeIfPresent(String.self, forKey: .team) ?? def.team
        let iv = try c.decodeIfPresent(Int.self, forKey: .intervalMinutes) ?? def.intervalMinutes
        intervalMinutes = [10, 15, 30, 60].contains(iv) ? iv : 15
        activeDays = try c.decodeIfPresent([Int].self, forKey: .activeDays) ?? def.activeDays
        startHour = try c.decodeIfPresent(Int.self, forKey: .startHour) ?? def.startHour
        endHour = try c.decodeIfPresent(Int.self, forKey: .endHour) ?? def.endHour
        prepLeadMinutes = try c.decodeIfPresent(Int.self, forKey: .prepLeadMinutes) ?? def.prepLeadMinutes
        meetingNudgeMinutes = try c.decodeIfPresent(Int.self, forKey: .meetingNudgeMinutes) ?? def.meetingNudgeMinutes
        models = try c.decodeIfPresent(Models.self, forKey: .models) ?? Models()
    }
    enum K: String, CodingKey { case enabled, team, intervalMinutes, activeDays, startHour, endHour, prepLeadMinutes, meetingNudgeMinutes, models }
}

public struct WorkMeeting: Identifiable, Codable, Hashable, Sendable {
    public let id: String
    public var title: String
    public var start: Date
    public var end: Date
    public var joinUrl: String
    public var attendees: [String]
    public var external: Bool
    public init(id: String, title: String, start: Date, end: Date, joinUrl: String = "", attendees: [String] = [], external: Bool = false) {
        self.id = id; self.title = title; self.start = start; self.end = end
        self.joinUrl = joinUrl; self.attendees = attendees; self.external = external
    }
    public var meetingEvent: MeetingEvent {
        MeetingEvent(id: id, title: title, start: start, end: end, joinURL: WorkItem.httpsURL(joinUrl), location: nil)
    }
}

public struct ConnectorRecord: Codable, Equatable, Sendable {
    public var status: String
    public var statusAt: Date
    public var connectedAt: Date?
}

public struct WorkState: Codable, Sendable {
    public var seen: [String: Date] = [:]
    public var scansProcessed = false
    public var items: [WorkItem] = []
    public var meetings: [WorkMeeting] = []
    public var preps: [String: WorkPrep] = [:]
    public var prepAttempted: Set<String> = []
    public var nudged: Set<String> = []
    public var brief = ""
    public var briefDay = ""        // local yyyy-MM-dd of the last brief made
    public var recap = ""           // the Friday recap text ("what I handled this week")
    public var recapWeek = ""       // ISO week key (2026-W50) of the last recap made
    public var recapAt: Date?       // when it was made; it shows for 72 h
    public var recapAttempt: Date?  // last recap attempt, for the 60 min retry spacing
    public var unavailable: [String] = []
    public var connectors: [String: ConnectorRecord] = [:]
    public var lastAttempt: Date?
    public var lastSuccess: Date?
    public var failures = 0
    public init() {}

    public init(from d: Decoder) throws {
        let c = try d.container(keyedBy: K.self)
        seen = try c.decodeIfPresent([String: Date].self, forKey: .seen) ?? [:]
        scansProcessed = try c.decodeIfPresent(Bool.self, forKey: .scansProcessed) ?? false
        items = try c.decodeIfPresent([WorkItem].self, forKey: .items) ?? []
        meetings = try c.decodeIfPresent([WorkMeeting].self, forKey: .meetings) ?? []
        preps = try c.decodeIfPresent([String: WorkPrep].self, forKey: .preps) ?? [:]
        prepAttempted = try c.decodeIfPresent(Set<String>.self, forKey: .prepAttempted) ?? []
        nudged = try c.decodeIfPresent(Set<String>.self, forKey: .nudged) ?? []
        brief = try c.decodeIfPresent(String.self, forKey: .brief) ?? ""
        briefDay = try c.decodeIfPresent(String.self, forKey: .briefDay) ?? ""
        recap = try c.decodeIfPresent(String.self, forKey: .recap) ?? ""
        recapWeek = try c.decodeIfPresent(String.self, forKey: .recapWeek) ?? ""
        recapAt = try c.decodeIfPresent(Date.self, forKey: .recapAt)
        recapAttempt = try c.decodeIfPresent(Date.self, forKey: .recapAttempt)
        unavailable = try c.decodeIfPresent([String].self, forKey: .unavailable) ?? []
        connectors = try c.decodeIfPresent([String: ConnectorRecord].self, forKey: .connectors) ?? [:]
        lastAttempt = try c.decodeIfPresent(Date.self, forKey: .lastAttempt)
        lastSuccess = try c.decodeIfPresent(Date.self, forKey: .lastSuccess)
        failures = try c.decodeIfPresent(Int.self, forKey: .failures) ?? 0
    }
    enum K: String, CodingKey {
        case seen, scansProcessed, items, meetings, preps, prepAttempted, nudged, brief, briefDay, unavailable, connectors
        case recap, recapWeek, recapAt, recapAttempt
        case lastAttempt, lastSuccess, failures
    }
}

/// JSON files under `<data>/work`, directories 0700 and files 0600. Thread-safe through a lock.
public final class WorkStore: @unchecked Sendable {
    public let paths: WorkPaths
    private let lock = NSLock()

    public init(paths: WorkPaths = .default) { self.paths = paths }

    private static let encoder: JSONEncoder = {
        let e = JSONEncoder()
        e.dateEncodingStrategy = .iso8601
        e.outputFormatting = [.prettyPrinted, .sortedKeys]
        return e
    }()
    private static let decoder: JSONDecoder = {
        let d = JSONDecoder()
        d.dateDecodingStrategy = .iso8601
        return d
    }()

    public func ensureDirectories() throws {
        let fm = FileManager.default
        for dir in [paths.data, paths.work, paths.run] {
            try fm.createDirectory(at: dir, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
            try? fm.setAttributes([.posixPermissions: 0o700], ofItemAtPath: dir.path)
        }
    }

    public func writePrivate(_ data: Data, to url: URL) throws {
        try ensureDirectories()
        try data.write(to: url, options: .atomic)
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
    }

    public func loadSettings() -> WorkSettings {
        lock.lock(); defer { lock.unlock() }
        guard let d = try? Data(contentsOf: paths.settings), let s = try? Self.decoder.decode(WorkSettings.self, from: d) else { return WorkSettings() }
        return s
    }

    public func saveSettings(_ s: WorkSettings) {
        lock.lock(); defer { lock.unlock() }
        if let d = try? Self.encoder.encode(s) { try? writePrivate(d, to: paths.settings) }
    }

    public func loadState() -> WorkState {
        lock.lock(); defer { lock.unlock() }
        guard let d = try? Data(contentsOf: paths.state), let s = try? Self.decoder.decode(WorkState.self, from: d) else { return WorkState() }
        return s
    }

    public func saveState(_ s: WorkState) {
        lock.lock(); defer { lock.unlock() }
        if let d = try? Self.encoder.encode(s) { try? writePrivate(d, to: paths.state) }
    }

    /// One line per run, last 300 kept. Never prompt or answer content.
    public func appendLog(kind: String, model: String, durationMs: Int, ok: Bool, error: String?, denials: Int, now: Date = Date()) {
        lock.lock(); defer { lock.unlock() }
        let t = ISO8601DateFormatter().string(from: now)
        var line = "\(t) \(kind) \(model) \(durationMs)ms \(ok ? "ok" : "error") denials=\(denials)"
        if !ok, let error { line += " " + String(error.replacingOccurrences(of: "\n", with: " ").prefix(120)) }
        var lines = ((try? String(contentsOf: paths.log, encoding: .utf8)) ?? "").split(separator: "\n").map(String.init)
        lines.append(line)
        if lines.count > 300 { lines.removeFirst(lines.count - 300) }
        try? writePrivate(Data((lines.joined(separator: "\n") + "\n").utf8), to: paths.log)
    }

    /// Clear work data: state.json and work.log.
    public func clearData() {
        lock.lock(); defer { lock.unlock() }
        try? FileManager.default.removeItem(at: paths.state)
        try? FileManager.default.removeItem(at: paths.log)
    }

    /// Guard settings, rewritten at every launch with the current executable path.
    public func writeGuardFiles(executable: String) throws {
        for mode in [GuardMode.read, .draft] {
            let cmd: [String: Any] = ["type": "command", "command": executable, "args": ["--tool-guard", mode.rawValue],
                                      "timeout": 10, "onFailure": "block"]
            let obj: [String: Any] = ["hooks": ["PreToolUse": [["matcher": "*", "hooks": [cmd]]]]]
            let d = try JSONSerialization.data(withJSONObject: obj, options: [.sortedKeys, .withoutEscapingSlashes])
            try writePrivate(d, to: paths.guardFile(mode))
        }
    }
}
