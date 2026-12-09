import AppKit
import BuddyCore
import BuddyWork
import Foundation

/// Work mode in the app: the scheduler loop, scans, preps, asks, and the mapping from results to moods.
/// All Claude work goes through `WorkEngine`, the same code path as `--work-run`.
@MainActor
final class WorkController {
    private let model: BuddyModel
    private let settings: BuddySettings
    private let store = WorkStore()
    private var engine: WorkEngine?
    private var claudeURL: URL?
    private var profiles: WorkProfiles?
    private var loop: Task<Void, Never>?
    private var scanning = false
    private var lastSessionId = ""
    private var askToken = 0
    private var wakeObserver: NSObjectProtocol?
    private var applying = false
    private var recapRunning = false

    /// Show a mood now, or after the user is done with what they are doing. (mood, sound, seconds)
    var alert: (BuddyMood, BuddySound, TimeInterval) -> Void = { _, _, _ in }
    var transient: (BuddyMood, TimeInterval) -> Void = { _, _ in }
    var currentMood: () -> BuddyMood = { .idle }
    var clearMood: () -> Void = {}

    init(model: BuddyModel, settings: BuddySettings) {
        self.model = model
        self.settings = settings
        wire()
    }

    var isEnabled: Bool { store.loadSettings().enabled }

    // MARK: Start

    func start() {
        do { try WorkEngine.prepare(store: store, executable: Bundle.main.executablePath ?? CommandLine.arguments[0]) }
        catch { NSLog("Dumpcito work: setup failed: \(error.localizedDescription)") }
        let s = store.loadSettings()
        apply(settings: s)
        loadState()
        Task { await refreshClaude() }
        wakeObserver = NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { [weak self] _ in
            Task { @MainActor in
                try? await Task.sleep(for: .seconds(8))
                await self?.runScan(manual: false)
            }
        }
        startLoop()
    }

    private func apply(settings s: WorkSettings) {
        applying = true
        defer { applying = false }
        model.workOn = s.enabled
        settings.workOn = s.enabled
        settings.workTeam = WorkTeam(rawValue: s.team) ?? .general
    }

    /// Called when the menu switches change.
    func settingsChanged() {
        guard !applying else { return }
        var s = store.loadSettings()
        let wasOn = s.enabled
        s.enabled = settings.workOn
        s.team = settings.workTeam.rawValue
        store.saveSettings(s)
        model.workOn = s.enabled
        if s.enabled && !wasOn {
            Task { await refreshClaude(); await runScan(manual: true) }
            startLoop()
        }
        if !s.enabled {
            loop?.cancel(); loop = nil
            model.nextMeeting = nil
        }
    }

    private func wire() {
        model.onOpenURL = { url in
            guard url.scheme?.lowercased() == "https" else { return }
            NSWorkspace.shared.open(url)
        }
        model.onCopy = { text in
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(text, forType: .string)
        }
        model.onAsk = { [weak self] text in self?.ask(text, resume: nil) }
        model.onFollowUp = { [weak self] text in
            guard let self else { return }
            self.ask(text, resume: self.lastSessionId)
        }
        model.onDismissAsk = { [weak self] in
            guard let self else { return }
            self.askToken += 1
            self.model.ask = .idle
            self.lastSessionId = ""
            switch self.currentMood() {
            case .askThinking, .askAnswer: self.clearMood()
            default: break
            }
        }
        model.onPrep = { [weak self] m in self?.manualPrep(m.id) }
    }

    // MARK: State

    private func loadState() {
        let st = store.loadState()
        model.workItems = st.items
        model.workPreps = st.preps
        model.workBrief = st.briefDay == WorkSchedule.dayKey(Date()) ? st.brief : ""
        refreshRecap(st)
        model.connectors = ConnectorMapper.states(records: st.connectors, now: Date())
        settings.workConnectors = model.connectors
        refreshNextMeeting(st)
    }

    /// The Friday recap stays visible for 72 hours after it was made.
    private func refreshRecap(_ st: WorkState? = nil) {
        let s = st ?? store.loadState()
        let text = RecapSchedule.isVisible(recap: s.recap, recapAt: s.recapAt, now: Date()) ? s.recap : ""
        if model.workRecap != text { model.workRecap = text }
        if text.isEmpty { model.workRecapOpen = false }
    }

    private func runRecapIfDue() async {
        guard model.workOn, !recapRunning, let engine, isSignedIn, engine.recapDue() else { return }
        recapRunning = true
        defer { recapRunning = false }
        let r = await engine.recap()
        refreshRecap()
        if r.ok { alert(.workRecap(r.text), .finished, 30) }
    }

    private func refreshNextMeeting(_ st: WorkState? = nil) {
        guard model.workOn else { return }
        let state = st ?? store.loadState()
        let now = Date()
        let upcoming = state.meetings.filter { $0.end > now }.sorted { $0.start < $1.start }
        model.nextMeeting = upcoming.first?.meetingEvent
        model.workMeetings = upcoming.map(\.meetingEvent)
    }

    func clearData() {
        store.clearData()
        model.workItems = []; model.workBrief = ""; model.workRecap = ""; model.workRecapOpen = false; model.workPreps = [:]; model.shownPrepID = nil
        model.ask = .idle; model.workError = nil; model.nextMeeting = nil; model.workMeetings = []
        model.connectors = [:]; settings.workConnectors = [:]
        transient(.sent("Work data cleared"), 3)
    }

    // MARK: Claude status

    func refreshClaude() async {
        let found = await Task.detached { () -> (URL?, ClaudeAuth?) in
            guard let url = ClaudeLocator.locate() else { return (nil, nil) }
            return (url, ClaudeLocator.authStatus(claude: url))
        }.value
        claudeURL = found.0
        if let url = found.0 {
            if engine?.claude != url { engine = WorkEngine(store: store, claude: url) }
        } else { engine = nil }
        switch (found.0, found.1) {
        case (nil, _): settings.workClaude = .missing
        case let (_, auth?) where auth.usable: settings.workClaude = .signedIn(email: auth.email, org: auth.orgName, warning: auth.warning)
        default: settings.workClaude = .signedOut
        }
    }

    var isSignedIn: Bool { if case .signedIn = settings.workClaude { true } else { false } }

    func installClaude() {
        _ = ClaudeLocator.openCommandFile(named: "install-claude.command", command: ClaudeLocator.installCommand, store: store)
    }

    func signIn() {
        guard let url = claudeURL else { return }
        _ = ClaudeLocator.openCommandFile(named: "sign-in.command", command: ClaudeLocator.signInCommand(claude: url), store: store)
    }

    func openConnectors() {
        if let u = URL(string: "https://claude.ai/settings/connectors") { NSWorkspace.shared.open(u) }
    }

    func copyPhonePrompt() {
        guard let p = try? WorkResources.loadProfiles(paths: store.paths) else { return }
        let text = p.render("phoneBrief", team: settings.workTeam.rawValue, vars: [:])
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text, forType: .string)
    }

    func checkConnections() {
        guard !settings.workChecking else { return }
        settings.workChecking = true
        Task {
            if engine == nil { await refreshClaude() }
            if let engine {
                let r = await engine.check()
                model.connectors = r.states
                settings.workConnectors = r.states
            }
            settings.workChecking = false
        }
    }

    /// Finishing setup: enable work mode with the picked team, then the first scan (at most one digest).
    func finishSetup() {
        var s = store.loadSettings()
        s.enabled = true
        s.team = settings.workTeam.rawValue
        store.saveSettings(s)
        apply(settings: s)
        startLoop()
        Task { await refreshClaude(); await runScan(manual: true) }
    }

    // MARK: Loop

    private func startLoop() {
        guard loop == nil else { return }
        loop = Task { [weak self] in
            try? await Task.sleep(for: .seconds(10))   // shortly after launch
            while !Task.isCancelled {
                guard let self else { return }
                await self.tick(runScan: true)
                try? await Task.sleep(for: .seconds(30))
            }
        }
    }

    private func tick(runScan doScan: Bool) async {
        guard model.workOn, let engine else {
            if model.workOn, engine == nil { await refreshClaude() }
            return
        }
        refreshNextMeeting()
        refreshRecap()
        let t = engine.meetingTick()
        for m in t.nudge { alert(.meetingSoon(m.meetingEvent), .meeting, 120) }
        for m in t.prep { Task { await self.runPrep(m, announce: true) } }
        if doScan { await runScan(manual: false) }
        await runRecapIfDue()
    }

    // MARK: Scan

    func runScan(manual: Bool) async {
        guard model.workOn, !scanning else { return }
        if engine == nil { await refreshClaude() }
        guard let engine else {
            if manual { transient(.error("Claude is not installed. Open Set up from the menu."), 8) }
            return
        }
        let now = Date()
        guard WorkSchedule.shouldScan(settings: store.loadSettings(), state: store.loadState(), now: now, manual: manual) else { return }
        if !manual, !isSignedIn { return }
        scanning = true
        model.workScanning = true
        let outcome = await engine.scan(manual: manual, now: now)
        scanning = false
        model.workScanning = false
        let st = store.loadState()
        model.connectors = ConnectorMapper.states(records: st.connectors, now: Date())
        settings.workConnectors = model.connectors
        guard outcome.ok else {
            model.workError = "Last check failed. Dumpcito will retry."
            if manual { transient(.error(outcome.error ?? "The check failed."), 8) }
            return
        }
        model.workError = nil
        model.workItems = outcome.items
        model.workPreps = st.preps
        if !st.brief.isEmpty, st.briefDay == WorkSchedule.dayKey(Date()) { model.workBrief = st.brief }
        refreshNextMeeting(st)
        present(outcome)
    }

    private func present(_ o: ScanOutcome) {
        let alerts = o.alerts
        let digest = o.digest
        let brief = o.newBrief
        Task { @MainActor in
            if let n = digest { alert(.workDigest(n), .needsYou, 20); await waitGone() }
            for item in alerts {
                alert(.workItem(WorkItem(id: item.id, source: item.source, title: item.title, detail: item.detail, from: item.from,
                                         url: item.url, urgency: item.urgency, at: item.at)),
                      item.urgency == .high ? .needsYou : .finished, 30)
                await waitGone()
            }
            if let b = brief { alert(.workBrief(b), .finished, 30) }
        }
    }

    /// Waits until the current alert is dismissed or replaced (at most 30 s), so alerts show one by one.
    private func waitGone() async {
        let start = Date()
        let shown = currentMood()
        try? await Task.sleep(for: .seconds(1))
        while Date().timeIntervalSince(start) < 30, currentMood() == shown { try? await Task.sleep(for: .milliseconds(500)) }
    }

    // MARK: Prep

    private func manualPrep(_ id: String) {
        guard let m = store.loadState().meetings.first(where: { $0.id == id }) else { return }
        Task { await runPrep(m, announce: false) }
    }

    private func runPrep(_ m: WorkMeeting, announce: Bool) async {
        guard let engine, !model.workPrepRunning.contains(m.id) else { return }
        model.workPrepRunning.insert(m.id)
        let r = await engine.prep(m)
        model.workPrepRunning.remove(m.id)
        guard r.ok, let prep = r.prep else {
            if !announce { transient(.error(r.error ?? "Could not prepare"), 8) }
            return
        }
        model.workPreps[m.id] = prep
        if announce { alert(.workPrep(meetingID: m.id, title: m.title), .finished, 30) } else { model.shownPrepID = m.id }
    }

    // MARK: Ask

    func ask(_ text: String, resume: String?) {
        let q = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !q.isEmpty else { return }
        askToken += 1
        let token = askToken
        model.ask = .thinking(progress: "Asking Claude\u{2026}")
        transient(.askThinking("Asking Claude\u{2026}"), 0)
        Task {
            if engine == nil { await refreshClaude() }
            guard let engine else {
                finishAsk(token: token, error: "Claude is not installed. Open Set up from the menu.")
                return
            }
            let r = await engine.ask(q, resume: resume) { [weak self] progress in
                Task { @MainActor in
                    guard let self, token == self.askToken else { return }
                    self.model.ask = .thinking(progress: progress)
                    if case .askThinking = self.currentMood() { self.transient(.askThinking(progress), 0) }
                }
            }
            guard token == askToken else { return }
            if r.ok {
                lastSessionId = r.sessionId
                model.ask = .answer(text: r.text)
                transient(.askAnswer(r.text), 0)
            } else {
                finishAsk(token: token, error: r.error ?? "Claude did not answer.")
            }
        }
    }

    private func finishAsk(token: Int, error: String) {
        guard token == askToken else { return }
        model.ask = .failed(error)
        transient(.error(error), 8)
    }
}
