import BuddyCore
import Foundation

/// `Dumpcito --work-run <check|scan|ask> [--team <id>] [--question <text>]`: one real headless run, then exit.
public enum WorkCLI {
    public static func run(arguments args: [String]) -> Int32 {
        func value(_ f: String) -> String? { args.firstIndex(of: f).flatMap { $0 + 1 < args.count ? args[$0 + 1] : nil } }
        guard let kind = value("--work-run") else { print("usage: --work-run <check|scan|ask>"); return 2 }
        let store = WorkStore()
        do { try WorkEngine.prepare(store: store, executable: Bundle.main.executablePath ?? CommandLine.arguments[0]) }
        catch { print("setup failed: \(error.localizedDescription)"); return 1 }
        if let team = value("--team") { var s = store.loadSettings(); s.team = team; store.saveSettings(s) }
        guard let claude = ClaudeLocator.locate() else { print("claude not found"); return 1 }
        let engine = WorkEngine(store: store, claude: claude)
        let sem = DispatchSemaphore(value: 0)
        nonisolated(unsafe) var code: Int32 = 0
        Task {
            let t0 = Date()
            switch kind {
            case "check":
                let r = await engine.check()
                for s in WorkSource.allCases { print("\(s.displayName): \(r.states[s]?.label ?? "?")") }
                print("ok=\(r.ok) error=\(r.error ?? "-") duration=\(Int(Date().timeIntervalSince(t0) * 1000))ms guardDenied=\(r.run.guardDenied) permissionDenials=\(r.run.permissionDenials)")
                code = r.ok ? 0 : 1
            case "scan":
                let r = await engine.scan(manual: true)
                if r.ok, let d = r.run.structured { print(String(decoding: d, as: UTF8.self)) }
                print("ok=\(r.ok) error=\(r.error ?? "-") items=\(r.items.count) meetings=\(r.meetings.count) unavailable=\(r.unavailable) duration=\(Int(Date().timeIntervalSince(t0) * 1000))ms guardDenied=\(r.run.guardDenied) permissionDenials=\(r.run.permissionDenials) digest=\(r.digest.map(String.init) ?? "-") alerts=\(r.alerts.count)")
                code = r.ok ? 0 : 1
            case "ask":
                let r = await engine.ask(value("--question") ?? "What is on my calendar today?")
                print(r.ok ? r.text : "error: \(r.error ?? "?")")
                print("ok=\(r.ok) duration=\(Int(Date().timeIntervalSince(t0) * 1000))ms guardDenied=\(r.run.guardDenied) permissionDenials=\(r.run.permissionDenials)")
                code = r.ok ? 0 : 1
            default: print("unknown kind \(kind)"); code = 2
            }
            sem.signal()
        }
        sem.wait()
        return code
    }
}
