import BuddyCore
import SwiftUI

public struct WorkSetupActions {
    public var installClaude: () -> Void
    /// Polled every 3 s while the Connect Claude step is open.
    public var recheckClaude: () -> Void
    public var signIn: () -> Void
    public var checkConnections: () -> Void
    public var openConnectors: () -> Void
    public var copyPhonePrompt: () -> Void
    /// Enables work mode with the picked team and runs the first scan.
    public var finish: () -> Void

    public init(installClaude: @escaping () -> Void = {}, recheckClaude: @escaping () -> Void = {}, signIn: @escaping () -> Void = {},
                checkConnections: @escaping () -> Void = {}, openConnectors: @escaping () -> Void = {},
                copyPhonePrompt: @escaping () -> Void = {}, finish: @escaping () -> Void = {}) {
        self.installClaude = installClaude; self.recheckClaude = recheckClaude; self.signIn = signIn
        self.checkConnections = checkConnections; self.openConnectors = openConnectors
        self.copyPhonePrompt = copyPhonePrompt; self.finish = finish
    }
}

public enum WorkSetupStep: Int, CaseIterable, Sendable { case team, claude, connections, phone, done }

/// "What do you use Dumpcito for?", then either the existing tour or the work setup.
public struct SetupFlowView: View {
    public enum Mode { case choose, tour, work }
    private let settings: BuddySettings
    private let tourActions: OnboardingActions
    private let workActions: WorkSetupActions
    @State private var mode: Mode
    @Environment(\.colorScheme) private var colorScheme
    @Environment(\.colorSchemeContrast) private var contrast
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    public init(settings: BuddySettings, tourActions: OnboardingActions, workActions: WorkSetupActions, start: Mode = .choose) {
        self.settings = settings; self.tourActions = tourActions; self.workActions = workActions
        _mode = State(initialValue: start)
    }

    public var body: some View {
        let theme = Theme(isDark: colorScheme == .dark, highContrast: contrast == .increased)
        Group {
            switch mode {
            case .choose: PurposeView(settings: settings) { mode = $0 }
            case .tour: OnboardingView(settings: settings, actions: tourActions)
            case .work: WorkSetupView(settings: settings, actions: workActions, back: { mode = .choose })
            }
        }
        .frame(width: OnboardingView.size.width, height: OnboardingView.size.height)
        .background(theme.solidSurface)
        .environment(\.buddyTheme, theme)
        .animation(reduceMotion ? Motion.reduced : Motion.surface, value: mode)
    }
}

struct PurposeView: View {
    let settings: BuddySettings
    let pick: (SetupFlowView.Mode) -> Void
    @Environment(\.buddyTheme) private var theme

    var body: some View {
        VStack(spacing: 22) {
            Spacer(minLength: 0)
            SkinPreview(skin: settings.skin, side: 96)
            Text("What do you use Dumpcito for?").font(.system(size: 26, weight: .semibold)).foregroundStyle(theme.ink)
                .multilineTextAlignment(.center)
            VStack(spacing: 10) {
                choice(symbol: "terminal", title: "Coding agents", text: "Tells you when Claude Code, Codex or Cursor needs an answer.", mode: .tour)
                choice(symbol: "briefcase", title: "Work", text: "Watches Slack, email, calendar and Salesforce for things that need you, and preps your meetings.", mode: .work)
            }
            .padding(.horizontal, 40)
            Text("You can set up the other one later from the menu.").font(BuddyFont.meta).foregroundStyle(theme.ink3)
            VStack(spacing: 2) {
                Text("Meet Orcu, the orca who is Dumpcito's mascot.").font(BuddyFont.meta).foregroundStyle(theme.ink2)
                if let url = URL(string: BuddySkin.orcuIntroURL) {
                    Link("Watch Orcu's intro", destination: url).font(BuddyFont.meta)
                }
            }
            Spacer(minLength: 0)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private func choice(symbol: String, title: String, text: String, mode: SetupFlowView.Mode) -> some View {
        ChoiceCard(symbol: symbol, title: title, text: text) { pick(mode) }
    }
}

private struct ChoiceCard: View {
    let symbol: String, title: String, text: String
    let action: () -> Void
    @Environment(\.buddyTheme) private var theme
    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 14) {
                Image(systemName: symbol).font(.system(size: 18, weight: .medium)).foregroundStyle(theme.ink).frame(width: 28)
                VStack(alignment: .leading, spacing: 3) {
                    Text(title).font(BuddyFont.title).foregroundStyle(theme.ink)
                    Text(text).font(BuddyFont.body).foregroundStyle(theme.ink2).fixedSize(horizontal: false, vertical: true)
                        .multilineTextAlignment(.leading)
                }
                Spacer(minLength: 0)
                Image(systemName: "chevron.right").font(.system(size: 10, weight: .semibold)).foregroundStyle(theme.ink3)
            }
            .padding(14)
            .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(hovering ? theme.fillSelected : theme.fillHover))
            .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).strokeBorder(theme.hairline, lineWidth: 1))
            .contentShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 }
        .animation(Motion.selection, value: hovering)
    }
}

/// Team, Connect Claude, connections, phone, done.
public struct WorkSetupView: View {
    private let settings: BuddySettings
    private let actions: WorkSetupActions
    private let back: () -> Void
    @State private var step: WorkSetupStep
    @State private var forward = true
    @State private var copied = false
    @Environment(\.buddyTheme) private var theme
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    public init(settings: BuddySettings, actions: WorkSetupActions, initialStep: WorkSetupStep = .team, back: @escaping () -> Void = {}) {
        self.settings = settings; self.actions = actions; self.back = back
        _step = State(initialValue: initialStep)
    }

    public var body: some View {
        VStack(spacing: 0) {
            ZStack {
                content
                    .id(step)
                    .transition(reduceMotion ? .opacity : .asymmetric(
                        insertion: .move(edge: forward ? .trailing : .leading).combined(with: .opacity),
                        removal: .move(edge: forward ? .leading : .trailing).combined(with: .opacity)))
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .clipped()
            footer
        }
        .animation(reduceMotion ? Motion.reduced : Motion.surface, value: step)
    }

    @ViewBuilder private var content: some View {
        switch step {
        case .team:
            page(title: "Which team are you on?", body: "It tunes what Dumpcito looks for, like open cases for Support or deals for Sales.") {
                VStack(spacing: 8) {
                    ForEach(WorkTeam.allCases, id: \.self) { t in
                        TeamCard(team: t, selected: settings.workTeam == t) { settings.workTeam = t }
                    }
                }
                .padding(.horizontal, 90)
            }
        case .claude:
            page(title: "Connect Claude", body: "Dumpcito runs Claude on this Mac under your own sign-in, so it sees only what your Claude account can see. Dumpcito stores no passwords.") {
                claudeCard.padding(.horizontal, 40)
            }
            .task {
                for _ in 0..<200 where !Task.isCancelled {
                    actions.recheckClaude()
                    try? await Task.sleep(nanoseconds: 3_000_000_000)
                }
            }
        case .connections:
            page(title: "Your connections", body: "Claude reads these as you, read-only. Connect any that are missing in your Claude settings.") {
                VStack(spacing: 6) {
                    ForEach(WorkSource.allCases, id: \.self) { s in
                        ConnectionLine(name: s.displayName, state: settings.workConnectors[s] ?? .pending, connect: actions.openConnectors)
                    }
                    HStack {
                        PillButton(title: settings.workChecking ? "Checking\u{2026}" : "Check again", action: actions.checkConnections)
                            .disabled(settings.workChecking)
                        Spacer()
                    }
                    .padding(.top, 6)
                }
                .padding(.horizontal, 56)
            }
            .onAppear { if settings.workConnectors.isEmpty { actions.checkConnections() } }
        case .phone:
            page(title: "On your phone", body: "Install the Claude app (App Store or Google Play) and sign in with the same work account. The same connections work there. For a morning brief on your phone, create a scheduled task in the Claude app (Cowork) with this prompt, weekdays at 08:00. Claude notifies your phone when it runs.") {
                PillButton(title: copied ? "Copied" : "Copy prompt", prominent: !copied) { actions.copyPhonePrompt(); copied = true }
            }
        case .done:
            page(title: "You're set", body: "Dumpcito checks in the background during work hours (Mon to Fri, 08:00 to 19:00) and speaks up only when something needs you. Every run counts against your Claude plan, so scans use the small model.", artFirst: true) {
                SkinPreview(skin: settings.skin, side: 96)
            }
        }
    }

    @ViewBuilder private var claudeCard: some View {
        VStack(alignment: .leading, spacing: 10) {
            switch settings.workClaude {
            case .checking:
                line(title: "Looking for Claude\u{2026}", detail: "This takes a second.")
            case .missing:
                line(title: "Claude is not installed", detail: "Opens a Terminal window so you can see exactly what runs.")
                PillButton(title: "Install Claude", prominent: true, action: actions.installClaude)
            case .signedOut:
                line(title: "Claude is installed, not signed in", detail: "Opens a Terminal window and your browser. Use your company account.")
                PillButton(title: "Sign in", prominent: true, action: actions.signIn)
            case let .signedIn(email, org, warning):
                HStack(spacing: 10) {
                    Image(systemName: "checkmark.circle.fill").foregroundStyle(theme.ink)
                    VStack(alignment: .leading, spacing: 2) {
                        Text(email).font(BuddyFont.title).foregroundStyle(theme.ink)
                        Text(org.isEmpty ? "Signed in with claude.ai" : org).font(BuddyFont.meta).foregroundStyle(theme.ink3)
                    }
                }
                Text("Is this your company account? If not, sign out in Claude and sign in again.").font(BuddyFont.meta).foregroundStyle(theme.ink3)
                if let warning { Text(warning).font(BuddyFont.meta).foregroundStyle(theme.ink2) }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(16)
        .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(theme.fillHover))
        .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).strokeBorder(theme.hairline, lineWidth: 0.5))
    }

    private func line(title: String, detail: String) -> some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(title).font(BuddyFont.title).foregroundStyle(theme.ink)
            Text(detail).font(BuddyFont.meta).foregroundStyle(theme.ink3).fixedSize(horizontal: false, vertical: true)
        }
    }

    private func page<Art: View>(title: String, body: String?, artFirst: Bool = false, @ViewBuilder art: () -> Art) -> some View {
        VStack(spacing: 18) {
            Spacer(minLength: 0)
            if artFirst { art() }
            Text(title).font(.system(size: 26, weight: .semibold)).foregroundStyle(theme.ink).multilineTextAlignment(.center)
            if let body {
                Text(body).font(.system(size: 14)).foregroundStyle(theme.ink2)
                    .multilineTextAlignment(.center).lineSpacing(2)
                    .padding(.horizontal, 48).fixedSize(horizontal: false, vertical: true)
            }
            if !artFirst { art().padding(.top, 4) }
            Spacer(minLength: 0)
        }
        .frame(maxWidth: .infinity)
        .padding(.top, 24)
    }

    private var footer: some View {
        HStack {
            if step != .done { PillButton(title: "Back") { go(-1) } }
            Spacer()
            HStack(spacing: 6) {
                ForEach(WorkSetupStep.allCases, id: \.rawValue) { s in
                    Circle().fill(s == step ? theme.ink : theme.ink.opacity(0.2)).frame(width: 6, height: 6)
                }
            }
            Spacer()
            if step == .done {
                PillButton(title: "Done", prominent: true, action: actions.finish)
            } else {
                PillButton(title: nextTitle, prominent: true) { go(1) }
            }
        }
        .padding(.horizontal, 24)
        .frame(height: 64)
        .overlay(alignment: .top) { Rectangle().fill(theme.hairline).frame(height: 0.5) }
    }

    private var nextTitle: String {
        if step == .claude, case .signedIn = settings.workClaude { return "Next" }
        return step == .claude ? "Skip" : "Next"
    }

    private func go(_ delta: Int) {
        let next = step.rawValue + delta
        if next < 0 { back(); return }
        forward = delta > 0
        step = WorkSetupStep(rawValue: min(next, WorkSetupStep.allCases.count - 1)) ?? step
    }
}

private struct TeamCard: View {
    let team: WorkTeam, selected: Bool
    let action: () -> Void
    @Environment(\.buddyTheme) private var theme
    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            HStack {
                Text(team.displayName).font(BuddyFont.title).foregroundStyle(theme.ink)
                Spacer()
                if selected { Image(systemName: "checkmark").font(.system(size: 11, weight: .bold)).foregroundStyle(theme.ink) }
            }
            .padding(.horizontal, 14).frame(height: 40)
            .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(selected ? theme.fillSelected : (hovering ? theme.fillHover : .clear)))
            .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).strokeBorder(selected ? theme.ink.opacity(0.5) : theme.hairline, lineWidth: 1))
            .contentShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 }
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

private struct ConnectionLine: View {
    let name: String
    let state: ConnectorState
    let connect: () -> Void
    @Environment(\.buddyTheme) private var theme

    var body: some View {
        HStack(spacing: 10) {
            ConnectionMark(state: state)
            Text(name).font(BuddyFont.title).foregroundStyle(theme.ink)
            Spacer()
            if state == .connected {
                Text(state.label).font(BuddyFont.meta).foregroundStyle(theme.ink3)
            } else {
                Text(state.label).font(BuddyFont.meta).foregroundStyle(theme.ink3)
                if state != .pending { PillButton(title: "Connect", action: connect) }
            }
        }
        .padding(.horizontal, 14).frame(height: 40)
        .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(theme.fillHover))
        .accessibilityElement(children: .combine)
    }
}

/// One setup step on the setup window's surface. For the gallery and screenshots.
public struct WorkSetupPreview: View {
    let settings: BuddySettings
    let step: WorkSetupStep
    @Environment(\.colorScheme) private var colorScheme
    @Environment(\.colorSchemeContrast) private var contrast

    public init(settings: BuddySettings, step: WorkSetupStep) { self.settings = settings; self.step = step }

    public var body: some View {
        let theme = Theme(isDark: colorScheme == .dark, highContrast: contrast == .increased)
        WorkSetupView(settings: settings, actions: WorkSetupActions(), initialStep: step)
            .frame(width: OnboardingView.size.width, height: OnboardingView.size.height)
            .background(theme.solidSurface)
            .environment(\.buddyTheme, theme)
    }
}
