import BuddyCore
import Foundation

public struct ScanOutcome: Sendable {
    public var ok = false
    public var error: String?
    public var items: [WorkItem] = []
    public var meetings: [WorkMeeting] = []
    public var alerts: [WorkItem] = []
    public var digest: Int?
    public var newBrief: String?
    public var unavailable: [String] = []
    public var run = RunResult()
}

public struct PrepOutcome: Sendable {
    public var ok = false
    public var error: String?
    public var prep: WorkPrep?
    public var meetingId = ""
}

public struct RecapOutcome: Sendable {
    public var ok = false
    public var error: String?
    public var text = ""
}

public struct AskOutcome: Sendable {
    public var ok = false
    public var error: String?
    public var text = ""
    public var sessionId = ""
    public var run = RunResult()
}

public struct CheckOutcome: Sendable {
    public var ok = false
    public var error: String?
    public var states: [WorkSource: ConnectorState] = [:]
    public var run = RunResult()
}

/// Serialises scans and preps (one at a time); asks bypass it.
actor SerialGate {
    private var busy = false
    private var waiters: [CheckedContinuation<Void, Never>] = []
    func enter() async {
        if busy { await withCheckedContinuation { waiters.append($0) } } else { busy = true }
    }
    func leave() {
        if waiters.isEmpty { busy = false } else { waiters.removeFirst().resume() }
    }
}

/// Everything work mode does with Claude. The app and the `--work-run` debug CLI share this code path.
public final class WorkEngine: @unchecked Sendable {
    public let store: WorkStore
    public let claude: URL
    private let gate = SerialGate()
    private let stateLock = NSLock()

    public init(store: WorkStore, claude: URL) { self.store = store; self.claude = claude }

    /// Directories plus guard files for this executable. Call at every launch.
    public static func prepare(store: WorkStore, executable: String) throws {
        try store.ensureDirectories()
        try store.writeGuardFiles(executable: executable)
    }

    private func mutateState<T>(_ f: (inout WorkState) -> T) -> T {
        stateLock.lock(); defer { stateLock.unlock() }
        var s = store.loadState()
        let r = f(&s)
        store.saveState(s)
        return r
    }

    private func execute(kind: String, model: String, prompt: String, mode: GuardMode, schemaName: String?, resume: String? = nil,
                         timeout: TimeInterval, onProgress: (@Sendable (String) -> Void)?) async throws -> RunResult {
        let schema = try schemaName.map { try WorkResources.schema(named: $0) }
        let req = ClaudeRequest(model: model, prompt: prompt, guardFile: store.paths.guardFile(mode), guardMode: mode,
                                schema: schema, resume: resume, timeout: timeout)
        let result = await ClaudeRunner.run(req, claude: claude, cwd: store.paths.run) { name in
            if let p = WorkProgress.text(forTool: name) { onProgress?(p) }
        }
        mutateState { ConnectorMapper.merge(result.servers, into: &$0.connectors, now: Date()) }
        store.appendLog(kind: kind, model: model, durationMs: result.durationMs, ok: result.ok, error: result.error,
                        denials: max(result.permissionDenials, result.guardDenied))
        return result
    }

    private func commonVars(now: Date) -> [String: String] {
        ["now": WorkDates.string(now), "timezone": TimeZone.current.identifier]
    }

    // MARK: Scan

    public func scan(manual: Bool = false, now: Date = Date(), onProgress: (@Sendable (String) -> Void)? = nil) async -> ScanOutcome {
        var out = ScanOutcome()
        let settings = store.loadSettings()
        do {
            let profiles = try WorkResources.loadProfiles(paths: store.paths)
            await gate.enter()
            defer { Task { await gate.leave() } }
            let state = store.loadState()
            mutateState { $0.lastAttempt = now }
            var vars = commonVars(now: now)
            vars["since"] = WorkDates.string(WorkSchedule.since(lastSuccess: state.lastSuccess, now: now))
            vars["until"] = WorkDates.string(WorkSchedule.until(now: now))
            let wantsBrief = WorkSchedule.needsBrief(briefDay: state.briefDay, now: now)
            vars["briefInstruction"] = profiles.render(wantsBrief ? "briefOn" : "briefOff", team: settings.team, vars: [:])
            let prompt = profiles.render("scan", team: settings.team, vars: vars)
            let run = try await execute(kind: "scan", model: settings.models.scan, prompt: prompt, mode: .read,
                                        schemaName: "scan.schema.json", timeout: 240, onProgress: onProgress)
            out.run = run
            guard run.ok, let data = run.structured, let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
                out.error = run.error ?? "Scan result unreadable"
                mutateState { $0.failures += 1 }
                return out
            }
            let items = Self.parseItems(obj["items"])
            let meetings = Self.parseMeetings(obj["meetings"])
            let brief = (obj["brief"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            let unavailable = obj["unavailable"] as? [String] ?? []
            let alertItems: [WorkItem] = mutateState { s in
                let decision = AlertEngine.process(items: items.map { ($0.id, $0.urgency) }, now: now, seen: &s.seen, firstEver: !s.scansProcessed)
                s.scansProcessed = true
                s.items = items; s.meetings = meetings; s.unavailable = unavailable
                if !brief.isEmpty { s.brief = brief; s.briefDay = WorkSchedule.dayKey(now); out.newBrief = brief }
                s.lastSuccess = now; s.failures = 0
                s.preps = s.preps.filter { id, _ in
                    guard let m = meetings.first(where: { $0.id == id }) else { return true }
                    return m.end > now.addingTimeInterval(-24 * 3600)
                }
                out.digest = decision.digest
                return decision.alerts.compactMap { id in items.first { $0.id == id } }
            }
            out.alerts = alertItems
            out.items = items; out.meetings = meetings; out.unavailable = unavailable
            out.ok = true
            // A run only sees connector status at its start; confirm anything not connected with a real health check.
            if connectorStates().values.contains(where: { $0 != .connected }) { await refreshConnectors() }
        } catch {
            out.error = error.localizedDescription
        }
        return out
    }

    static func parseItems(_ any: Any?) -> [WorkItem] {
        var seen = Set<String>()
        return (any as? [[String: Any]] ?? []).compactMap { d in
            guard let id = d["id"] as? String, !id.isEmpty, let title = d["title"] as? String, !title.isEmpty, seen.insert(id).inserted else { return nil }
            return WorkItem(id: id, source: d["source"] as? String ?? "other", title: title, detail: d["detail"] as? String ?? "",
                            from: d["from"] as? String ?? "", url: d["url"] as? String ?? "",
                            urgency: (d["urgency"] as? String).flatMap(WorkUrgency.init(rawValue:)) ?? .normal,
                            at: (d["at"] as? String).flatMap(WorkDates.parse))
        }
    }

    /// Times that do not parse are dropped.
    static func parseMeetings(_ any: Any?) -> [WorkMeeting] {
        (any as? [[String: Any]] ?? []).compactMap { d in
            guard let id = d["id"] as? String, !id.isEmpty, let title = d["title"] as? String,
                  let s = (d["start"] as? String).flatMap(WorkDates.parse), let e = (d["end"] as? String).flatMap(WorkDates.parse) else { return nil }
            return WorkMeeting(id: id, title: title, start: s, end: e, joinUrl: d["joinUrl"] as? String ?? "",
                               attendees: d["attendees"] as? [String] ?? [], external: d["external"] as? Bool ?? false)
        }
    }

    // MARK: Prep

    public func prep(_ meeting: WorkMeeting, now: Date = Date(), onProgress: (@Sendable (String) -> Void)? = nil) async -> PrepOutcome {
        var out = PrepOutcome(meetingId: meeting.id)
        let settings = store.loadSettings()
        do {
            let profiles = try WorkResources.loadProfiles(paths: store.paths)
            await gate.enter()
            defer { Task { await gate.leave() } }
            var vars = commonVars(now: now)
            vars["start"] = WorkDates.string(meeting.start)
            vars["title"] = meeting.title
            vars["meetingId"] = meeting.id
            vars["attendees"] = meeting.attendees.joined(separator: ", ")
            let prompt = profiles.render("prep", team: settings.team, vars: vars)
            let run = try await execute(kind: "prep", model: settings.models.prep, prompt: prompt, mode: .read,
                                        schemaName: "prep.schema.json", timeout: 300, onProgress: onProgress)
            guard run.ok, let d = run.structured, let o = try? JSONSerialization.jsonObject(with: d) as? [String: Any] else {
                out.error = run.error ?? "Prep result unreadable"; return out
            }
            let links = (o["links"] as? [[String: Any]] ?? []).compactMap { l -> WorkLink? in
                guard let t = l["title"] as? String, let u = l["url"] as? String else { return nil }
                return WorkLink(title: t, url: u)
            }
            let prep = WorkPrep(brief: (o["brief"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines), links: links)
            mutateState { $0.preps[meeting.id] = prep }
            out.prep = prep; out.ok = true
        } catch { out.error = error.localizedDescription }
        return out
    }

    // MARK: Recap

    /// Spec: "Friday recap". True when the weekly recap should run now.
    public func recapDue(now: Date = Date()) -> Bool {
        let s = store.loadSettings(), st = store.loadState()
        return RecapSchedule.isDue(enabled: s.enabled, now: now, lastSuccess: st.lastSuccess, recapWeek: st.recapWeek, lastAttempt: st.recapAttempt)
    }

    /// One extra read-only Sonnet run that writes "what I handled this week". Stored next to the brief.
    public func recap(now: Date = Date(), onProgress: (@Sendable (String) -> Void)? = nil) async -> RecapOutcome {
        var out = RecapOutcome()
        let settings = store.loadSettings()
        do {
            let profiles = try WorkResources.loadProfiles(paths: store.paths)
            await gate.enter()
            defer { Task { await gate.leave() } }
            // Re-check inside the gate: a second caller must not run it again.
            guard recapDue(now: now) else { out.error = "Not due"; return out }
            let state = store.loadState()
            mutateState { $0.recapAttempt = now }
            guard profiles.templates["recap"]?.isEmpty == false else { out.error = "The profiles file has no recap template"; return out }
            var vars = commonVars(now: now)
            vars["weekStart"] = WorkDates.string(RecapSchedule.weekStart(now))
            vars["openItems"] = RecapSchedule.openItemsText(state.items)
            let prompt = profiles.render("recap", team: settings.team, vars: vars)
            let run = try await execute(kind: "recap", model: settings.models.recap, prompt: prompt, mode: .read,
                                        schemaName: "recap.schema.json", timeout: 300, onProgress: onProgress)
            guard run.ok, let d = run.structured, let o = try? JSONSerialization.jsonObject(with: d) as? [String: Any] else {
                out.error = run.error ?? "Recap result unreadable"; return out
            }
            let text = RecapSchedule.clean(o["recap"] as? String ?? "")
            guard !text.isEmpty else { out.error = "Recap was empty"; return out }
            mutateState { $0.recap = text; $0.recapWeek = RecapSchedule.weekKey(now); $0.recapAt = now }
            out.text = text; out.ok = true
        } catch { out.error = error.localizedDescription }
        return out
    }

    // MARK: Ask

    public func ask(_ question: String, resume: String? = nil, now: Date = Date(), onProgress: (@Sendable (String) -> Void)? = nil) async -> AskOutcome {
        var out = AskOutcome()
        let settings = store.loadSettings()
        do {
            let profiles = try WorkResources.loadProfiles(paths: store.paths)
            var vars = commonVars(now: now)
            vars["question"] = question
            // A follow-up sends only the new text; the session already holds the context.
            let prompt = (resume?.isEmpty == false) ? question : profiles.render("ask", team: settings.team, vars: vars)
            let run = try await execute(kind: "ask", model: settings.models.ask, prompt: prompt, mode: .draft, schemaName: nil,
                                        resume: resume, timeout: 300, onProgress: onProgress)
            out.run = run
            if run.ok { out.ok = true; out.text = run.text; out.sessionId = run.sessionId } else { out.error = run.error }
        } catch { out.error = error.localizedDescription }
        return out
    }

    // MARK: Check

    /// Real connector health from `claude mcp list` (about 15 s, no model call). Returns false when it gave no usable answer.
    @discardableResult
    func refreshConnectors() async -> Bool {
        let claude = self.claude, cwd = store.paths.run
        let text = await Task.detached { Shell.capture(claude.path, ["mcp", "list"], timeout: 90, env: ClaudeRunner.scrubbedEnvironment(), cwd: cwd) }.value
        let servers = McpList.parse(text.stdout)
        guard text.status == 0, !servers.isEmpty else { return false }
        mutateState { ConnectorMapper.merge(servers, into: &$0.connectors, now: Date(), authoritative: true) }
        return true
    }

    public func check(onProgress: (@Sendable (String) -> Void)? = nil) async -> CheckOutcome {
        var out = CheckOutcome()
        if await refreshConnectors() { out.ok = true; out.states = connectorStates(); return out }
        // `mcp list` gave nothing usable: fall back to a tiny run and read the servers it reports.
        let settings = store.loadSettings()
        do {
            await gate.enter()
            defer { Task { await gate.leave() } }
            let run = try await execute(kind: "check", model: settings.models.scan, prompt: "Reply with OK.", mode: .read,
                                        schemaName: nil, timeout: 120, onProgress: onProgress)
            out.run = run; out.ok = run.ok; out.error = run.error
        } catch { out.error = error.localizedDescription }
        out.states = connectorStates()
        return out
    }

    public func connectorStates(now: Date = Date()) -> [WorkSource: ConnectorState] {
        ConnectorMapper.states(records: store.loadState().connectors, now: now)
    }

    // MARK: Meetings (local, no Claude call)

    public func meetingTick(now: Date = Date()) -> MeetingPlanner.Tick {
        let settings = store.loadSettings()
        return mutateState { MeetingPlanner.tick(state: &$0, now: now, settings: settings) }
    }
}

public enum WorkProgress {
    /// "Looking in Salesforce…" from the tool name's server part.
    public static func text(forTool name: String) -> String? {
        guard name.hasPrefix("mcp__") else { return nil }
        let rest = name.dropFirst(5)
        guard let r = rest.range(of: "__") else { return nil }
        let server = ToolGuard.tokens(String(rest[rest.startIndex..<r.lowerBound])).filter { !["claude", "ai", "mcp"].contains($0) }
        let label: String
        switch server.joined(separator: " ") {
        case let s where s.contains("slack"): label = "Slack"
        case let s where s.contains("gmail"): label = "your email"
        case let s where s.contains("calendar"): label = "your calendar"
        case let s where s.contains("salesforce"): label = "Salesforce"
        case let s where s.contains("atlassian") || s.contains("confluence"): label = "Confluence"
        case let s where s.contains("drive") || s.contains("docs"): label = "Google Drive"
        case "": return nil
        case let s: label = s.capitalized
        }
        return "Looking in \(label)\u{2026}"
    }
}
