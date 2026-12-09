import Foundation

public struct WorkTeamProfile: Sendable, Equatable {
    public let id: String
    public let name: String
    public let scan: String
    public let prep: String
    public let phone: String
    public let ask: String
    public let recap: String
    public let examples: [String]
}

public enum WorkProfilesError: Error, LocalizedError {
    case notFound, invalid(String)
    public var errorDescription: String? {
        switch self {
        case .notFound: "Work mode files (profiles.json and schemas) were not found. Reinstall Dumpcito or run it from the repo."
        case let .invalid(m): "Work profiles are invalid: \(m)"
        }
    }
}

/// Spec: "Prompts". Prompt templates and the four teams.
public struct WorkProfiles: Sendable {
    public let templates: [String: String]
    public let teams: [WorkTeamProfile]

    public init(templates: [String: String], teams: [WorkTeamProfile]) {
        self.templates = templates; self.teams = teams
    }

    public static func parse(_ data: Data) throws -> WorkProfiles {
        guard let o = try JSONSerialization.jsonObject(with: data) as? [String: Any] else { throw WorkProfilesError.invalid("not an object") }
        guard (o["version"] as? Int) == 1 else { throw WorkProfilesError.invalid("version must be 1") }
        guard let t = o["templates"] as? [String: String] else { throw WorkProfilesError.invalid("templates") }
        guard let teams = o["teams"] as? [[String: Any]] else { throw WorkProfilesError.invalid("teams") }
        let parsed = teams.compactMap { d -> WorkTeamProfile? in
            guard let id = d["id"] as? String, let name = d["name"] as? String else { return nil }
            return WorkTeamProfile(id: id, name: name, scan: d["scan"] as? String ?? "", prep: d["prep"] as? String ?? "",
                                   phone: d["phone"] as? String ?? "", ask: d["ask"] as? String ?? "", recap: d["recap"] as? String ?? "", examples: d["examples"] as? [String] ?? [])
        }
        guard !parsed.isEmpty else { throw WorkProfilesError.invalid("no teams") }
        return WorkProfiles(templates: t, teams: parsed)
    }

    public func team(_ id: String) -> WorkTeamProfile {
        teams.first { $0.id == id } ?? teams.first { $0.id == "general" } ?? teams[0]
    }

    /// `render(templateName, team, vars)`.
    public func render(_ templateName: String, team id: String, vars: [String: String]) -> String {
        guard var text = templates[templateName] else { return "" }
        let team = team(id)
        text = text.replacingOccurrences(of: "{{teamScan}}", with: team.scan)
            .replacingOccurrences(of: "{{teamPrep}}", with: team.prep)
            .replacingOccurrences(of: "{{teamPhone}}", with: team.phone)
            .replacingOccurrences(of: "{{teamAsk}}", with: team.ask)
            .replacingOccurrences(of: "{{teamRecap}}", with: team.recap)
        var values = vars
        if values["teamName"] == nil { values["teamName"] = team.name }
        // One left-to-right pass; replacement values are never rescanned.
        let chars = Array(text.unicodeScalars)
        var out = String.UnicodeScalarView()
        var i = 0
        while i < chars.count {
            if chars[i] == "{", i + 1 < chars.count, chars[i + 1] == "{" {
                var j = i + 2
                var name = String.UnicodeScalarView()
                while j < chars.count, chars[j].isASCII, (chars[j].properties.isAlphabetic) { name.append(chars[j]); j += 1 }
                if !name.isEmpty, j + 1 < chars.count, chars[j] == "}", chars[j + 1] == "}" {
                    out.append(contentsOf: (values[String(name)] ?? "").unicodeScalars)
                    i = j + 2
                    continue
                }
            }
            out.append(chars[i])
            i += 1
        }
        return String(out)
    }
}

/// Finds profiles.json and the schemas: user override, then the app bundle, then spec/work next to a dev build.
public enum WorkResources {
    public static func specDirectory() -> URL? {
        let fm = FileManager.default
        if let r = Bundle.main.resourceURL?.appendingPathComponent("work"),
           fm.fileExists(atPath: r.appendingPathComponent("profiles.json").path) { return r }
        // Dev runs: walk up from the executable (and the current directory) looking for spec/work.
        var starts: [URL] = []
        if let exe = Bundle.main.executableURL { starts.append(exe.deletingLastPathComponent()) }
        starts.append(URL(fileURLWithPath: fm.currentDirectoryPath))
        for start in starts {
            var dir = start
            for _ in 0..<12 {
                let cand = dir.appendingPathComponent("spec/work")
                if fm.fileExists(atPath: cand.appendingPathComponent("profiles.json").path) { return cand }
                let parent = dir.deletingLastPathComponent()
                if parent == dir { break }
                dir = parent
            }
        }
        return nil
    }

    public static func loadProfiles(paths: WorkPaths) throws -> WorkProfiles {
        if let d = try? Data(contentsOf: paths.profilesOverride), let p = try? WorkProfiles.parse(d) { return p }
        guard let dir = specDirectory() else { throw WorkProfilesError.notFound }
        return try WorkProfiles.parse(try Data(contentsOf: dir.appendingPathComponent("profiles.json")))
    }

    /// Compact one-line JSON for `--json-schema`.
    public static func schema(named name: String) throws -> String {
        guard let dir = specDirectory() else { throw WorkProfilesError.notFound }
        let d = try Data(contentsOf: dir.appendingPathComponent(name))
        let obj = try JSONSerialization.jsonObject(with: d)
        let out = try JSONSerialization.data(withJSONObject: obj, options: [.sortedKeys])
        return String(decoding: out, as: UTF8.self)
    }
}
