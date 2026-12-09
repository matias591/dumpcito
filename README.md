# Dumpcito

A small companion that lives on your desktop. It taps you when a coding agent (Claude Code, Codex, Cursor) needs an answer or finishes a long turn, and, on the Mac, when a meeting is about to start. It stays out of the way the rest of the time.

- **Alerts that matter, driven by hooks only.** A permission prompt, a finished turn that took 20 seconds or more, a meeting about to start. Dumpcito never guesses from transcripts, idle time or window titles, so there are no phantom alerts.
- **It finds you.** Hops to the display you are on. While it needs you it trails your cursor, and holds still when you move toward it so you can click it.
- **Hold to talk.** Hold `Ctrl+Option+Space`, say something, and send your words plus a screenshot to a Claude Code session. Speech is recognised on your Mac.
- **Nine skins, on Mac, Windows and Linux.** Orcu (our mascot, the default for new installs; the first-run setup has a link to Orcu's intro), Jelly, Pixel, Pocket, Dumpling, Orca, Dog, Seapod and BizzApps float in the corner of your screen and react to alerts. Right-click it to switch skins (on Windows and Linux also tray menu > Character), mute sounds, pause or hide it. On Mac the menu also replays the tour.
- **Work mode (optional).** Not a coder? Dumpcito can watch Slack, email, your calendar and Salesforce through your company's Claude connectors, tell you what needs you, prepare you for meetings, and answer questions. See [Work mode](#work-mode).

Two native apps: macOS 14 or later (Apple Silicon or Intel), and Windows 10/11 (x64, tray app with the floating character). The Windows app is new and has had less real-world testing; see [Windows](#windows).

## Install

Dumpcito is not signed with an Apple Developer ID yet, so macOS will warn you the first time.

1. Download `Dumpcito.zip` from the latest release and unzip it.
2. Check the download: `shasum -a 256 Dumpcito.zip` should match `Dumpcito.zip.sha256` on the release page.
3. Move `Dumpcito.app` to `/Applications`.
4. Open it. macOS says it cannot verify the app. Open **System Settings > Privacy & Security**, scroll down, click **Open Anyway**, and confirm. (Or, in Terminal: `xattr -dr com.apple.quarantine /Applications/Dumpcito.app`.)
5. Follow the short tour. Every step can be skipped.

If you would rather not trust a binary, build it yourself (below). The source is small enough to read.

## Connect your coding agents

The tour lists Claude Code, Codex and Cursor. Connecting adds a small hook to that tool's hook file (`~/.claude/settings.json`, `~/.codex/hooks.json`, `~/.cursor/hooks.json`) so Dumpcito knows exactly when a session needs you or finishes. A tick appears next to a tool once Dumpcito has seen it send an event.

- Claude Code (terminal, VS Code, Desktop Code tab): "needs you" and "finished". Also covers Copilot in VS Code (finished only).
- Codex: "needs you" and "finished". After connecting, open Codex and run `/hooks` once to trust Dumpcito.
- Cursor: "finished" only. Cursor exposes no "needs approval" event.
- Claude Desktop chat and ChatGPT desktop have no hooks and are not supported.

- A timestamped backup (`settings.json.dumpcito-backup-...`) is written before the first change.
- Only entries Dumpcito added are ever touched. Your own hooks and settings are kept.
- The hook runs `Dumpcito --hook`, which writes a small state file per session under `~/.dumpcito/state/`. Alerts come only from these hook events, never from guessing. It never fails loudly and does nothing if Dumpcito has been deleted.
- Disconnect any tool any time from Dumpcito's menu.

Hold-to-talk copies your transcribed prompt to the clipboard so you can paste it into an already open session, or opens a **new** Claude Code session in VS Code with it filled in (you press Enter).

## Work mode

A desk assistant for Support, Sales, Customer Success or anyone else. Pick **Work** in the first-run setup (or **Set up…** in the menu) and choose your team.

- **What needs you.** Every 15 minutes during work hours (weekdays 8:00–19:00 by default) it checks Slack DMs and mentions, emails waiting for your reply, and your team's Salesforce records (Support: your open Cases with a new customer reply; Sales: your Opportunities and new Leads; Customer Success: escalations and renewals on your accounts; Ops: new or changed Seapod builds, orders and RMA requests and sync issues from the Ops Portal). New things show as a small card with **Open**. More than three at once become one "N things for you" card.
- **Today card.** The top of the panel is one glance: today's meetings, the three things that need you most (with Open), and the next meeting with Join and Prep.
- **Morning brief.** The first check of the day also writes a short brief: today's meetings, the top open items, what is due.
- **Friday recap.** On Fridays after 16:00, once a week, if Work mode is on and at least one check ran that week, Dumpcito makes one extra read-only run (Sonnet) that writes "what I handled this week" in at most 12 lines: meetings held, items closed or answered, and what is still open going into next week. It shows as a neutral card with **Open** and stays available for three days.
- **Meeting prep.** About 20 minutes before a meeting with other people, it pulls the account, open cases or deals, recent emails and Slack threads, and Confluence pages, and writes a short prep with talking points. Five minutes before, the meeting card has **Join** and **Prep**.
- **Ask Claude.** Type a question in the panel (or hold to talk on the Mac): "What's the latest on case 00012345?", "Which of my accounts renew next quarter?", "Draft a reply to Dana". Follow-up questions keep the context.
- **Pipeline Buddy (Sales).** If your Claude organisation has the Pipeline Buddy connector, Dumpcito shows it under Connections and uses it to find your own open opportunities. In Ask you can say "Update next steps on my Acme deal": Claude only proposes the change, and nothing is saved in Salesforce until you tap **Save** in the Slack message Pipeline Buddy sends you.
- **Ops Portal (Ops).** Pick **Ops** as your team (Operations and Production) and Dumpcito reads the company's Ops Portal connector, read-only: new or changed Seapod builds, orders, RMA requests and sync issues, and what looks stuck. Ask works on it too: "What is stuck in production?", "Any open RMAs this week?". The Ops Portal shows under Connections like the other sources.
- **On your phone.** Install the Claude app (App Store or Google Play) and sign in with the same work account: the same connections work there. The setup's phone step gives you a morning-brief prompt to schedule in the Claude app, which then notifies your phone.

How it works and what it needs:

- Dumpcito runs the official **Claude Code** command-line tool in the background, signed in as you. Setup installs it (one command in a visible Terminal or PowerShell window) and opens Claude's sign-in page. Every Claude Team and Enterprise seat includes Claude Code.
- It only sees what your Claude account is connected to (claude.ai > Settings > Connectors): Slack, Gmail, Google Calendar, Atlassian (Confluence) and Salesforce, or whatever your admin enabled. **Connections** in the menu shows each one; **Connect** opens that settings page. Dumpcito never holds a password or token.
- **Read-only, drafts at most.** A guard built into Dumpcito approves every tool call Claude makes. Background checks and meeting prep can only read. Ask can also create email or Slack drafts, which you review and send yourself. Nothing is ever sent, posted, changed or deleted, even if an email or message tries to tell Claude to.
- Each check uses your Claude plan's usage. Checks use the small Haiku model; prep and answers use Sonnet. Change the interval or hours in the menu.
- Stored on your computer, owner-only: item titles and links, meeting titles and attendees, briefs and preps (`~/Library/Application Support/Dumpcito/work/` on the Mac, `%LOCALAPPDATA%\Dumpcito\work\` on Windows), and a log with run times only. **Clear work data** deletes them. Turning Work mode off stops all checks.

## Levels (experimental, off by default)

Switch on **Levels** in the menu and Dumpcito grows with you. It counts finished Claude Code sessions and meetings you join through Dumpcito, sets your level against your own last four weeks, and gets slightly bigger as you level up. Beating your usual pace earns nothing extra, a quiet week costs nothing, and levels never go down.

- Counts only. No titles, names or content are stored, in `~/Library/Application Support/Dumpcito/progress.json` (owner-only).
- Nothing leaves your Mac, there is no leaderboard, and pausing nudges also pauses counting.
- **Reset levels** in the menu deletes the file.

## Calendar

Dumpcito reads the macOS Calendar app, so it works with any calendar macOS knows about. For Google Calendar, add the account in **System Settings > Internet Accounts > Google** with Calendars switched on. Dumpcito's menu shows whether calendar access is connected.

## Updates

Installed apps check this repo's latest GitHub release a minute after launch and then every six hours. Nothing is sent but that request.

- **Mac:** the update is downloaded, checked against its SHA-256 and the app's bundle id and version, and staged. Open the menu and choose **Restart to update to X**. Dumpcito swaps itself in place and relaunches. It needs Dumpcito to sit in a folder you can write to (Applications is fine).
- **Windows:** same flow from the tray menu. The running exe is renamed to `Dumpcito.exe.old` and the new one takes its place.
- **Linux:** the tray menu offers **Update to X**, which installs the verified `.deb` through `pkexec` (a normal password prompt). Without `pkexec` it opens the release page.
- **Check for updates** in the menu runs a check on demand.
- Builds from before this feature have no updater: install one release by hand, and it updates itself from then on.
- On the Mac, an ad-hoc signed build looks like a new app to macOS after each update, so it asks for Screen Recording, Microphone and Calendar again. A stable signing identity avoids that: add the `DUMPCITO_CERT_P12_BASE64` and `DUMPCITO_CERT_PASSWORD` repo secrets (a self-signed "Dumpcito Dev" code-signing certificate exported as .p12) and the release workflow signs with it.

## Releasing

Push a tag: `git tag v1.2.0 && git push origin v1.2.0`. The Release workflow tests, builds the Mac zip, Windows zip and Linux `.deb` with the version taken from the tag, writes a `.sha256` for each, and publishes the release. Installed apps pick it up on their own. Tags with a dash (`v1.2.0-beta`) publish as prereleases, which the updater ignores.

## Privacy and security

What Dumpcito does, so you can judge it:

- **No network access of its own.** There is no networking code in the app. Speech recognition runs on-device, and Dumpcito refuses to fall back to Apple's servers. Work mode, which is off unless you turn it on, runs the Claude Code tool, which talks to Anthropic and to the tools your Claude account is connected to; see [Work mode](#work-mode).
- **What it reads.** The state files its own hook writes (session id, folder, first 80 characters of your last prompt as a title, and state) and, on the Mac, your calendar events (title, time, join link). It does not read transcripts or your code.
- **What it writes.** One small state file per session in `~/.dumpcito/state/`, screenshots in `~/Library/Caches/Dumpcito/captures/`, and, only if you turn Levels on, a counts file in `~/Library/Application Support/Dumpcito/`. All are owner-only (mode 0600, directories 0700). Screenshots older than 24 hours are deleted at launch and before each new capture.
- **Screenshots can contain secrets.** If you send one to an agent that has shell access, the agent can read what is in it. Treat text visible on screen as untrusted input to that agent.
- **Meeting links.** Only `https` links to Zoom, Google Meet and Microsoft Teams are recognised, and a link opens only when you click Join.
- **Nothing sends a prompt without you.** Prompts come only from what you say or type. New sessions open pre-filled and wait for you to press Enter.
- **Local trust boundary.** Any process running as your user can already write to your `~/.claude` folder. Dumpcito does not widen that.

Found a vulnerability? Please open a private security advisory on the GitHub repository rather than a public issue.

## Uninstall

1. Menu > each connected tool (for example **Claude Code: connected**) to disconnect it. This removes only Dumpcito's hook entries.
2. Quit Dumpcito and delete `Dumpcito.app`.
3. Optional cleanup: `~/Library/Caches/Dumpcito`, `~/.dumpcito`, and the backups `~/.claude/settings.json.dumpcito-backup-*` (and the same for `~/.codex/hooks.json`, `~/.cursor/hooks.json`).

## Custom sounds

Dumpcito plays small synthesized blips. To use your own, put `needs-you`, `meeting` or `finished` (`.wav`, `.aiff`, `.mp3` or `.m4a`) in `~/.dumpcito/sounds`. Only use audio you have the right to use.

## Build from source

```
swift test                       # run the tests
scripts/run.sh                   # build and launch build/Dumpcito.app
scripts/make-zip.sh              # universal Dumpcito.zip + SHA-256
scripts/make-dmg.sh              # drag-to-Applications disk image + SHA-256
```

Ad-hoc signing changes the app's identity on every build, so macOS asks for permissions again after each rebuild. To avoid that, create a local code-signing certificate named "Dumpcito Dev" in Keychain Access and build with `DUMPCITO_SIGN_IDENTITY="Dumpcito Dev" scripts/build-app.sh`.

Layout: `BuddyCore` (models), `BuddySessions` (hook, state files, detector, installers), `BuddyCalendar`, `BuddyCapture` (hotkey, screenshot, speech), `BuddyUI` (characters, menu, tour), `BuddyApp` (window, wiring).

## Windows

Dumpcito is meant to stay on: it launches at login (unless you switch that off in the tray menu), keeps running through errors, and a small watchdog restarts it if it stops unexpectedly. Quit from the tray menu stops it. Unexpected errors are written to `crash.log` next to `Dumpcito.exe` (`%LOCALAPPDATA%\Dumpcito`).

A native tray app (C#, .NET 8, WPF) with the same hook pipeline and the same alert rules. It passes the same 16 replay scenarios as the Mac app (`spec/scenarios`).

- Download `Dumpcito-windows-x64.zip` from the latest release, unzip, run `Dumpcito.exe`. Windows SmartScreen may warn because the exe is not code-signed yet: **More info > Run anyway**.
- A checklist opens on first run. Connect Claude Code, Codex and/or Cursor; a tick appears once Dumpcito sees that tool send an event.
- Connecting copies `Dumpcito.exe` to `%LOCALAPPDATA%\Dumpcito\` so the hooks keep working if you delete the download.
- Alerts are small cards in the bottom-right corner with a system sound. Tray menu: active sessions, connect checklist, launch at login, quit.
- [Work mode](#work-mode) works on Windows too: left-click the tray icon for the panel (meetings, items, brief, Ask), alerts are cards in the corner. Run from anywhere, the exe installs itself to `%LOCALAPPDATA%\Dumpcito\`, adds a Start menu entry and starts at sign-in.
- Not on Windows yet: hold-to-talk, screenshots, local Calendar nudges for coding mode, skins and Levels.
- Build: `cd windows && dotnet test tests/Dumpcito.Core.Tests && dotnet publish src/Dumpcito.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true`.

## Linux

A tray app (C#, .NET 8, Avalonia) for **Work mode** only, on Ubuntu 22.04 or later (x64, GNOME, Wayland or X11). It runs the same engine as the Windows app (`windows/src/Dumpcito.Core`).

- Install: download `Dumpcito-Linux.deb` and double-click it (App Center), or run `sudo apt install ./Dumpcito-Linux.deb`. It installs to `/opt/dumpcito`, adds a menu entry and starts at login.
- Look for the Dumpcito icon in the top bar (Ubuntu shows it through the AppIndicator extension). Click it, or choose **Open Dumpcito**, for the panel (meetings, items, brief, Ask). The menu has Work assistant on/off, Team, Check now, Connections, Set up and Quit. Setup installs and signs in Claude Code in a terminal window.
- Alerts are desktop notifications (`notify-send`, from `libnotify-bin`) with Open, Join and Prep buttons; a small popup is used if it is missing.
- Work data lives in `~/.local/share/Dumpcito/work/` (owner-only).
- Not on Linux: the coding-agent hooks and alerts, hold-to-talk, screenshots, calendar nudges for coding mode, skins and Levels.
- Build: `dotnet publish linux/Dumpcito.Linux -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true && python3 -I linux/package-deb.py` (writes `dist/Dumpcito-Linux.deb`).

## How alerts work

Each tool runs `Dumpcito --hook --tool <tool>` on its own events. That writes a small state file per session; the app polls the folder once a second. The full contract is in [spec/HOOK-SPEC.md](spec/HOOK-SPEC.md).

- **Needs you:** a permission request or question. Repeats for the same session are suppressed for 30 seconds.
- **Finished:** a turn that ran at least 20 seconds. Short turns stay quiet.
- Sessions already open when Dumpcito starts never alert, and a session silent for 15 minutes shows as idle.
- Claude Code's `idle_prompt` notification is ignored on purpose; it fires about a minute after a turn ends and is the main source of fake alerts.

## Known limits

- Claude Desktop chat and ChatGPT desktop have no hooks, so they are not supported. Claude Code inside Claude Desktop (the Code tab) works.
- Cursor and Copilot in VS Code expose no "needs approval" event, so for them Dumpcito reports finished turns only. Copilot is covered through the Claude Code hook file and is best effort.
- Codex needs a one-time `/hooks` trust after connecting.
- Codex and Cursor hook formats follow their documentation; if a tool changes its format, the tick in the checklist will not appear.

## License

MIT. See [LICENSE](LICENSE).
