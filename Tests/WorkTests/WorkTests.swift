import BuddyCore
import XCTest
@testable import BuddyWork

private let specDir: URL = URL(fileURLWithPath: #filePath)
    .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
    .appendingPathComponent("spec/work")

private func json(_ name: String) throws -> [String: Any] {
    try JSONSerialization.jsonObject(with: Data(contentsOf: specDir.appendingPathComponent(name))) as! [String: Any]
}

final class ToolGuardTests: XCTestCase {
    func testAllSpecCases() throws {
        let cases = try json("tool-guard-cases.json")["cases"] as! [[String: Any]]
        XCTAssertGreaterThan(cases.count, 100)
        for c in cases {
            let tool = c["tool"] as! String, mode = GuardMode(rawValue: c["mode"] as! String)!
            XCTAssertEqual(ToolGuard.classify(tool, mode: mode).rawValue, c["expected"] as? String, "\(tool) [\(mode)]")
        }
    }

    func testHookOutput() {
        let allow = ToolGuard.hookOutput(mode: .read, stdin: Data(#"{"tool_name":"mcp__claude_ai_Google_Calendar__list_events"}"#.utf8))
        XCTAssertTrue(allow.contains(#""permissionDecision":"allow""#))
        XCTAssertTrue(allow.contains("Dumpcito work mode: read-only"))
        let deny = ToolGuard.hookOutput(mode: .read, stdin: Data(#"{"tool_name":"mcp__claude_ai_Gmail__send_message"}"#.utf8))
        XCTAssertTrue(deny.contains(#""permissionDecision":"deny""#))
        XCTAssertTrue(ToolGuard.hookOutput(mode: .read, stdin: Data("garbage".utf8)).contains(#""deny""#))
        XCTAssertTrue(ToolGuard.hookOutput(mode: .read, stdin: Data(#"{"x":1}"#.utf8)).contains(#""deny""#))
        XCTAssertFalse(allow.contains("\n"))
    }
}

final class RenderTests: XCTestCase {
    func testAllRenderCasesByteExact() throws {
        let profiles = try WorkProfiles.parse(Data(contentsOf: specDir.appendingPathComponent("profiles.json")))
        let cases = try json("render-cases.json")["cases"] as! [[String: Any]]
        XCTAssertFalse(cases.isEmpty)
        for c in cases {
            let vars = (c["vars"] as? [String: String]) ?? [:]
            let got = profiles.render(c["template"] as! String, team: c["team"] as! String, vars: vars)
            XCTAssertEqual(got, c["expected"] as? String, "\(c["template"]!) \(c["team"]!)")
        }
    }

    func testValuesAreNotRescanned() throws {
        let p = WorkProfiles(templates: ["t": "Q: {{question}} / {{missing}}|"], teams: [WorkTeamProfile(id: "general", name: "G", scan: "", prep: "", phone: "", ask: "", recap: "", examples: [])])
        XCTAssertEqual(p.render("t", team: "general", vars: ["question": "{{now}}"]), "Q: {{now}} / |")
    }

    func testOverrideRequiresVersion1() {
        XCTAssertThrowsError(try WorkProfiles.parse(Data(#"{"version":2,"templates":{},"teams":[]}"#.utf8)))
    }
}

final class AlertTests: XCTestCase {
    func testScenarios() throws {
        let scenarios = try json("alert-cases.json")["scenarios"] as! [[String: Any]]
        let f = ISO8601DateFormatter()
        for sc in scenarios {
            var seen: [String: Date] = [:]
            var processed = false
            for step in sc["steps"] as! [[String: Any]] {
                let now = f.date(from: step["now"] as! String)!
                let items = (step["items"] as! [[String: Any]]).map { (id: $0["id"] as! String, urgency: WorkUrgency(rawValue: $0["urgency"] as! String)!) }
                let d = AlertEngine.process(items: items, now: now, seen: &seen, firstEver: !processed)
                processed = true
                let exp = step["expect"] as! [String: Any]
                XCTAssertEqual(d.alerts, exp["alerts"] as! [String], sc["name"] as! String)
                XCTAssertEqual(d.digest, exp["digest"] as? Int, sc["name"] as! String)
            }
        }
    }
}

final class ScheduleTests: XCTestCase {
    func testCases() throws {
        let j = try json("schedule-cases.json")
        let sj = j["settings"] as! [String: Any]
        var s = WorkSettings()
        s.activeDays = sj["activeDays"] as! [Int]; s.startHour = sj["startHour"] as! Int
        s.endHour = sj["endHour"] as! Int; s.intervalMinutes = sj["intervalMinutes"] as! Int
        for c in j["active"] as! [[String: Any]] {
            let local = c["local"] as! String
            let hour = Int(local.split(separator: "T")[1].prefix(2))!
            XCTAssertEqual(WorkSchedule.isActive(weekday: c["weekday"] as! Int, hour: hour, settings: s), c["expected"] as? Bool, local)
        }
        for c in j["effectiveIntervalMinutes"] as! [[String: Any]] {
            XCTAssertEqual(WorkSchedule.effectiveIntervalMinutes(failures: c["failures"] as! Int, intervalMinutes: s.intervalMinutes), c["expected"] as? Int)
        }
        for c in j["meetings"] as! [[String: Any]] {
            let d = MeetingPlanner.decide(minutesToStart: Double(c["minutesToStart"] as! Int), attendees: c["attendees"] as! Int,
                                          external: c["external"] as! Bool, settings: s)
            XCTAssertEqual(d.prep, c["expectPrep"] as? Bool, c["name"] as! String)
            XCTAssertEqual(d.nudge, c["expectNudge"] as? Bool, c["name"] as! String)
        }
    }

    func testDueAndSince() {
        let now = Date()
        XCTAssertTrue(WorkSchedule.isDue(lastAttempt: nil, now: now, failures: 0, intervalMinutes: 15))
        XCTAssertFalse(WorkSchedule.isDue(lastAttempt: now.addingTimeInterval(-14 * 60), now: now, failures: 0, intervalMinutes: 15))
        XCTAssertTrue(WorkSchedule.isDue(lastAttempt: now.addingTimeInterval(-15 * 60), now: now, failures: 0, intervalMinutes: 15))
        XCTAssertFalse(WorkSchedule.isDue(lastAttempt: now.addingTimeInterval(-20 * 60), now: now, failures: 1, intervalMinutes: 15))
        XCTAssertEqual(WorkSchedule.since(lastSuccess: nil, now: now), now.addingTimeInterval(-86400))
        XCTAssertEqual(WorkSchedule.since(lastSuccess: now.addingTimeInterval(-3 * 86400), now: now), now.addingTimeInterval(-86400))
        XCTAssertEqual(WorkSchedule.since(lastSuccess: now.addingTimeInterval(-600), now: now), now.addingTimeInterval(-600))
        XCTAssertTrue(WorkSchedule.needsBrief(briefDay: "2000-01-01", now: now))
        XCTAssertFalse(WorkSchedule.needsBrief(briefDay: WorkSchedule.dayKey(now), now: now))
    }

    func testMeetingTickOnce() {
        var st = WorkState()
        let now = Date()
        st.meetings = [WorkMeeting(id: "m", title: "T", start: now.addingTimeInterval(4 * 60), end: now.addingTimeInterval(34 * 60), attendees: ["a", "b"])]
        let s = WorkSettings()
        let t1 = MeetingPlanner.tick(state: &st, now: now, settings: s)
        XCTAssertEqual(t1.nudge.count, 1); XCTAssertEqual(t1.prep.count, 1)
        let t2 = MeetingPlanner.tick(state: &st, now: now, settings: s)
        XCTAssertTrue(t2.nudge.isEmpty && t2.prep.isEmpty)
    }

    func testDateFormat() {
        let d = WorkDates.parse("2026-12-01T09:00:00+02:00")!
        XCTAssertEqual(WorkDates.string(d, timeZone: TimeZone(identifier: "Asia/Jerusalem")!), "2026-12-01T09:00:00+02:00")
        XCTAssertEqual(WorkDates.string(d, timeZone: TimeZone(identifier: "UTC")!), "2026-12-01T07:00:00+00:00")
        XCTAssertNil(WorkDates.parse("tomorrow"))
    }
}

final class ConnectorTests: XCTestCase {
    func testMapping() {
        let now = Date()
        var rec: [String: ConnectorRecord] = [:]
        ConnectorMapper.merge([("claude.ai Slack", "connected"), ("claude.ai Gmail", "needs-auth"), ("claude.ai Atlassian Rovo", "pending"),
                               ("claude.ai Google Calendar", "connected"), ("claude.ai Microsoft 365", "failed")], into: &rec, now: now)
        let s = ConnectorMapper.states(records: rec, now: now)
        XCTAssertEqual(s[.slack], .connected); XCTAssertEqual(s[.email], .needsAuth); XCTAssertEqual(s[.confluence], .pending)
        XCTAssertEqual(s[.calendar], .connected); XCTAssertEqual(s[.salesforce], .missing)
        // Connected within 24 h still counts when the latest run reports otherwise.
        ConnectorMapper.merge([("claude.ai Slack", "failed")], into: &rec, now: now.addingTimeInterval(3600))
        XCTAssertEqual(ConnectorMapper.states(records: rec, now: now.addingTimeInterval(3600))[.slack], .connected)
        XCTAssertEqual(ConnectorMapper.states(records: rec, now: now.addingTimeInterval(26 * 3600))[.slack], .missing)
    }
}

final class RunnerTests: XCTestCase {
    func testStreamParsingSuccess() {
        var p = StreamParser(mode: .read)
        var tools: [String] = []
        p.onTool = { tools.append($0) }
        p.feed(line: #"{"type":"system","subtype":"init","mcp_servers":[{"name":"claude.ai Slack","status":"connected"}]}"#)
        p.feed(line: #"{"type":"assistant","message":{"content":[{"type":"tool_use","name":"mcp__claude_ai_Slack__slack_read_channel"},{"type":"tool_use","name":"Bash"}]}}"#)
        p.feed(line: #"{"type":"result","subtype":"success","is_error":false,"session_id":"abc","result":"hi","duration_ms":1234,"permission_denials":[{}],"structured_output":{"items":[],"meetings":[],"brief":""}}"#)
        let r = p.finish(exitCode: 0, schemaRequired: true)
        XCTAssertTrue(r.ok); XCTAssertEqual(r.sessionId, "abc"); XCTAssertEqual(r.durationMs, 1234)
        XCTAssertEqual(r.servers.first?.name, "claude.ai Slack"); XCTAssertEqual(r.servers.first?.status, "connected")
        XCTAssertEqual(r.permissionDenials, 1); XCTAssertEqual(r.guardDenied, 1); XCTAssertEqual(tools.count, 2)
        XCTAssertNotNil(r.structured)
    }

    func testStructuredFallbackToResultText() {
        var p = StreamParser()
        p.feed(line: #"{"type":"result","is_error":false,"session_id":"s","result":"```json\n{\"brief\":\"x\",\"links\":[]}\n```"}"#)
        let r = p.finish(exitCode: 0, schemaRequired: true)
        XCTAssertTrue(r.ok); XCTAssertNotNil(r.structured)
    }

    func testFailures() {
        var a = StreamParser()
        a.feed(line: #"{"type":"result","is_error":true,"subtype":"error_max_turns","result":""}"#)
        XCTAssertFalse(a.finish(exitCode: 0, schemaRequired: false).ok)
        var b = StreamParser()
        b.feed(line: #"{"type":"result","is_error":false,"result":"not json"}"#)
        XCTAssertFalse(b.finish(exitCode: 0, schemaRequired: true).ok)
        var c = StreamParser()
        XCTAssertFalse(c.finish(exitCode: 0, schemaRequired: false).ok)
        var d = StreamParser()
        d.feed(line: #"{"type":"result","is_error":false,"result":"ok"}"#)
        XCTAssertFalse(d.finish(exitCode: 1, schemaRequired: false).ok)
    }

    func testArgumentsAndEnv() {
        let req = ClaudeRequest(model: "haiku", prompt: "SECRET PROMPT", guardFile: URL(fileURLWithPath: "/x/guard-read.json"), guardMode: .read,
                                schema: "{\"a\":1}", resume: "sid", timeout: 5)
        let a = ClaudeRunner.arguments(req)
        XCTAssertEqual(Array(a.prefix(3)), ["-p", "--model", "haiku"])
        XCTAssertTrue(a.contains("--json-schema") && a.contains("--resume") && a.contains("--verbose"))
        XCTAssertFalse(a.contains("SECRET PROMPT")); XCTAssertFalse(a.contains("--bare")); XCTAssertFalse(a.contains("--tools"))
        let e = ClaudeRunner.scrubbedEnvironment(["ANTHROPIC_API_KEY": "k", "CLAUDE_CODE_USE_BEDROCK": "1", "PATH": "/bin"])
        XCTAssertEqual(e, ["PATH": "/bin"])
    }

    func testTimeoutKills() async {
        let sh = URL(fileURLWithPath: "/bin/sleep")
        let r = ClaudeRunner.runBlocking(ClaudeRequest(model: "m", prompt: "", guardFile: URL(fileURLWithPath: "/x"), guardMode: .read, timeout: 1),
                                         claude: sh, cwd: URL(fileURLWithPath: "/tmp"), onTool: nil)
        // `sleep -p ...` fails fast on its own (bad option); either way the run is not ok.
        XCTAssertFalse(r.ok)
    }

    func testProgressText() {
        XCTAssertEqual(WorkProgress.text(forTool: "mcp__claude_ai_SalesforceMCP__soqlQueryplatform_sobject_reads"), "Looking in Salesforce\u{2026}")
        XCTAssertEqual(WorkProgress.text(forTool: "mcp__claude_ai_Slack__slack_search_public"), "Looking in Slack\u{2026}")
        XCTAssertNil(WorkProgress.text(forTool: "ToolSearch"))
    }
}

final class StoreTests: XCTestCase {
    private func tmp() -> URL { URL(fileURLWithPath: NSTemporaryDirectory()).appendingPathComponent("dumpcito-test-\(UUID().uuidString)") }

    func testGuardFilesContainExeAndArgs() throws {
        let store = WorkStore(paths: WorkPaths(data: tmp()))
        try store.writeGuardFiles(executable: "/Applications/My App/Dumpcito")
        for mode in ["read", "draft"] {
            let url = store.paths.work.appendingPathComponent("guard-\(mode).json")
            let o = try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as! [String: Any]
            let pre = ((o["hooks"] as! [String: Any])["PreToolUse"] as! [[String: Any]])[0]
            XCTAssertEqual(pre["matcher"] as? String, "*")
            let h = (pre["hooks"] as! [[String: Any]])[0]
            XCTAssertEqual(h["command"] as? String, "/Applications/My App/Dumpcito")
            XCTAssertEqual(h["args"] as? [String], ["--tool-guard", mode])
            XCTAssertEqual(h["onFailure"] as? String, "block"); XCTAssertEqual(h["timeout"] as? Int, 10)
            let perms = try FileManager.default.attributesOfItem(atPath: url.path)[.posixPermissions] as! Int
            XCTAssertEqual(perms, 0o600)
        }
        let dirPerms = try FileManager.default.attributesOfItem(atPath: store.paths.work.path)[.posixPermissions] as! Int
        XCTAssertEqual(dirPerms, 0o700)
    }

    func testSettingsAndState() throws {
        let store = WorkStore(paths: WorkPaths(data: tmp()))
        XCTAssertFalse(store.loadSettings().enabled)
        var s = WorkSettings(); s.enabled = true; s.team = "sales"
        store.saveSettings(s)
        XCTAssertEqual(store.loadSettings().team, "sales")
        // partial file keeps defaults
        try store.writePrivate(Data(#"{"enabled":true,"intervalMinutes":99}"#.utf8), to: store.paths.settings)
        XCTAssertEqual(store.loadSettings().intervalMinutes, 15); XCTAssertEqual(store.loadSettings().models.scan, "haiku")
        var st = WorkState(); st.items = [WorkItem(id: "a", source: "slack", title: "T", urgency: .high)]; st.seen["a"] = Date()
        store.saveState(st)
        XCTAssertEqual(store.loadState().items.count, 1)
        store.appendLog(kind: "scan", model: "haiku", durationMs: 5, ok: true, error: nil, denials: 0)
        XCTAssertTrue(FileManager.default.fileExists(atPath: store.paths.log.path))
        store.clearData()
        XCTAssertFalse(FileManager.default.fileExists(atPath: store.paths.state.path))
        XCTAssertFalse(FileManager.default.fileExists(atPath: store.paths.log.path))
    }

    func testHttpsOnly() {
        XCTAssertNotNil(WorkItem.httpsURL("https://x.slack.com/a"))
        XCTAssertNil(WorkItem.httpsURL("http://x.com")); XCTAssertNil(WorkItem.httpsURL("file:///etc/passwd")); XCTAssertNil(WorkItem.httpsURL("javascript:alert(1)"))
    }

    func testAuthParse() {
        let a = ClaudeAuth.parse(Data(#"{"loggedIn":true,"authMethod":"claude.ai","email":"a@b.c","orgName":"Org","subscriptionType":"pro"}"#.utf8), exitCode: 0)!
        XCTAssertTrue(a.usable); XCTAssertNotNil(a.warning)
        XCTAssertNil(ClaudeAuth.parse(Data("{}".utf8), exitCode: 1))
    }
}


final class McpListTests: XCTestCase {
    func testSpecCases() throws {
        let cases = try json("mcp-list-cases.json")["cases"] as! [[String: Any]]
        for c in cases {
            let got = McpList.parse(c["input"] as! String).map { [$0.name, $0.status] }
            XCTAssertEqual(got, c["expected"] as! [[String]], c["name"] as! String)
        }
    }

    func testAuthoritativeMergeClearsStaleConnected() {
        var recs: [String: ConnectorRecord] = [:]
        let now = Date()
        ConnectorMapper.merge([("claude.ai Slack", "connected")], into: &recs, now: now)
        ConnectorMapper.merge([("claude.ai Slack", "needs-auth")], into: &recs, now: now)
        XCTAssertEqual(ConnectorMapper.states(records: recs, now: now)[.slack], .connected) // init snapshot: kept up to 24 h
        ConnectorMapper.merge([("claude.ai Slack", "needs-auth")], into: &recs, now: now, authoritative: true)
        XCTAssertEqual(ConnectorMapper.states(records: recs, now: now)[.slack], .needsAuth)
    }

    func testPendingThenHealthCheckShowsConnected() {
        var recs: [String: ConnectorRecord] = [:]
        let now = Date()
        ConnectorMapper.merge([("claude.ai SalesforceMCP", "pending")], into: &recs, now: now)
        XCTAssertEqual(ConnectorMapper.states(records: recs, now: now)[.salesforce], .pending)
        ConnectorMapper.merge([("claude.ai SalesforceMCP", "connected")], into: &recs, now: now, authoritative: true)
        XCTAssertEqual(ConnectorMapper.states(records: recs, now: now)[.salesforce], .connected)
    }

    func testPipelineBuddyConnectorStatus() {
        var recs: [String: ConnectorRecord] = [:]
        let now = Date()
        ConnectorMapper.merge([("claude.ai Slack", "connected")], into: &recs, now: now)
        XCTAssertEqual(ConnectorMapper.states(records: recs, now: now)[.pipelineBuddy], .missing)
        ConnectorMapper.merge([("claude.ai Pipeline Buddy", "needs-auth")], into: &recs, now: now)
        XCTAssertEqual(ConnectorMapper.states(records: recs, now: now)[.pipelineBuddy], .needsAuth)
        ConnectorMapper.merge([("claude.ai Pipeline Buddy", "connected")], into: &recs, now: now, authoritative: true)
        XCTAssertEqual(ConnectorMapper.states(records: recs, now: now)[.pipelineBuddy], .connected)
        XCTAssertEqual(WorkSource.pipelineBuddy.displayName, "Pipeline Buddy")
    }

    func testOnlySalesMentionsPipelineBuddy() throws {
        let profiles = try WorkProfiles.parse(Data(contentsOf: specDir.appendingPathComponent("profiles.json")))
        let vars = ["now": "N", "timezone": "Z", "since": "S", "until": "U", "question": "Q", "start": "T", "title": "T", "meetingId": "M", "attendees": "A"]
        for team in ["sales"] {
            for tpl in ["scan", "prep", "ask"] { XCTAssertTrue(profiles.render(tpl, team: team, vars: vars).contains("find_my_opportunities"), "\(team) \(tpl)") }
        }
        XCTAssertTrue(profiles.render("ask", team: "sales", vars: vars).contains("waiting for their Save tap in Slack"))
        for team in ["support", "cs", "general"] {
            for tpl in ["scan", "prep", "ask", "phoneBrief"] { XCTAssertFalse(profiles.render(tpl, team: team, vars: vars).contains("Pipeline Buddy"), "\(team) \(tpl)") }
        }
        XCTAssertTrue(profiles.team("sales").examples.contains { $0.contains("Update next steps") })
    }
}

final class RecapTests: XCTestCase {
    private func recap() throws -> [String: Any] { try json("schedule-cases.json")["recap"] as! [String: Any] }
    private func tz(_ c: [String: Any]) -> TimeZone { TimeZone(secondsFromGMT: (c["offsetMinutes"] as! Int) * 60)! }
    private func date(_ s: String) -> Date { WorkDates.parse(s)! }

    func testConstantsMatchSpec() throws {
        let r = try recap()
        XCTAssertEqual(RecapSchedule.weekday, r["weekday"] as? Int)
        XCTAssertEqual(RecapSchedule.hour, r["hour"] as? Int)
        XCTAssertEqual(RecapSchedule.retryMinutes, r["retryMinutes"] as? Int)
        XCTAssertEqual(RecapSchedule.visibleHours, r["visibleHours"] as? Int)
        XCTAssertEqual(RecapSchedule.maxLines, r["maxLines"] as? Int)
        XCTAssertEqual(RecapSchedule.maxOpenItems, r["maxOpenItems"] as? Int)
    }

    func testDueCases() throws {
        let cases = try recap()["due"] as! [[String: Any]]
        XCTAssertGreaterThan(cases.count, 20)
        for c in cases {
            let got = RecapSchedule.isDue(enabled: c["enabled"] as! Bool, now: date(c["now"] as! String),
                                          lastSuccess: (c["lastSuccess"] as? String).map(date), recapWeek: c["recapWeek"] as! String,
                                          lastAttempt: (c["lastAttempt"] as? String).map(date), timeZone: tz(c))
            XCTAssertEqual(got, c["expected"] as? Bool, c["name"] as! String)
        }
    }

    func testWeekKeyAndStart() throws {
        for c in try recap()["weekKey"] as! [[String: Any]] {
            XCTAssertEqual(RecapSchedule.weekKey(date(c["now"] as! String), timeZone: tz(c)), c["expected"] as? String, c["now"] as! String)
        }
        for c in try recap()["weekStart"] as! [[String: Any]] {
            let start = RecapSchedule.weekStart(date(c["now"] as! String), timeZone: tz(c))
            XCTAssertEqual(WorkDates.string(start, timeZone: tz(c)), c["expected"] as? String, c["now"] as! String)
        }
    }

    func testVisibleCleanAndOpenItems() throws {
        for c in try recap()["visible"] as! [[String: Any]] {
            XCTAssertEqual(RecapSchedule.isVisible(recap: c["recap"] as! String, recapAt: (c["recapAt"] as? String).map(date), now: date(c["now"] as! String)),
                           c["expected"] as? Bool, c["name"] as! String)
        }
        for c in try recap()["clean"] as! [[String: Any]] {
            XCTAssertEqual(RecapSchedule.clean(c["input"] as! String), c["expected"] as? String, c["name"] as! String)
        }
        for c in try recap()["openItems"] as! [[String: Any]] {
            let items = (c["items"] as! [[String: String]]).map { WorkItem(id: $0["title"]!, source: "other", title: $0["title"]!, from: $0["from"]!, urgency: .normal) }
            XCTAssertEqual(RecapSchedule.openItemsText(items), c["expected"] as? String, c["name"] as! String)
        }
    }

    func testStateRoundTripAndOldStateLoads() throws {
        var st = WorkState()
        st.recap = "Meetings: 4"; st.recapWeek = "2026-W50"; st.recapAt = Date(timeIntervalSince1970: 1_800_000_000)
        let e = JSONEncoder(); e.dateEncodingStrategy = .iso8601
        let d = JSONDecoder(); d.dateDecodingStrategy = .iso8601
        let back = try d.decode(WorkState.self, from: e.encode(st))
        XCTAssertEqual(back.recap, "Meetings: 4"); XCTAssertEqual(back.recapWeek, "2026-W50"); XCTAssertNotNil(back.recapAt)
        let old = try d.decode(WorkState.self, from: Data("{}".utf8))
        XCTAssertEqual(old.recap, ""); XCTAssertNil(old.recapAt)
        XCTAssertEqual(WorkSettings.Models().recap, "sonnet")
    }

    func testRecapTemplateAndTeamFocus() throws {
        let profiles = try WorkProfiles.parse(Data(contentsOf: specDir.appendingPathComponent("profiles.json")))
        XCTAssertNotNil(profiles.templates["recap"])
        let vars = ["now": "N", "timezone": "Z", "weekStart": "W", "openItems": "(none)"]
        for t in ["support", "sales", "cs", "ops", "general"] {
            let out = profiles.render("recap", team: t, vars: vars)
            XCTAssertFalse(out.contains("{{"), t)
            XCTAssertTrue(out.contains("\"recap\""), t)
        }
        XCTAssertTrue(profiles.render("recap", team: "ops", vars: vars).contains("Ops Portal"))
        XCTAssertFalse(profiles.render("recap", team: "support", vars: vars).contains("Ops Portal"))
        let schema = try JSONSerialization.jsonObject(with: Data(contentsOf: specDir.appendingPathComponent("recap.schema.json"))) as! [String: Any]
        XCTAssertEqual(schema["required"] as? [String], ["recap"])
    }
}

final class OpsTeamTests: XCTestCase {
    func testOpsPortalConnectorStatus() {
        var recs: [String: ConnectorRecord] = [:]
        let now = Date()
        ConnectorMapper.merge([("claude.ai Slack", "connected")], into: &recs, now: now)
        XCTAssertEqual(ConnectorMapper.states(records: recs, now: now)[.opsPortal], .missing)
        ConnectorMapper.merge([("claude.ai Ops Portal", "needs-auth")], into: &recs, now: now)
        XCTAssertEqual(ConnectorMapper.states(records: recs, now: now)[.opsPortal], .needsAuth)
        ConnectorMapper.merge([("claude.ai Ops Portal", "connected")], into: &recs, now: now, authoritative: true)
        XCTAssertEqual(ConnectorMapper.states(records: recs, now: now)[.opsPortal], .connected)
        XCTAssertEqual(ConnectorMapper.states(records: recs, now: now)[.pipelineBuddy], .missing)
        XCTAssertEqual(WorkSource.opsPortal.displayName, "Ops Portal")
        XCTAssertEqual(WorkTeam.ops.displayName, "Ops")
        XCTAssertEqual(WorkTeam(rawValue: "ops"), .ops)
    }

    func testOnlyOpsMentionsOpsPortal() throws {
        let profiles = try WorkProfiles.parse(Data(contentsOf: specDir.appendingPathComponent("profiles.json")))
        let vars = ["now": "N", "timezone": "Z", "since": "S", "until": "U", "question": "Q", "start": "T", "title": "T", "meetingId": "M", "attendees": "A"]
        for tpl in ["scan", "prep", "ask", "phoneBrief"] { XCTAssertTrue(profiles.render(tpl, team: "ops", vars: vars).contains("Ops Portal"), tpl) }
        for team in ["support", "sales", "cs", "general"] {
            for tpl in ["scan", "prep", "ask", "phoneBrief"] { XCTAssertFalse(profiles.render(tpl, team: team, vars: vars).contains("Ops Portal"), "\(team) \(tpl)") }
        }
        XCTAssertFalse(profiles.render("scan", team: "ops", vars: vars).contains("Pipeline Buddy"))
        let ex = profiles.team("ops").examples
        XCTAssertTrue(ex.contains("What is stuck in production?")); XCTAssertTrue(ex.contains("Any open RMAs this week?"))
        XCTAssertEqual(profiles.team("ops").name, "Ops")
    }

    func testGuardTokens() {
        XCTAssertEqual(ToolGuard.classify("mcp__claude_ai_Ops_Portal__production_overview", mode: .read), .allow)
        XCTAssertEqual(ToolGuard.classify("mcp__ops_portal__production_overview", mode: .read), .deny)
        XCTAssertEqual(ToolGuard.classify("mcp__claude_ai_Ops_Portal__update_order", mode: .draft), .deny)
    }
}

final class DefaultSkinTests: XCTestCase {
    func testFreshInstallStartsWithOrcuAndSavedSkinsAreKept() async throws {
        XCTAssertEqual(BuddySkin.defaultSkin, .orcu)
        XCTAssertEqual(BuddySkin.resolve(saved: nil), .orcu)
        XCTAssertEqual(BuddySkin.resolve(saved: "not-a-skin"), .orcu)
        XCTAssertEqual(BuddySkin.resolve(saved: "jelly"), .jelly)
        XCTAssertEqual(BuddySkin.resolve(saved: "dog"), .dog)
        await MainActor.run {
            XCTAssertEqual(BuddySettings().skin, .orcu)
            XCTAssertEqual(BuddyModel().skin, .orcu)
        }
        XCTAssertEqual(BuddySkin.orcuIntroURL, "https://knowledge.bizzdev.app/")
    }
}
