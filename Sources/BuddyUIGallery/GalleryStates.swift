import BuddyCore
import BuddyUI
import Foundation

enum GalleryState: String, CaseIterable, Identifiable {
    case demo
    case idle
    case idleBadge
    case meetingSoon
    case listeningEmpty
    case listening
    case listeningLong
    case pickerLive
    case pickerNoLive
    case finished
    case needsYou
    case sent
    case error
    case expanded
    case expandedNotice
    case expandedEmpty
    case workItemHigh
    case workItemNormal
    case workDigest
    case workBrief
    case workPrep
    case askThinking
    case askAnswer
    case forYouPanel
    case forYouPanelPrep
    case forYouPanelAsk
    case forYouEmpty
    case pickerWork
    case setupPurpose
    case setupTeam
    case setupClaudeMissing
    case setupClaudeSignedIn
    case setupConnections
    case setupPhone
    case setupDone

    var id: String { rawValue }

    var title: String {
        switch self {
        case .demo: "Live demo (scripted)"
        case .idle: "Idle"
        case .idleBadge: "Idle, a session needs you"
        case .meetingSoon: "Meeting soon"
        case .listeningEmpty: "Listening, no speech yet"
        case .listening: "Listening"
        case .listeningLong: "Listening, long transcript"
        case .pickerLive: "Picker, live sessions"
        case .pickerNoLive: "Picker, no live (Recent)"
        case .finished: "Session finished"
        case .needsYou: "Session needs you"
        case .sent: "Sent"
        case .error: "Error"
        case .expanded: "Expanded panel"
        case .expandedNotice: "Expanded with notice"
        case .expandedEmpty: "Expanded, nothing going on"
        case .workItemHigh: "Work item, needs you (high)"
        case .workItemNormal: "Work item, for you (normal)"
        case .workDigest: "Work digest, N things for you"
        case .workBrief: "Morning brief ready"
        case .workPrep: "Prep ready"
        case .askThinking: "Ask Claude, thinking"
        case .askAnswer: "Ask Claude, answer (collapsed)"
        case .forYouPanel: "Panel: NEXT, FOR YOU, brief"
        case .forYouPanelPrep: "Panel with meeting prep open"
        case .forYouPanelAsk: "Panel with Ask answer"
        case .forYouEmpty: "Panel: nothing needs you"
        case .pickerWork: "Picker with Ask Claude (work)"
        case .setupPurpose: "Setup: what do you use it for"
        case .setupTeam: "Setup: team"
        case .setupClaudeMissing: "Setup: Claude not installed"
        case .setupClaudeSignedIn: "Setup: Claude signed in"
        case .setupConnections: "Setup: connections"
        case .setupPhone: "Setup: phone"
        case .setupDone: "Setup: done"
        }
    }

    /// Setup states draw the setup window instead of the buddy.
    var isSetup: Bool { rawValue.hasPrefix("setup") }

    @MainActor func makeSettings() -> BuddySettings {
        let s = BuddySettings()
        s.workClaude = self == .setupClaudeMissing ? .missing
            : .signedIn(email: "dana@example.com", org: "Example Co", warning: nil)
        s.workConnectors = [.slack: .connected, .email: .connected, .calendar: .connected, .confluence: .needsAuth, .salesforce: .missing]
        s.workTeam = .support
        return s
    }

    var setupStep: WorkSetupStep {
        switch self {
        case .setupClaudeMissing, .setupClaudeSignedIn: .claude
        case .setupConnections: .connections
        case .setupPhone: .phone
        case .setupDone: .done
        default: .team
        }
    }

    @MainActor func makeModel() -> BuddyModel {
        let m = BuddyModel()
        m.liveSessions = Fake.live
        m.recentSessions = Fake.recent
        m.nextMeeting = Fake.meeting()
        switch self {
        case .demo, .idle:
            m.liveSessions = Fake.live.map { var s = $0; s.needsAttention = false; s.state = .idle; return s }
        case .idleBadge:
            break
        case .meetingSoon:
            m.mood = .meetingSoon(Fake.meeting())
        case .listeningEmpty:
            m.mood = .listening(partial: "")
        case .listening:
            m.mood = .listening(partial: "Check why the approval email shows the customer card twice")
        case .listeningLong:
            m.mood = .listening(partial: Fake.longTranscript)
        case .pickerLive:
            m.mood = .choosingTarget(CaptureResult(screenshotURL: URL(fileURLWithPath: "/tmp/capture.png"),
                                                   transcript: Fake.longTranscript))
        case .pickerNoLive:
            m.liveSessions = []
            m.mood = .choosingTarget(CaptureResult(screenshotURL: nil,
                                                   transcript: "Summarise the failing n8n executions from this morning"))
        case .finished:
            m.mood = .sessionFinished(Fake.live[1])
        case .needsYou:
            m.mood = .sessionNeedsYou(Fake.live[2])
        case .sent:
            m.mood = .sent("Sent to Build Dumpcito gallery")
        case .error:
            m.mood = .error("Microphone access is off. Turn it on in System Settings > Privacy & Security > Microphone.")
        case .expanded:
            m.expanded = true
        case .expandedNotice:
            m.expanded = true
            m.mood = .sessionNeedsYou(Fake.live[2])
        case .expandedEmpty:
            m.expanded = true
            m.liveSessions = []
            m.recentSessions = []
            m.nextMeeting = nil
        case .workItemHigh:
            Fake.work(m); m.mood = .workItem(Fake.items[0])
        case .workItemNormal:
            Fake.work(m); m.mood = .workItem(Fake.items[1])
        case .workDigest:
            Fake.work(m); m.mood = .workDigest(5)
        case .workBrief:
            Fake.work(m); m.mood = .workBrief(Fake.brief)
        case .workPrep:
            Fake.work(m); m.mood = .workPrep(meetingID: "m1", title: "Design review: Dumpcito")
        case .askThinking:
            Fake.work(m); m.ask = .thinking(progress: "Looking in Salesforce\u{2026}"); m.mood = .askThinking("Looking in Salesforce\u{2026}")
        case .askAnswer:
            Fake.work(m); m.ask = .answer(text: Fake.answer); m.mood = .askAnswer(Fake.answer)
        case .forYouPanel:
            Fake.work(m); m.expanded = true
        case .forYouPanelPrep:
            Fake.work(m); m.expanded = true; m.shownPrepID = "m1"
        case .forYouPanelAsk:
            Fake.work(m); m.expanded = true; m.workBriefOpen = false
            m.ask = .answer(text: Fake.answer); m.mood = .askAnswer(Fake.answer)
        case .forYouEmpty:
            Fake.work(m); m.expanded = true; m.workItems = []; m.workBrief = ""
        case .pickerWork:
            Fake.work(m)
            m.mood = .choosingTarget(CaptureResult(screenshotURL: nil, transcript: "What is the latest on case 00012345?"))
        case .setupPurpose, .setupTeam, .setupClaudeMissing, .setupClaudeSignedIn, .setupConnections, .setupPhone, .setupDone:
            break
        }
        Fake.wireCallbacks(m)
        return m
    }
}

@MainActor
enum Fake {
    static let home = NSHomeDirectory()

    static let live: [AgentSession] = [
        AgentSession(id: "s1", title: "Build Dumpcito gallery", cwd: "\(home)/Projects/buddy",
                      state: .working, needsAttention: false,
                      lastActivity: Date().addingTimeInterval(-20)),
        AgentSession(id: "s2", title: "Quote Genie expansion split", cwd: home,
                      state: .idle, needsAttention: false,
                      lastActivity: Date().addingTimeInterval(-190)),
        AgentSession(id: "s3", title: "Zoom call sync dry run", cwd: "\(home)/Projects/n8n-flows",
                      state: .idle, needsAttention: true,
                      lastActivity: Date().addingTimeInterval(-70)),
        AgentSession(id: "s4", title: "Billing recon cleanup with a deliberately long session title",
                      cwd: "\(home)/Projects/clients/acme/billing-reconciliation/app",
                      state: .working, needsAttention: false,
                      lastActivity: Date().addingTimeInterval(-720)),
    ]

    static let recent: [AgentSession] = [
        AgentSession(id: "r1", title: "RMA portal fixes", cwd: "\(home)/Projects/production-portal",
                      state: .idle, needsAttention: false,
                      lastActivity: Date().addingTimeInterval(-7_200)),
        AgentSession(id: "r2", title: "Sunday calendar quick-add", cwd: "\(home)/Projects/sunday",
                      state: .idle, needsAttention: false,
                      lastActivity: Date().addingTimeInterval(-90_000)),
        AgentSession(id: "r3", title: "Knowledge site", cwd: "\(home)/Projects/knowledge",
                      state: .idle, needsAttention: false,
                      lastActivity: Date().addingTimeInterval(-260_000)),
    ]

    static let items: [WorkItem] = [
        WorkItem(id: "i1", source: "salesforce", title: "Case 00012345: MV Ocean RMA ETA is overdue", detail: "Customer replied 3 hours ago and is waiting on a shipping date.",
                 from: "Dana Levi", url: "https://example.my.salesforce.com/500", urgency: .high, at: Date().addingTimeInterval(-3 * 3600)),
        WorkItem(id: "i2", source: "slack", title: "Noam asks if the renewal quote is final", detail: "Thread in #deal-desk, two replies.",
                 from: "Noam", url: "https://example.slack.com/archives/C1/p1", urgency: .normal, at: Date().addingTimeInterval(-40 * 60)),
        WorkItem(id: "i3", source: "email", title: "Port agent needs the crew list before Friday", detail: "",
                 from: "Marta Silva", url: "https://mail.google.com/mail/u/0/#inbox/abc", urgency: .normal, at: Date().addingTimeInterval(-5 * 3600)),
        WorkItem(id: "i4", source: "confluence", title: "Onboarding checklist was updated", detail: "", from: "Wiki", url: "", urgency: .low, at: Date().addingTimeInterval(-26 * 3600)),
    ]

    static let brief = "09:30 Design review: Dumpcito (prep: 2 open comments)\n11:00 Renewal call with Acme Marine\nOpen: MV Ocean RMA ETA, renewal quote for Noam, crew list for Marta.\nDue today: Q4 account review notes."

    static let answer = "Case 00012345 is open, owner Dana Levi, status Waiting on us. The RMA unit shipped Monday and the carrier shows delivery on Thursday.\nLast customer email: 3 hours ago, asking for the ETA.\nhttps://example.my.salesforce.com/500"

    static let prep = WorkPrep(brief: "Dana Levi: owner of the Acme account, open renewal for 12 vessels.\nOpen issue: RMA for MV Ocean, ETA asked twice.\nTalking points: confirm ETA, renewal timing, crew list.",
                               links: [WorkLink(title: "Acme Marine account", url: "https://example.my.salesforce.com/001"),
                                       WorkLink(title: "RMA process", url: "https://example.atlassian.net/wiki/rma")])

    @MainActor static func work(_ m: BuddyModel) {
        m.workOn = true
        m.workItems = items
        m.workBrief = brief
        m.workPreps = ["m1": prep]
        m.liveSessions = []
        m.recentSessions = []
    }

    static func meeting() -> MeetingEvent {
        MeetingEvent(id: "m1", title: "Design review: Dumpcito",
                     start: Date().addingTimeInterval(4 * 60 + 10),
                     end: Date().addingTimeInterval(34 * 60 + 10),
                     joinURL: URL(string: "https://zoom.us/j/000000000"), location: nil)
    }

    static let longTranscript = """
    Okay so look at this screenshot, the quote approval email renders the customer card twice \
    when there are more than three vessels. Find where that happens in the template, fix it, \
    then run the QuoteApprovalService tests again and tell me what changed.
    """

    /// Gallery-only behaviour so the states are clickable.
    static func wireCallbacks(_ m: BuddyModel) {
        m.onPick = { [weak m] target in
            print("onPick", target)
            let title: String
            switch target {
            case let .session(id): title = (live + recent).first { $0.id == id }?.title ?? id
            case .newSession: title = "a new session"
            case .work: title = "Claude (work)"
            }
            m?.mood = .sent("Sent to \(title)")
        }
        m.onDismiss = { [weak m] in
            print("onDismiss")
            m?.mood = .idle
        }
        m.onJoinMeeting = { [weak m] meeting in
            print("onJoinMeeting", meeting.title)
            m?.mood = .idle
        }
        m.onOpenURL = { print("onOpenURL", $0) }
        m.onPrep = { print("onPrep", $0.title) }
        m.onCopy = { print("onCopy", $0.prefix(20)) }
        m.onDismissAsk = { [weak m] in m?.ask = .idle; m?.mood = .idle }
        m.onOpenSession = { session in
            print("onOpenSession", session.title)
        }
    }

    /// Scripted walk through the main flow, to review transitions and motion.
    static func runDemo(_ m: BuddyModel) async {
        func wait(_ s: Double) async -> Bool {
            try? await Task.sleep(for: .seconds(s))
            return !Task.isCancelled
        }
        while !Task.isCancelled {
            m.expanded = false
            m.mood = .idle
            guard await wait(5) else { return }
            m.mood = .meetingSoon(meeting())
            guard await wait(4) else { return }
            m.mood = .idle
            guard await wait(1.2) else { return }
            m.mood = .listening(partial: "")
            guard await wait(0.8) else { return }
            var spoken = ""
            for word in longTranscript.split(separator: " ").prefix(26) {
                spoken += (spoken.isEmpty ? "" : " ") + word
                m.mood = .listening(partial: spoken)
                guard await wait(0.16) else { return }
            }
            m.mood = .choosingTarget(CaptureResult(screenshotURL: URL(fileURLWithPath: "/tmp/capture.png"),
                                                   transcript: spoken))
            guard await wait(3) else { return }
            m.mood = .sent("Sent to Build Dumpcito gallery")
            guard await wait(2.5) else { return }
            m.mood = .idle
            guard await wait(2) else { return }
            m.mood = .sessionNeedsYou(live[2])
            guard await wait(3.5) else { return }
            m.expanded = true
            guard await wait(3.5) else { return }
            m.mood = .idle
            guard await wait(2) else { return }
            m.expanded = false
            m.mood = .error("Speech recognition is unavailable right now.")
            guard await wait(3) else { return }
            m.mood = .sessionFinished(live[1])
            guard await wait(3) else { return }
        }
    }
}
