import BuddyCore
import SwiftUI

// MARK: - Toasts for work moods

/// Item, digest, brief and prep alerts. Shared by the bubble and the panel's notice row.
struct WorkToastContent: View {
    let model: BuddyModel
    @Environment(\.buddyTheme) private var theme

    var body: some View {
        switch model.mood {
        case let .workItem(item): itemToast(item)
        case let .workDigest(n): simpleToast(label: "For you", title: "\(n) things for you", action: "Show", status: .idle) { show() }
        case .workBrief: simpleToast(label: "Morning brief", title: "Your brief is ready", action: "Open", status: .idle) {
            model.workBriefOpen = true; show()
        }
        case let .workRecap(text): simpleToast(label: "Friday recap", title: text.split(separator: "\n").first.map(String.init) ?? "Your week", action: "Open", status: .idle) {
            model.workRecapOpen = true; show()
        }
        case let .workPrep(id, title): simpleToast(label: "Prep ready", title: title, action: "Open", status: .idle) {
            model.shownPrepID = id; show()
        }
        case let .askThinking(progress): askThinking(progress)
        case let .askAnswer(text): askAnswer(text)
        default: EmptyView()
        }
    }

    private func show() {
        model.expanded = true
        model.onDismiss()
    }

    private func itemToast(_ item: WorkItem) -> some View {
        let high = item.urgency == .high
        return HStack(alignment: .top, spacing: 10) {
            StatusDot(status: high ? .needsYou : .idle).frame(width: 12, height: 18)
            VStack(alignment: .leading, spacing: 2) {
                Text(high ? "Needs you" : "For you")
                    .font(BuddyFont.label).textCase(.uppercase).tracking(0.6).foregroundStyle(theme.ink3)
                Text(item.title)
                    .font(BuddyFont.title).foregroundStyle(theme.ink)
                    .lineLimit(2).fixedSize(horizontal: false, vertical: true)
                Text(WorkFmt.meta(item, withAge: false))
                    .font(BuddyFont.meta).foregroundStyle(theme.ink2).lineLimit(1)
                if !item.detail.isEmpty {
                    Text(item.detail)
                        .font(BuddyFont.body).foregroundStyle(theme.ink2)
                        .lineLimit(2).fixedSize(horizontal: false, vertical: true)
                        .padding(.top, 2)
                }
            }
            .accessibilityElement(children: .combine)
            Spacer(minLength: 4)
            if let url = item.openURL {
                PillButton(title: "Open", prominent: high) { model.onOpenURL(url) }
                    .accessibilityLabel("Open \(item.title)")
            }
            IconButton(systemName: "xmark", label: "Dismiss") { model.onDismiss() }
        }
    }

    private func simpleToast(label: String, title: String, action: String, status: DotStatus, run: @escaping () -> Void) -> some View {
        HStack(spacing: 10) {
            StatusDot(status: status).frame(width: 12)
            VStack(alignment: .leading, spacing: 2) {
                Text(label).font(BuddyFont.label).textCase(.uppercase).tracking(0.6).foregroundStyle(theme.ink3)
                Text(title).font(BuddyFont.title).foregroundStyle(theme.ink).lineLimit(1)
            }
            .accessibilityElement(children: .combine)
            Spacer(minLength: 4)
            PillButton(title: action, action: run).accessibilityLabel("\(action) \(title)")
            IconButton(systemName: "xmark", label: "Dismiss") { model.onDismiss() }
        }
    }

    private func askThinking(_ progress: String) -> some View {
        HStack(spacing: 10) {
            StatusDot(status: .working).frame(width: 12)
            VStack(alignment: .leading, spacing: 2) {
                Text("Ask Claude").font(BuddyFont.label).textCase(.uppercase).tracking(0.6).foregroundStyle(theme.ink3)
                Text(progress).font(BuddyFont.body).foregroundStyle(theme.ink).lineLimit(1)
            }
            .accessibilityElement(children: .combine)
            Spacer(minLength: 4)
            IconButton(systemName: "xmark", label: "Cancel") { model.onDismissAsk() }
        }
    }

    private func askAnswer(_ text: String) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text("Answer").font(BuddyFont.label).textCase(.uppercase).tracking(0.6).foregroundStyle(theme.ink3)
                Spacer()
                IconButton(systemName: "xmark", label: "Dismiss") { model.onDismissAsk() }
            }
            AnswerText(text: text, openURL: model.onOpenURL).frame(maxHeight: 150)
            HStack(spacing: 6) {
                PillButton(title: "Copy") { model.onCopy(text) }
                PillButton(title: "Open panel") { model.expanded = true }
                Spacer()
            }
        }
    }
}

/// Answer text, selectable; https links inside it are tappable, nothing else opens.
struct AnswerText: View {
    let text: String
    let openURL: (URL) -> Void
    @Environment(\.buddyTheme) private var theme

    var body: some View {
        ScrollView(.vertical) {
            Text(WorkFmt.linked(text))
                .font(BuddyFont.body)
                .foregroundStyle(theme.ink)
                .lineSpacing(2)
                .textSelection(.enabled)
                .frame(maxWidth: .infinity, alignment: .leading)
                .tint(theme.ink)
                .environment(\.openURL, OpenURLAction { url in
                    if url.scheme?.lowercased() == "https" { openURL(url) }
                    return .handled
                })
        }
        .scrollIndicators(.never)
    }
}

enum WorkFmt {
    static func meta(_ item: WorkItem, withAge: Bool, now: Date = Date()) -> String {
        var parts: [String] = []
        if !item.from.isEmpty { parts.append(item.from) }
        parts.append(sourceName(item.source))
        if withAge, let at = item.at { parts.append(Fmt.age(at, now: now)) }
        return parts.joined(separator: " \u{00B7} ")
    }

    static func sourceName(_ s: String) -> String {
        switch s {
        case "slack": "Slack"
        case "email": "Email"
        case "calendar": "Calendar"
        case "salesforce": "Salesforce"
        case "confluence": "Confluence"
        case "jira": "Jira"
        default: "Other"
        }
    }

    /// Marks https links so they can be clicked; other schemes stay plain text.
    static func linked(_ text: String) -> AttributedString {
        var out = AttributedString(text)
        guard let detector = try? NSDataDetector(types: NSTextCheckingResult.CheckingType.link.rawValue) else { return out }
        let ns = text as NSString
        for m in detector.matches(in: text, range: NSRange(location: 0, length: ns.length)) {
            guard let url = m.url, url.scheme?.lowercased() == "https",
                  let r = Range(m.range, in: text), let ar = Range(r, in: out) else { continue }
            out[ar].link = url
            out[ar].underlineStyle = .single
        }
        return out
    }
}

// MARK: - Panel sections

struct WorkItemRow: View {
    let item: WorkItem
    var highlighted = false
    @Environment(\.buddyTheme) private var theme

    static let height: CGFloat = 44

    var body: some View {
        HStack(spacing: 10) {
            marker.frame(width: 12)
            VStack(alignment: .leading, spacing: 2) {
                Text(item.title).font(BuddyFont.rowTitle).foregroundStyle(theme.ink).lineLimit(1)
                Text(WorkFmt.meta(item, withAge: true)).font(BuddyFont.meta).foregroundStyle(theme.ink3).lineLimit(1)
            }
            Spacer(minLength: 4)
            if item.openURL != nil {
                Image(systemName: "arrow.up.right").font(.system(size: 9, weight: .semibold))
                    .foregroundStyle(theme.ink3).opacity(highlighted ? 1 : 0).accessibilityHidden(true)
            }
        }
        .padding(.horizontal, 10)
        .frame(height: Self.height)
        .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(highlighted ? theme.fillSelected : .clear))
        .contentShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("\(item.title), \(urgencyWord), \(WorkFmt.meta(item, withAge: true))")
    }

    private var urgencyWord: String { item.urgency == .high ? "needs you" : (item.urgency == .normal ? "today" : "for your information") }

    @ViewBuilder private var marker: some View {
        switch item.urgency {
        case .high: StatusDot(status: .needsYou)
        case .normal: StatusDot(status: .working, pulses: false)
        case .low: StatusDot(status: .dormant)
        }
    }
}

struct ForYouSection: View {
    let model: BuddyModel
    @Environment(\.buddyTheme) private var theme
    private static let maxRows = 4

    var body: some View {
        let items = model.workItems
        ScrollViewReader { proxy in
            VStack(spacing: 0) {
                TodayCard(model: model) { topIDs in
                    guard let target = items.first(where: { !topIDs.contains($0.id) }) else { return }
                    withAnimation(Motion.surface) { proxy.scrollTo(target.id, anchor: .top) }
                }
                Hairline().padding(.vertical, 4)
                SectionLabel(text: "For you", trailing: model.workScanning ? "Checking\u{2026}" : (items.isEmpty ? nil : "\(items.count)"))
                if items.isEmpty {
                    Text(model.workError ?? "Nothing needs you right now")
                        .font(BuddyFont.meta).foregroundStyle(theme.ink3)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(.horizontal, 10).frame(height: WorkItemRow.height)
                } else {
                    ScrollView(.vertical) {
                        VStack(spacing: 0) {
                            ForEach(items) { item in HoverItem(item: item, open: model.onOpenURL) }
                        }
                    }
                    .scrollIndicators(.never)
                    .scrollDisabled(items.count <= Self.maxRows)
                    .frame(height: CGFloat(min(items.count, Self.maxRows)) * WorkItemRow.height)
                }
            }
        }
    }
}

/// One glanceable summary: header, next meeting with Join / Prep, the top open items, the brief's first line.
/// All numbers and ordering come from `TodayLogic` (spec/work/today-cases.json).
struct TodayCard: View {
    let model: BuddyModel
    /// Off while the panel's own next-meeting block is still drawn above the card.
    var showsMeeting = true
    /// "N more": jump to the list below, given the ids already shown here.
    let onMore: (Set<String>) -> Void
    @Environment(\.buddyTheme) private var theme

    var body: some View {
        TimelineView(.everyMinute) { context in
            let sum = TodayLogic.summarize(meetings: model.workMeetings, items: model.workItems,
                                           prepIDs: Set(model.workPreps.keys), brief: model.workBrief, now: context.date)
            VStack(alignment: .leading, spacing: 8) {
                Text(sum.header).font(BuddyFont.title).foregroundStyle(theme.ink).lineLimit(1)
                    .padding(.horizontal, 10).padding(.top, 4)
                if showsMeeting, let next = sum.next { meeting(next) }
                if sum.empty {
                    HStack(spacing: 10) {
                        StatusDot(status: .idle).frame(width: 12)
                        Text(TodayLogic.emptyText).font(BuddyFont.meta).foregroundStyle(theme.ink3)
                        Spacer(minLength: 0)
                    }
                    .padding(.horizontal, 10).frame(height: WorkItemRow.height)
                    .accessibilityElement(children: .combine)
                } else {
                    VStack(spacing: 0) {
                        ForEach(sum.top) { item in
                            HStack(spacing: 6) {
                                HoverItem(item: item, open: model.onOpenURL)
                                if let url = item.openURL {
                                    PillButton(title: "Open") { model.onOpenURL(url) }
                                        .accessibilityLabel("Open \(item.title)")
                                }
                            }
                        }
                        if sum.more > 0 {
                            Button { onMore(Set(sum.top.map(\.id))) } label: {
                                Text("\(sum.more) more").font(BuddyFont.meta).foregroundStyle(theme.ink2)
                                    .frame(maxWidth: .infinity, alignment: .leading)
                                    .padding(.horizontal, 10).frame(height: 28).contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            .accessibilityHint("Scrolls to the full list")
                        }
                    }
                }
                if !sum.briefLine.isEmpty {
                    Button { withAnimation(Motion.surface) { model.workBriefOpen = true } } label: {
                        HStack(spacing: 8) {
                            Image(systemName: "sun.max").font(.system(size: 10, weight: .medium)).foregroundStyle(theme.ink3).frame(width: 12)
                            Text(sum.briefLine).font(BuddyFont.meta).foregroundStyle(theme.ink3).lineLimit(1)
                            Spacer(minLength: 0)
                        }
                        .padding(.horizontal, 10).frame(height: 24).contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel("Morning brief: \(sum.briefLine)")
                }
            }
        }
    }

    private func meeting(_ next: TodayNext) -> some View {
        let m = next.meeting
        return HStack(spacing: 10) {
            VStack(alignment: .leading, spacing: 3) {
                Text(m.title).font(BuddyFont.title).foregroundStyle(theme.ink).lineLimit(1)
                Text("\(next.until) \u{00B7} \(Fmt.timeRange(m))").font(BuddyFont.meta).foregroundStyle(theme.ink2).lineLimit(1)
            }
            .accessibilityElement(children: .combine)
            Spacer(minLength: 8)
            if next.hasPrep {
                PillButton(title: "Prep") { model.shownPrepID = model.shownPrepID == m.id ? nil : m.id }
                    .accessibilityLabel("Prep for \(m.title)")
            } else if model.workPrepRunning.contains(m.id) {
                Text("Preparing\u{2026}").font(BuddyFont.meta).foregroundStyle(theme.ink3)
            } else {
                PillButton(title: "Prep") { model.onPrep(m) }.accessibilityLabel("Prepare for \(m.title)")
            }
            if next.canJoin {
                PillButton(title: "Join", prominent: true) { model.onJoinMeeting(m) }.accessibilityLabel("Join \(m.title)")
            }
        }
        .padding(.horizontal, 10).padding(.vertical, 8)
        .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(theme.fillHover))
    }
}

struct HoverItem: View {
    let item: WorkItem
    let open: (URL) -> Void
    @State private var hovering = false

    var body: some View {
        Group {
            if let url = item.openURL {
                Button { open(url) } label: { WorkItemRow(item: item, highlighted: hovering) }
                    .buttonStyle(.plain)
                    .accessibilityHint("Opens the link")
            } else {
                WorkItemRow(item: item)
            }
        }
        .onHover { hovering = $0 }
        .animation(Motion.selection, value: hovering)
    }
}

struct BriefRow: View {
    let model: BuddyModel
    /// The Friday recap instead of the morning brief.
    var recap = false
    @Environment(\.buddyTheme) private var theme
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private var isOpen: Bool { recap ? model.workRecapOpen : model.workBriefOpen }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Button {
                withAnimation(reduceMotion ? Motion.reduced : Motion.surface) { if recap { model.workRecapOpen.toggle() } else { model.workBriefOpen.toggle() } }
            } label: {
                HStack(spacing: 10) {
                    Image(systemName: recap ? "calendar" : "sun.max").font(.system(size: 11, weight: .medium)).foregroundStyle(theme.ink2).frame(width: 12)
                    Text(recap ? "Friday recap" : "Morning brief").font(BuddyFont.rowTitle).foregroundStyle(theme.ink)
                    Spacer()
                    Image(systemName: "chevron.down").font(.system(size: 9, weight: .semibold)).foregroundStyle(theme.ink3)
                        .rotationEffect(.degrees(isOpen ? 180 : 0))
                }
                .padding(.horizontal, 10).frame(height: 32)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityValue(isOpen ? "Expanded" : "Collapsed")
            if isOpen {
                ScrollView(.vertical) {
                    Text(recap ? model.workRecap : model.workBrief)
                        .font(BuddyFont.body).foregroundStyle(theme.ink2).lineSpacing(2)
                        .textSelection(.enabled)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(.horizontal, 10).padding(.bottom, 8)
                }
                .scrollIndicators(.never)
                .frame(maxHeight: 150)
                .transition(.opacity)
            }
        }
    }
}

struct PrepCard: View {
    let model: BuddyModel
    let prep: WorkPrep
    @Environment(\.buddyTheme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Prep").font(BuddyFont.label).textCase(.uppercase).tracking(0.6).foregroundStyle(theme.ink3)
            ScrollView(.vertical) {
                Text(prep.brief.isEmpty ? "Nothing useful found." : prep.brief)
                    .font(BuddyFont.body).foregroundStyle(theme.ink).lineSpacing(2).textSelection(.enabled)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            .scrollIndicators(.never).frame(maxHeight: 130)
            ForEach(Array(prep.links.enumerated()), id: \.offset) { _, link in
                if let url = link.openURL {
                    Button { model.onOpenURL(url) } label: {
                        HStack(spacing: 6) {
                            Image(systemName: "arrow.up.right").font(.system(size: 9, weight: .semibold))
                            Text(link.title).font(BuddyFont.meta).lineLimit(1)
                            Spacer(minLength: 0)
                        }
                        .foregroundStyle(theme.ink2)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel("Open \(link.title)")
                }
            }
        }
        .padding(12)
        .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(theme.fillHover))
        .padding(.horizontal, 10).padding(.bottom, 10)
    }
}

/// The answer to "Ask Claude" inside the panel: progress while it runs, then text with Copy, Follow up, dismiss.
struct AskCard: View {
    let model: BuddyModel
    let onFollowUp: () -> Void
    @Environment(\.buddyTheme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            switch model.ask {
            case .idle: EmptyView()
            case let .thinking(progress):
                HStack(spacing: 10) {
                    StatusDot(status: .working).frame(width: 12)
                    Text(progress).font(BuddyFont.body).foregroundStyle(theme.ink2).lineLimit(1)
                    Spacer()
                    IconButton(systemName: "xmark", label: "Cancel") { model.onDismissAsk() }
                }
                .accessibilityElement(children: .combine)
            case let .answer(text):
                HStack {
                    Text("Answer").font(BuddyFont.label).textCase(.uppercase).tracking(0.6).foregroundStyle(theme.ink3)
                    Spacer()
                    IconButton(systemName: "xmark", label: "Dismiss answer") { model.onDismissAsk() }
                }
                AnswerText(text: text, openURL: model.onOpenURL).frame(maxHeight: 170)
                HStack(spacing: 6) {
                    PillButton(title: "Copy") { model.onCopy(text) }
                    PillButton(title: "Follow up", action: onFollowUp)
                    Spacer()
                }
            case let .failed(message):
                HStack(alignment: .top, spacing: 10) {
                    Image(systemName: "exclamationmark").font(.system(size: 10, weight: .bold)).foregroundStyle(theme.ink2).frame(width: 12, height: 18)
                    Text(message).font(BuddyFont.body).foregroundStyle(theme.ink).lineLimit(3).fixedSize(horizontal: false, vertical: true)
                    Spacer(minLength: 4)
                    IconButton(systemName: "xmark", label: "Dismiss") { model.onDismissAsk() }
                }
            }
        }
        .padding(12)
        .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(theme.fillHover))
        .padding(.horizontal, 10).padding(.vertical, 8)
    }
}

/// Grows with its content up to `maxHeight`, then scrolls.
struct AutoScroll<Content: View>: View {
    let maxHeight: CGFloat
    @ViewBuilder let content: Content
    @State private var height: CGFloat = 0

    var body: some View {
        ScrollView(.vertical) {
            content.background(GeometryReader { g in Color.clear.preference(key: HeightKey.self, value: g.size.height) })
        }
        .scrollIndicators(.never)
        .frame(height: height > 0 ? min(height, maxHeight) : maxHeight)
        .onPreferenceChange(HeightKey.self) { height = $0 }
    }
}

private struct HeightKey: PreferenceKey {
    static let defaultValue: CGFloat = 0
    static func reduce(value: inout CGFloat, nextValue: () -> CGFloat) { value = max(value, nextValue()) }
}

/// First row of the hold-to-talk picker in work mode.
struct WorkTargetRow: View {
    let highlighted: Bool
    let showsReturnKey: Bool
    @Environment(\.buddyTheme) private var theme

    var body: some View {
        HStack(spacing: 10) {
            Image(systemName: "sparkles").font(.system(size: 11, weight: .medium)).foregroundStyle(theme.ink).frame(width: 12)
            VStack(alignment: .leading, spacing: 2) {
                Text("Ask Claude (work)").font(BuddyFont.rowTitle).foregroundStyle(theme.ink).lineLimit(1)
                Text("Slack, email, calendar, Salesforce, Confluence").font(BuddyFont.meta).foregroundStyle(theme.ink3).lineLimit(1)
            }
            Spacer(minLength: 4)
            if showsReturnKey { KeyCap(symbol: "return") }
        }
        .padding(.horizontal, 10)
        .frame(height: SessionRow.height)
        .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(highlighted ? theme.fillSelected : .clear))
        .contentShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Ask Claude, work assistant")
    }
}
