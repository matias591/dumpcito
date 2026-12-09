import BuddyCore
import XCTest

private let todaySpec: URL = URL(fileURLWithPath: #filePath)
    .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
    .appendingPathComponent("spec/work/today-cases.json")

/// Parses ISO 8601 with an offset or Z; returns the date and the offset in seconds as written.
private func parse(_ s: String) -> (date: Date, offset: Int)? {
    let f = ISO8601DateFormatter()
    guard let d = f.date(from: s) else { return nil }
    var offset = 0
    if !s.hasSuffix("Z"), s.count >= 6 {
        let tail = String(s.suffix(6)) // +02:00
        let sign = tail.first == "-" ? -1 : 1
        let parts = tail.dropFirst().split(separator: ":").compactMap { Int($0) }
        if parts.count == 2 { offset = sign * (parts[0] * 3600 + parts[1] * 60) }
    }
    return (d, offset)
}

final class TodayTests: XCTestCase {
    func testAllSpecCases() throws {
        let root = try JSONSerialization.jsonObject(with: Data(contentsOf: todaySpec)) as! [String: Any]
        let cases = root["cases"] as! [[String: Any]]
        XCTAssertGreaterThanOrEqual(cases.count, 8)
        for c in cases {
            let name = c["name"] as! String
            let (now, offset) = parse(c["now"] as! String)!
            var cal = Calendar(identifier: .gregorian)
            cal.timeZone = TimeZone(secondsFromGMT: offset)!

            let meetings = (c["meetings"] as! [[String: Any]]).map { m in
                MeetingEvent(id: m["id"] as! String, title: m["title"] as! String,
                             start: parse(m["start"] as! String)!.date, end: parse(m["end"] as! String)!.date,
                             joinURL: (m["joinUrl"] as? String).flatMap { $0.isEmpty ? nil : URL(string: $0) }, location: nil)
            }
            let items = (c["items"] as! [[String: Any]]).map { i in
                WorkItem(id: i["id"] as! String, source: "slack", title: i["id"] as! String,
                         urgency: WorkUrgency(rawValue: i["urgency"] as! String)!,
                         at: (i["at"] as? String).flatMap { parse($0)?.date })
            }
            let preps = Set(c["preps"] as! [String])
            let got = TodayLogic.summarize(meetings: meetings, items: items, prepIDs: preps, brief: c["brief"] as? String, now: now, calendar: cal)
            let exp = c["expected"] as! [String: Any]

            XCTAssertEqual(got.header, exp["header"] as? String, name)
            XCTAssertEqual(got.meetingsToday, exp["meetingsToday"] as? Int, name)
            XCTAssertEqual(got.needYou, exp["needYou"] as? Int, name)
            XCTAssertEqual(got.empty, exp["empty"] as? Bool, name)
            XCTAssertEqual(got.top.map(\.id), exp["top"] as? [String], name)
            XCTAssertEqual(got.more, exp["more"] as? Int, name)
            XCTAssertEqual(got.briefLine, exp["briefLine"] as? String, name)
            if let n = exp["next"] as? [String: Any] {
                XCTAssertEqual(got.next?.meeting.id, n["id"] as? String, name)
                XCTAssertEqual(got.next?.minutes, n["minutes"] as? Int, name)
                XCTAssertEqual(got.next?.until, n["until"] as? String, name)
                XCTAssertEqual(got.next?.canJoin, n["join"] as? Bool, name)
                XCTAssertEqual(got.next?.hasPrep, n["prep"] as? Bool, name)
            } else {
                XCTAssertNil(got.next, name)
            }
        }
    }
}
