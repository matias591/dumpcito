import Foundation
import Observation

/// What the buddy is currently doing. One value drives the whole UI.
public enum BuddyMood: Equatable, Sendable {
    case idle
    case meetingSoon(MeetingEvent)
    case listening(partial: String)
    /// Capture done; user is choosing where to send it.
    case choosingTarget(CaptureResult)
    case sessionFinished(AgentSession)
    case sessionNeedsYou(AgentSession)
    case sent(String)
    case error(String)
    // Work mode.
    /// One item that needs the user (high = amber needs-you look, normal = neutral).
    case workItem(WorkItem)
    /// "N things for you".
    case workDigest(Int)
    /// A new morning brief is ready.
    case workBrief(String)
    /// The Friday recap ("what I handled this week") is ready.
    case workRecap(String)
    /// Meeting prep is ready (meeting id and title).
    case workPrep(meetingID: String, title: String)
    case askThinking(String)
    case askAnswer(String)

    public static func == (l: BuddyMood, r: BuddyMood) -> Bool {
        switch (l, r) {
        case (.idle, .idle): return true
        case let (.meetingSoon(a), .meetingSoon(b)): return a == b
        case let (.listening(a), .listening(b)): return a == b
        case let (.sessionFinished(a), .sessionFinished(b)): return a == b
        case let (.sessionNeedsYou(a), .sessionNeedsYou(b)): return a == b
        case let (.sent(a), .sent(b)): return a == b
        case let (.error(a), .error(b)): return a == b
        case let (.workItem(a), .workItem(b)): return a == b
        case let (.workDigest(a), .workDigest(b)): return a == b
        case let (.workBrief(a), .workBrief(b)): return a == b
        case let (.workRecap(a), .workRecap(b)): return a == b
        case let (.workPrep(a, _), .workPrep(b, _)): return a == b
        case let (.askThinking(a), .askThinking(b)): return a == b
        case let (.askAnswer(a), .askAnswer(b)): return a == b
        case (.choosingTarget, .choosingTarget): return true
        default: return false
        }
    }
}

/// Single observable the UI reads. The app wires providers into it; UI never talks to providers directly.
@MainActor @Observable
public final class BuddyModel {
    public var mood: BuddyMood = .idle
    /// Selected look. The app persists it; the UI redraws when it changes.
    public var skin: BuddySkin = BuddySkin.defaultSkin
    /// 1...5, from the progress game. Grows the character slightly; 1 when levels are off.
    public var stage = 1
    /// Chat/pick panel expanded by click. Collapsed = only the character.
    public var expanded = false
    public var liveSessions: [AgentSession] = []
    public var recentSessions: [AgentSession] = []
    public var nextMeeting: MeetingEvent?
    /// Every meeting still to come or running today (Work mode), for the Today card.
    public var workMeetings: [MeetingEvent] = []
    /// Which screen quadrant the host window sits in, so surfaces open toward the screen centre.
    public var anchoredTop = false
    public var anchoredLeading = false

    // MARK: Work mode state (the UI only reads this; the app writes it)
    public var workOn = false
    public var workItems: [WorkItem] = []
    /// Today's morning brief, empty when none.
    public var workBrief = ""
    /// The Friday recap text while it is still current (see WORK-SPEC "Friday recap"), empty when none.
    public var workRecap = ""
    /// The recap is expanded in the panel's brief area.
    public var workRecapOpen = false
    /// Prep briefs by meeting id.
    public var workPreps: [String: WorkPrep] = [:]
    /// Meeting ids whose prep is being written right now.
    public var workPrepRunning: Set<String> = []
    /// The prep currently open in the panel.
    public var shownPrepID: String?
    public var ask: AskState = .idle
    public var connectors: [WorkSource: ConnectorState] = [:]
    /// A scan is running (shown as a quiet "Checking" label).
    public var workBriefOpen = false
    public var workScanning = false
    public var workError: String?

    // Callbacks the UI invokes; the app sets them.
    public var onOpenURL: (URL) -> Void = { _ in }
    public var onPrep: (MeetingEvent) -> Void = { _ in }
    public var onAsk: (String) -> Void = { _ in }
    public var onFollowUp: (String) -> Void = { _ in }
    public var onCopy: (String) -> Void = { _ in }
    public var onDismissAsk: () -> Void = {}
    public var onPick: (DispatchTarget) -> Void = { _ in }
    public var onJoinMeeting: (MeetingEvent) -> Void = { _ in }
    public var onDismiss: () -> Void = {}
    public var onOpenSession: (AgentSession) -> Void = { _ in }

    public init() {}
}
