import Foundation

/// Value types shared by the work-mode engine (BuddyWork) and the UI. Spec: spec/WORK-SPEC.md.

public enum WorkTeam: String, CaseIterable, Sendable, Codable {
    case support, sales, cs, ops, general
    public var displayName: String {
        switch self {
        case .support: "Support"
        case .sales: "Sales"
        case .cs: "Customer Success"
        case .ops: "Ops"
        case .general: "Other"
        }
    }
}

public enum WorkSource: String, CaseIterable, Sendable, Codable {
    case slack, email, calendar, confluence, salesforce, pipelineBuddy, opsPortal
    public var displayName: String {
        switch self {
        case .slack: "Slack"
        case .email: "Email"
        case .calendar: "Calendar"
        case .confluence: "Confluence"
        case .salesforce: "Salesforce"
        case .pipelineBuddy: "Pipeline Buddy"
        case .opsPortal: "Ops Portal"
        }
    }
}

public enum ConnectorState: String, Sendable, Codable {
    case connected, needsAuth, pending, missing
    public var label: String {
        switch self {
        case .connected: "Connected"
        case .needsAuth: "Needs sign-in"
        case .pending: "Checking"
        case .missing: "Not connected"
        }
    }
}

public enum WorkUrgency: String, Sendable, Codable, Hashable { case high, normal, low }

public struct WorkItem: Identifiable, Hashable, Sendable, Codable {
    public let id: String
    public var source: String
    public var title: String
    public var detail: String
    public var from: String
    public var url: String
    public var urgency: WorkUrgency
    public var at: Date?

    public init(id: String, source: String, title: String, detail: String = "", from: String = "", url: String = "",
                urgency: WorkUrgency, at: Date? = nil) {
        self.id = id; self.source = source; self.title = title; self.detail = detail; self.from = from
        self.url = url; self.urgency = urgency; self.at = at
    }

    /// Only https links ever open.
    public var openURL: URL? { WorkItem.httpsURL(url) }

    public static func httpsURL(_ s: String) -> URL? {
        guard let u = URL(string: s.trimmingCharacters(in: .whitespaces)), u.scheme?.lowercased() == "https", u.host != nil else { return nil }
        return u
    }
}

public struct WorkLink: Hashable, Sendable, Codable {
    public var title: String
    public var url: String
    public init(title: String, url: String) { self.title = title; self.url = url }
    public var openURL: URL? { WorkItem.httpsURL(url) }
}

public struct WorkPrep: Hashable, Sendable, Codable {
    public var brief: String
    public var links: [WorkLink]
    public init(brief: String, links: [WorkLink] = []) { self.brief = brief; self.links = links }
}

/// The Ask Claude card in the panel.
public enum AskState: Equatable, Sendable {
    case idle
    case thinking(progress: String)
    case answer(text: String)
    case failed(String)
}

public enum WorkClaudeStatus: Equatable, Sendable {
    case checking
    case missing
    case signedOut
    case signedIn(email: String, org: String, warning: String?)
}
