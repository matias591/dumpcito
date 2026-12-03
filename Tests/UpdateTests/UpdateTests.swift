import BuddyCore
import XCTest

private func spec() throws -> [String: Any] {
    let url = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        .appendingPathComponent("spec/update-cases.json")
    return try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as! [String: Any]
}

final class UpdateTests: XCTestCase {
    func testCompare() throws {
        for c in try spec()["compare"] as! [[Any]] {
            XCTAssertEqual(UpdateFeed.isNewer(c[0] as! String, than: c[1] as! String), c[2] as! Bool, "\(c[0]) vs \(c[1])")
        }
    }

    func testSHA() throws {
        for c in try spec()["sha256"] as! [[Any]] {
            XCTAssertEqual(UpdateFeed.parseSHA256(c[0] as! String), c[1] as? String, "\(c[0])")
        }
    }

    func testReleases() throws {
        for c in try spec()["releases"] as! [[String: Any]] {
            let data = try JSONSerialization.data(withJSONObject: c["json"]!)
            let info = UpdateFeed.parseRelease(data)
            let name = c["name"] as! String
            if let e = c["expect"] as? [String: Any] {
                XCTAssertEqual(info?.version.description, e["version"] as? String, name)
                XCTAssertEqual(Set(info?.assets.keys.map { $0 } ?? []), Set(e["assets"] as! [String]), name)
            } else { XCTAssertNil(info, name) }
        }
    }
}
