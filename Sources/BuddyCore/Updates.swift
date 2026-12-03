import Foundation

/// Version compare and release-feed parsing for the self-updater. Pure, so it is unit-tested against spec/update-cases.json
/// (the Windows and Linux apps run the same cases through their C# twin).

public struct AppVersion: Comparable, Sendable, CustomStringConvertible {
    public let parts: [Int]

    /// "v1.2.3", "1.2", "1.2.3-beta.1" parse; anything else is nil.
    public init?(_ text: String) {
        var s = text.trimmingCharacters(in: .whitespaces)
        if s.hasPrefix("v") || s.hasPrefix("V") { s.removeFirst() }
        if let cut = s.firstIndex(where: { $0 == "-" || $0 == "+" }) { s = String(s[..<cut]) }
        let nums = s.split(separator: ".", omittingEmptySubsequences: false).map { Int($0) }
        guard !nums.isEmpty, !nums.contains(where: { $0 == nil || $0! < 0 }) else { return nil }
        parts = nums.map { $0! }
    }

    public var description: String { parts.map(String.init).joined(separator: ".") }

    public static func < (l: AppVersion, r: AppVersion) -> Bool {
        for i in 0..<max(l.parts.count, r.parts.count) {
            let a = i < l.parts.count ? l.parts[i] : 0, b = i < r.parts.count ? r.parts[i] : 0
            if a != b { return a < b }
        }
        return false
    }

    public static func == (l: AppVersion, r: AppVersion) -> Bool { !(l < r) && !(r < l) }
}

public struct ReleaseInfo: Sendable {
    public let version: AppVersion
    public let tag: String
    public let notes: String
    /// Asset name -> download URL. Only URLs under this repo's release downloads are kept.
    public let assets: [String: URL]
}

public enum UpdateFeed {
    public static let repo = "matias591/dumpcito"
    public static let latestURL = URL(string: "https://api.github.com/repos/\(repo)/releases/latest")!
    static let downloadPrefix = "https://github.com/\(repo)/releases/download/"

    /// True when `remote` parses and is strictly newer than `local`. An unparseable `local` (a dev build) counts as 0.
    public static func isNewer(_ remote: String, than local: String) -> Bool {
        guard let r = AppVersion(remote) else { return false }
        return r > (AppVersion(local) ?? AppVersion("0")!)
    }

    /// Parses GitHub's "latest release" JSON. Drafts, prereleases, bad tags and foreign asset URLs yield nil or are dropped.
    public static func parseRelease(_ data: Data) -> ReleaseInfo? {
        guard let o = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              (o["draft"] as? Bool) != true, (o["prerelease"] as? Bool) != true,
              let tag = o["tag_name"] as? String, let version = AppVersion(tag) else { return nil }
        var assets: [String: URL] = [:]
        for a in (o["assets"] as? [[String: Any]]) ?? [] {
            guard let name = a["name"] as? String, let s = a["browser_download_url"] as? String,
                  s.hasPrefix(downloadPrefix), let url = URL(string: s) else { continue }
            assets[name] = url
        }
        return ReleaseInfo(version: version, tag: tag, notes: (o["body"] as? String) ?? "", assets: assets)
    }

    /// The first 64-hex-digit token in a `shasum` line, lowercased.
    public static func parseSHA256(_ text: String) -> String? {
        for tok in text.split(whereSeparator: { $0.isWhitespace }) {
            let t = tok.lowercased()
            if t.count == 64, t.allSatisfy({ $0.isHexDigit }) { return t }
        }
        return nil
    }
}
