import Foundation

public enum GuardMode: String, Sendable { case read, draft }
public enum GuardDecision: String, Sendable { case allow, deny }

/// Spec: WORK-SPEC.md, "Tool guard". Pure; no I/O.
public enum ToolGuard {
    static let write: Set<String> = Set("""
    create update delete remove send post insert upsert edit write modify move copy share trash archive publish transition \
    assign invite cancel approve reject submit mark unmark apply upload respond reply forward merge trigger execute import \
    restore rename grant revoke pay transfer refund untrash
    """.split(separator: " ").map(String.init))

    static let readPrefixes = ["get", "list", "search", "read", "find", "query", "fetch", "describe", "lookup", "download",
                               "soql", "sosl", "suggest", "whoami", "discover", "count", "view"]

    /// The org's custom claude.ai connector "Pipeline Buddy". `propose_update` only queues a change behind a Slack Save/Cancel tap.
    static let pipelineBuddyServer = ["claude", "ai", "pipeline", "buddy"]

    /// The org's custom claude.ai connector "Ops Portal". Its read tools pass the normal rules; `production_overview` is the one
    /// read-only tool whose name the verb list does not cover, so it gets an exact exception on this exact server.
    static let opsPortalServer = ["claude", "ai", "ops", "portal"]

    public static func tokens(_ s: String) -> [String] {
        var out: [String] = []
        var piece: [Character] = []
        func flush() {
            guard !piece.isEmpty else { return }
            var cur = ""
            var prev: Character?
            for c in piece {
                if let p = prev, c.isUppercase, p.isLowercase || p.isNumber { out.append(cur.lowercased()); cur = "" }
                cur.append(c)
                prev = c
            }
            out.append(cur.lowercased())
            piece = []
        }
        for c in s {
            if c.isASCII, c.isLetter || c.isNumber { piece.append(c) } else { flush() }
        }
        flush()
        return out.filter { !$0.isEmpty }
    }

    public static func classify(_ name: String, mode: GuardMode) -> GuardDecision {
        if name == "ToolSearch" || name == "StructuredOutput" { return .allow }
        guard name.hasPrefix("mcp__") else { return .deny }
        let rest = String(name.dropFirst(5))
        guard let r = rest.range(of: "__") else { return .deny }
        let server = String(rest[rest.startIndex..<r.lowerBound])
        let tool = String(rest[r.upperBound...])
        if server.isEmpty || tool.isEmpty { return .deny }
        var t = tokens(tool)
        let s = Set(tokens(server))
        if t.isEmpty { return .deny }
        if tokens(server) == pipelineBuddyServer {
            if t == ["find", "my", "opportunities"] { return .allow }
            if t == ["propose", "update"] { return mode == .draft ? .allow : .deny }
        }
        if tokens(server) == opsPortalServer, t == ["production", "overview"] { return .allow }
        if t.count > 1, s.contains(t[0]) { t.removeFirst() }
        if mode == .draft, t.contains("draft") || t.contains("drafts") {
            if !Set(t).isDisjoint(with: ["delete", "remove", "trash", "discard"]) { return .deny }
            if t.contains("send") {
                return t.count >= 2 && t[t.count - 2] == "message" && t[t.count - 1] == "draft" ? .allow : .deny
            }
            return .allow
        }
        if t == ["execute", "read"] { return .allow }
        if t.contains(where: { write.contains($0) }) { return .deny }
        if readPrefixes.contains(where: { t[0].hasPrefix($0) }) { return .allow }
        return .deny
    }

    /// The single output line for `--tool-guard <mode>`. Unreadable input denies.
    public static func hookOutput(mode: GuardMode, stdin: Data) -> String {
        var decision = GuardDecision.deny
        if let obj = try? JSONSerialization.jsonObject(with: stdin) as? [String: Any], let name = obj["tool_name"] as? String {
            decision = classify(name, mode: mode)
        }
        let reason = decision == .allow ? "Dumpcito work mode: read-only"
            : "Dumpcito work mode is read-only. Drafts are allowed only when the user asks."
        return #"{"hookSpecificOutput":{"hookEventName":"PreToolUse","permissionDecision":"\#(decision.rawValue)","permissionDecisionReason":"\#(reason)"}}"#
    }

    /// Entry point for main.swift: read stdin, print one line.
    public static func runFromStdin(modeArgument: String?) {
        let mode = modeArgument.flatMap(GuardMode.init(rawValue:))
        let data = FileHandle.standardInput.readDataToEndOfFile()
        let line = mode.map { hookOutput(mode: $0, stdin: data) } ?? hookOutput(mode: .read, stdin: Data())
        print(line)
    }
}
