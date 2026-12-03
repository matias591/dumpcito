import BuddyCore
import Foundation

public struct ClaudeAuth: Equatable, Sendable {
    public var loggedIn: Bool
    public var method: String
    public var email: String
    public var orgName: String
    public var subscriptionType: String
    /// Signed in with the claude.ai login (the only kind that carries connectors).
    public var usable: Bool { loggedIn && method == "claude.ai" }
    /// Warn, do not block, when the plan is not team or enterprise.
    public var warning: String? {
        guard usable else { return nil }
        return ["team", "enterprise"].contains(subscriptionType.lowercased()) ? nil : "This is not a Team or Enterprise account. Use your company account."
    }

    public static func parse(_ data: Data, exitCode: Int32) -> ClaudeAuth? {
        guard exitCode == 0, let o = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return nil }
        return ClaudeAuth(loggedIn: o["loggedIn"] as? Bool ?? false, method: o["authMethod"] as? String ?? "",
                          email: o["email"] as? String ?? "", orgName: o["orgName"] as? String ?? "",
                          subscriptionType: o["subscriptionType"] as? String ?? "")
    }
}

public enum ClaudeLocator {
    public static func candidates(home: String = NSHomeDirectory()) -> [String] {
        ["\(home)/.local/bin/claude", "/opt/homebrew/bin/claude", "/usr/local/bin/claude", "\(home)/.claude/local/claude"]
    }

    public static func locate() -> URL? {
        let fm = FileManager.default
        for c in candidates() where fm.isExecutableFile(atPath: c) { return URL(fileURLWithPath: c) }
        let out = Shell.capture("/bin/zsh", ["-lc", "command -v claude"], timeout: 8).stdout
            .split(separator: "\n").last.map { String($0).trimmingCharacters(in: .whitespaces) } ?? ""
        if out.hasPrefix("/"), fm.isExecutableFile(atPath: out) { return URL(fileURLWithPath: out) }
        return nil
    }

    public static func authStatus(claude: URL) -> ClaudeAuth? {
        let r = Shell.capture(claude.path, ["auth", "status", "--json"], timeout: 15, env: ClaudeRunner.scrubbedEnvironment())
        return ClaudeAuth.parse(Data(r.stdout.utf8), exitCode: r.status)
    }

    /// Install and sign-in run in a visible Terminal via a .command file.
    @discardableResult
    public static func openCommandFile(named name: String, command: String, store: WorkStore) -> Bool {
        let url = store.paths.run.appendingPathComponent(name)
        do {
            try store.writePrivate(Data("#!/bin/zsh\n\(command)\n".utf8), to: url)
            try FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: url.path)
        } catch { return false }
        return Shell.capture("/usr/bin/open", [url.path], timeout: 10).status == 0
    }

    public static let installCommand = "curl -fsSL https://claude.ai/install.sh | bash"
    public static func signInCommand(claude: URL) -> String { "\"\(claude.path)\" auth login --claudeai" }
}

enum Shell {
    struct Output { var status: Int32; var stdout: String }

    static func capture(_ exe: String, _ args: [String], timeout: TimeInterval, env: [String: String]? = nil, cwd: URL? = nil) -> Output {
        let p = Process(), out = Pipe()
        if let cwd { p.currentDirectoryURL = cwd }
        p.executableURL = URL(fileURLWithPath: exe)
        p.arguments = args
        if let env { p.environment = env }
        p.standardOutput = out
        p.standardError = FileHandle.nullDevice
        p.standardInput = FileHandle.nullDevice
        guard (try? p.run()) != nil else { return Output(status: -1, stdout: "") }
        let killer = DispatchWorkItem { if p.isRunning { p.terminate() } }
        DispatchQueue.global().asyncAfter(deadline: .now() + timeout, execute: killer)
        let data = out.fileHandleForReading.readDataToEndOfFile()
        p.waitUntilExit()
        killer.cancel()
        return Output(status: p.terminationStatus, stdout: String(decoding: data, as: UTF8.self))
    }
}

// MARK: - Stream parsing

public struct RunResult: Sendable {
    public var ok = false
    public var error: String?
    public var subtype = ""
    public var sessionId = ""
    public var text = ""
    public var structured: Data?
    public var permissionDenials = 0
    /// tool_use names the guard would deny, counted locally from the stream.
    public var guardDenied = 0
    public var durationMs = 0
    public var servers: [(name: String, status: String)] = []
    public var toolNames: [String] = []
    public var timedOut = false
}

/// Parses `--output-format stream-json` lines. Pure, so it is unit-testable.
public struct StreamParser {
    public private(set) var result = RunResult()
    private var sawResult = false
    private var isError = false
    private let mode: GuardMode
    public var onTool: ((String) -> Void)?

    public init(mode: GuardMode = .read) { self.mode = mode }

    public mutating func feed(line: String) {
        guard let d = line.data(using: .utf8), let o = (try? JSONSerialization.jsonObject(with: d)) as? [String: Any],
              let type = o["type"] as? String else { return }
        switch type {
        case "system":
            if o["subtype"] as? String == "init", let arr = o["mcp_servers"] as? [[String: Any]] {
                result.servers = arr.compactMap { s in
                    guard let n = s["name"] as? String else { return nil }
                    return (n, s["status"] as? String ?? "")
                }
            }
        case "assistant":
            let content = ((o["message"] as? [String: Any])?["content"] as? [[String: Any]]) ?? []
            for c in content where c["type"] as? String == "tool_use" {
                guard let name = c["name"] as? String else { continue }
                result.toolNames.append(name)
                if ToolGuard.classify(name, mode: mode) == .deny { result.guardDenied += 1 }
                onTool?(name)
            }
        case "result":
            sawResult = true
            isError = o["is_error"] as? Bool ?? false
            result.subtype = o["subtype"] as? String ?? ""
            result.sessionId = o["session_id"] as? String ?? ""
            result.text = o["result"] as? String ?? ""
            result.durationMs = (o["duration_ms"] as? Int) ?? Int(o["duration_ms"] as? Double ?? 0)
            result.permissionDenials = (o["permission_denials"] as? [Any])?.count ?? 0
            if let so = o["structured_output"], !(so is NSNull), JSONSerialization.isValidJSONObject(so) {
                result.structured = try? JSONSerialization.data(withJSONObject: so)
            }
        default: break
        }
    }

    /// Final outcome. `exitCode` 0 plus a non-error result is success; with `schemaRequired`, structured output
    /// must be present or parseable from the result text.
    public mutating func finish(exitCode: Int32, schemaRequired: Bool) -> RunResult {
        var r = result
        if !sawResult { r.error = "Claude returned no result (exit \(exitCode))" }
        else if isError { r.error = r.text.isEmpty ? "Claude reported an error (\(r.subtype))" : r.text }
        else if exitCode != 0 { r.error = "Claude exited with code \(exitCode)" }
        else if schemaRequired, r.structured == nil {
            if let d = Self.jsonObject(in: r.text) { r.structured = d } else { r.error = "No structured output in the result" }
        }
        r.ok = r.error == nil
        return r
    }

    static func jsonObject(in text: String) -> Data? {
        var t = text.trimmingCharacters(in: .whitespacesAndNewlines)
        if t.hasPrefix("```") {
            t = t.drop(while: { $0 != "\n" }).dropFirst().description
            if let r = t.range(of: "```", options: .backwards) { t = String(t[t.startIndex..<r.lowerBound]) }
        }
        guard let d = t.data(using: .utf8), (try? JSONSerialization.jsonObject(with: d)) is [String: Any] else { return nil }
        return d
    }
}

// MARK: - Runner

public struct ClaudeRequest: Sendable {
    public var model: String
    public var prompt: String
    public var guardFile: URL
    public var guardMode: GuardMode
    public var schema: String?
    public var resume: String?
    public var timeout: TimeInterval
    public init(model: String, prompt: String, guardFile: URL, guardMode: GuardMode, schema: String? = nil, resume: String? = nil, timeout: TimeInterval) {
        self.model = model; self.prompt = prompt; self.guardFile = guardFile; self.guardMode = guardMode
        self.schema = schema; self.resume = resume; self.timeout = timeout
    }
}

public enum ClaudeRunner {
    static let scrubbed = ["ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "CLAUDE_CODE_OAUTH_TOKEN", "CLAUDE_CODE_USE_BEDROCK",
                           "CLAUDE_CODE_USE_VERTEX", "CLAUDE_CODE_USE_FOUNDRY"]

    public static func scrubbedEnvironment(_ base: [String: String] = ProcessInfo.processInfo.environment) -> [String: String] {
        var e = base
        for k in scrubbed { e[k] = nil }
        return e
    }

    public static func arguments(_ r: ClaudeRequest) -> [String] {
        var a = ["-p", "--model", r.model, "--setting-sources", "project", "--settings", r.guardFile.path,
                 "--permission-prompts", "none", "--output-format", "stream-json", "--verbose"]
        if let s = r.schema { a += ["--json-schema", s] }
        if let id = r.resume, !id.isEmpty { a += ["--resume", id] }
        return a
    }

    /// Kills a process and all its descendants.
    static func killTree(_ pid: Int32) {
        func children(_ p: Int32) -> [Int32] {
            Shell.capture("/usr/bin/pgrep", ["-P", "\(p)"], timeout: 3).stdout.split(separator: "\n").compactMap { Int32($0) }
        }
        var all: [Int32] = [], queue = [pid]
        while let p = queue.popLast() { all.append(p); queue += children(p) }
        for p in all.reversed() { kill(p, SIGKILL) }
    }

    public static func run(_ req: ClaudeRequest, claude: URL, cwd: URL, onTool: (@Sendable (String) -> Void)? = nil) async -> RunResult {
        await withCheckedContinuation { (cont: CheckedContinuation<RunResult, Never>) in
            DispatchQueue.global(qos: .utility).async {
                cont.resume(returning: runBlocking(req, claude: claude, cwd: cwd, onTool: onTool))
            }
        }
    }

    static func runBlocking(_ req: ClaudeRequest, claude: URL, cwd: URL, onTool: (@Sendable (String) -> Void)?) -> RunResult {
        let p = Process()
        let inPipe = Pipe(), outPipe = Pipe(), errPipe = Pipe()
        p.executableURL = claude
        p.arguments = arguments(req)
        p.currentDirectoryURL = cwd
        p.environment = scrubbedEnvironment()
        p.standardInput = inPipe; p.standardOutput = outPipe; p.standardError = errPipe
        var parser = StreamParser(mode: req.guardMode)
        parser.onTool = onTool
        do { try p.run() } catch {
            var r = RunResult(); r.error = "Could not start Claude: \(error.localizedDescription)"; return r
        }
        let pid = p.processIdentifier
        let timedOut = TimedFlag()
        let killer = DispatchWorkItem { timedOut.set(); killTree(pid) }
        DispatchQueue.global().asyncAfter(deadline: .now() + req.timeout, execute: killer)
        // Drain stderr so the child never blocks on a full pipe.
        DispatchQueue.global().async { _ = errPipe.fileHandleForReading.readDataToEndOfFile() }
        // Prompt on stdin (never argv), then close.
        DispatchQueue.global().async {
            try? inPipe.fileHandleForWriting.write(contentsOf: Data(req.prompt.utf8))
            try? inPipe.fileHandleForWriting.close()
        }
        var buffer = Data()
        let reader = outPipe.fileHandleForReading
        while true {
            let chunk = reader.availableData
            if chunk.isEmpty { break }
            buffer.append(chunk)
            while let nl = buffer.firstIndex(of: 0x0A) {
                let line = buffer[buffer.startIndex..<nl]
                buffer.removeSubrange(buffer.startIndex...nl)
                parser.feed(line: String(decoding: line, as: UTF8.self))
            }
        }
        if !buffer.isEmpty { parser.feed(line: String(decoding: buffer, as: UTF8.self)) }
        p.waitUntilExit()
        killer.cancel()
        var r = parser.finish(exitCode: p.terminationStatus, schemaRequired: req.schema != nil)
        if timedOut.value { r.ok = false; r.timedOut = true; r.error = "Claude did not finish in \(Int(req.timeout)) s" }
        return r
    }
}

final class TimedFlag: @unchecked Sendable {
    private let l = NSLock(); private var v = false
    func set() { l.lock(); v = true; l.unlock() }
    var value: Bool { l.lock(); defer { l.unlock() }; return v }
}
