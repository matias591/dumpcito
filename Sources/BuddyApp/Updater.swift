import AppKit
import BuddyCore
import CryptoKit
import Foundation

/// Self-updater. Looks at this repo's latest GitHub release, downloads Dumpcito.zip, checks it against the release's
/// SHA-256 file and against the app's own bundle id and version, and stages it. Installing swaps the app in place and relaunches.
/// Nothing is sent but the GitHub request itself; there is no telemetry and no account.
@MainActor
final class Updater {
    enum Outcome { case upToDate, ready(String), failed(String), skipped(String) }

    private(set) var readyVersion: String?
    private var stagedApp: URL?
    private var busy = false

    static var currentVersion: String { Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0" }
    private static let bundleID = "com.matias.dumpcito"
    private static let session: URLSession = {
        let c = URLSessionConfiguration.ephemeral
        c.timeoutIntervalForRequest = 30; c.timeoutIntervalForResource = 300
        return URLSession(configuration: c)
    }()

    private var stageRoot: URL {
        FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Dumpcito/update", isDirectory: true)
    }

    /// `swift run` and the gallery are not an installed app: never touch those.
    private var isInstalledApp: Bool { Bundle.main.bundleIdentifier == Self.bundleID && Bundle.main.bundlePath.hasSuffix(".app") }

    func check() async -> Outcome {
        guard isInstalledApp else { return .skipped("Not running as an installed app") }
        if let v = readyVersion { return .ready(v) }
        guard !busy else { return .skipped("Already checking") }
        busy = true; defer { busy = false }
        do {
            var req = URLRequest(url: UpdateFeed.latestURL)
            req.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
            req.setValue("Dumpcito/\(Self.currentVersion)", forHTTPHeaderField: "User-Agent")
            let (data, resp) = try await Self.session.data(for: req)
            guard (resp as? HTTPURLResponse)?.statusCode == 200 else { return .failed("The release feed did not answer") }
            guard let info = UpdateFeed.parseRelease(data) else { return .upToDate }
            guard UpdateFeed.isNewer(info.version.description, than: Self.currentVersion) else { return .upToDate }
            guard let zipURL = info.assets["Dumpcito.zip"], let shaURL = info.assets["Dumpcito.zip.sha256"] else {
                return .failed("Release \(info.tag) has no Mac download")
            }
            let staged = try await stage(info: info, zip: zipURL, sha: shaURL)
            stagedApp = staged; readyVersion = info.version.description
            return .ready(info.version.description)
        } catch {
            return .failed(error.localizedDescription)
        }
    }

    private func stage(info: ReleaseInfo, zip: URL, sha: URL) async throws -> URL {
        let fm = FileManager.default
        let dir = stageRoot.appendingPathComponent(info.version.description, isDirectory: true)
        try? fm.removeItem(at: stageRoot)
        try fm.createDirectory(at: dir, withIntermediateDirectories: true)

        let (shaData, _) = try await Self.session.data(from: sha)
        guard let expected = UpdateFeed.parseSHA256(String(decoding: shaData, as: UTF8.self)) else { throw UpdateError("Bad checksum file") }
        let (tmp, resp) = try await Self.session.download(from: zip)
        guard (resp as? HTTPURLResponse)?.statusCode == 200 else { throw UpdateError("Download failed") }
        let zipFile = dir.appendingPathComponent("Dumpcito.zip")
        try fm.moveItem(at: tmp, to: zipFile)
        guard try Self.sha256(of: zipFile) == expected else { throw UpdateError("Download did not match its checksum") }

        let out = dir.appendingPathComponent("x", isDirectory: true)
        try fm.createDirectory(at: out, withIntermediateDirectories: true)
        try Self.run("/usr/bin/ditto", ["-x", "-k", zipFile.path, out.path])
        let app = out.appendingPathComponent("Dumpcito.app")
        guard let b = Bundle(url: app), b.bundleIdentifier == Self.bundleID,
              let v = b.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String, v == info.version.description
        else { throw UpdateError("The download is not Dumpcito \(info.version)") }
        try Self.run("/usr/bin/codesign", ["--verify", "--deep", "--strict", app.path])
        return app
    }

    /// Swaps the installed app for the staged one after this process exits, then relaunches it. Returns an error message, or nil when the swap was started.
    func install() -> String? {
        guard let staged = stagedApp, readyVersion != nil else { return "No update is ready" }
        let dest = Bundle.main.bundleURL
        let path = dest.path
        if path.contains("/AppTranslocation/") || path.hasPrefix("/Volumes/") { return "Move Dumpcito to your Applications folder first, then update" }
        guard FileManager.default.isWritableFile(atPath: dest.deletingLastPathComponent().path) else { return "Dumpcito's folder is not writable. Replace the app by hand from the release page" }
        let script = """
        while kill -0 "$1" 2>/dev/null; do sleep 0.2; done
        rm -rf "$3.old"
        if mv "$3" "$3.old"; then
          if /usr/bin/ditto "$2" "$3"; then
            /usr/bin/xattr -dr com.apple.quarantine "$3" 2>/dev/null
            rm -rf "$3.old"
          else
            rm -rf "$3"; mv "$3.old" "$3"
          fi
        fi
        /usr/bin/open "$3"
        """
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/bin/sh")
        p.arguments = ["-c", script, "dumpcito-update", String(ProcessInfo.processInfo.processIdentifier), staged.path, path]
        p.standardOutput = FileHandle.nullDevice; p.standardError = FileHandle.nullDevice
        do { try p.run() } catch { return "Could not start the update: \(error.localizedDescription)" }
        NSApp.terminate(nil)
        return nil
    }

    private struct UpdateError: LocalizedError {
        let errorDescription: String?
        init(_ m: String) { errorDescription = m }
    }

    private static func sha256(of url: URL) throws -> String {
        let h = try FileHandle(forReadingFrom: url); defer { try? h.close() }
        var hasher = SHA256()
        while let chunk = try h.read(upToCount: 1 << 20), !chunk.isEmpty { hasher.update(data: chunk) }
        return hasher.finalize().map { String(format: "%02x", $0) }.joined()
    }

    private static func run(_ exe: String, _ args: [String]) throws {
        let p = Process(); p.executableURL = URL(fileURLWithPath: exe); p.arguments = args
        p.standardOutput = FileHandle.nullDevice; p.standardError = FileHandle.nullDevice
        try p.run(); p.waitUntilExit()
        guard p.terminationStatus == 0 else { throw UpdateError("\((exe as NSString).lastPathComponent) failed") }
    }
}
