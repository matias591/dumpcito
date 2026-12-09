# Work mode spec

Work mode turns Dumpcito into a desk assistant for non-coding work (Support, Sales, Customer Success, anyone). It nudges the user about things that need them in Slack, email, calendar and Salesforce, prepares them for meetings, and answers questions using Confluence, Salesforce and the rest.

Dumpcito holds no credentials. It runs the official Claude Code CLI (`claude -p`) under the user's own Claude login, so it uses exactly the connectors the user's Claude organisation has enabled and the user has connected (claude.ai > Settings > Connectors). The apps (macOS, Windows and Linux) implement this file. The shared data lives in `spec/work/` and both apps ship and test against it, so behaviour stays identical.

Work mode is off by default and independent of the coding-agent hooks. Both can be on.

## Files in spec/work

| File | Purpose |
| --- | --- |
| `profiles.json` | Prompt templates and the five teams (support, sales, cs, ops, general). Bundled into both apps. |
| `scan.schema.json`, `prep.schema.json`, `recap.schema.json` | JSON Schemas passed to `claude --json-schema`. Bundled. |
| `tool-guard-cases.json` | Expected guard decisions. Both test suites must pass every case. |
| `render-cases.json` | Expected rendered prompts. Both test suites must match byte for byte. |
| `alert-cases.json` | Alert scenarios. |
| `schedule-cases.json` | Active hours, backoff and meeting timing cases, and the Friday recap cases (`recap`: when it is due, ISO week keys, week start, visibility, text cleaning, `openItems`). |

A user override at `<data>/work/profiles.json` replaces the bundled `profiles.json` when it parses and has `version` 1.

## Paths

`<data>` is `~/Library/Application Support/Dumpcito` on macOS, `%LOCALAPPDATA%\Dumpcito` on Windows and `~/.local/share/Dumpcito` on Linux. Directories 0700, files 0600 on macOS and Linux.

- `<data>/work/run/`: empty working directory for every Claude run (so no project files, CLAUDE.md or settings are picked up).
- `<data>/work/guard-read.json`, `<data>/work/guard-draft.json`: guard settings, rewritten at every app launch with the current executable path.
- `<data>/work/settings.json`: user settings (below).
- `<data>/work/state.json`: seen ids, latest items, meetings, preps, brief, recap (text, ISO week key, time made, last attempt), connector status, timestamps, failure count.
- `<data>/work/work.log`: last 300 lines, one per run: time, kind, model, duration, ok or error, denial count. Never prompt or answer content.

## Settings

```json
{ "enabled": false, "team": "general", "intervalMinutes": 15, "activeDays": [1,2,3,4,5],
  "startHour": 8, "endHour": 19, "prepLeadMinutes": 20, "meetingNudgeMinutes": 5,
  "models": { "scan": "haiku", "prep": "sonnet", "ask": "sonnet", "recap": "sonnet" } }
```

`intervalMinutes` is one of 10, 15, 30, 60. `activeDays` uses ISO weekdays (1 = Monday). Every run counts against the user's Claude plan, which is why scans use Haiku and run only in active hours.

## Finding Claude

Look in order and use the first executable that exists:

- macOS: `~/.local/bin/claude`, `/opt/homebrew/bin/claude`, `/usr/local/bin/claude`, `~/.claude/local/claude`, then `/bin/zsh -lc 'command -v claude'`.
- Windows: `%USERPROFILE%\.local\bin\claude.exe`, `%LOCALAPPDATA%\Microsoft\WinGet\Links\claude.exe`, `%LOCALAPPDATA%\Programs\claude\claude.exe`, then `where.exe claude`.
- Linux: `~/.local/bin/claude`, `/usr/local/bin/claude`, `/usr/bin/claude`, then `sh -lc 'command -v claude'`.

Signed in: `claude auth status --json` exits 0 and has `"loggedIn": true` and `"authMethod": "claude.ai"`. Show `email` and `orgName` so the user can confirm it is the company account. Warn (do not block) when `subscriptionType` is not `team` or `enterprise`.

Install and sign-in open a visible terminal so the user sees what runs:

- macOS: write `<data>/work/run/install-claude.command` (or `sign-in.command`) containing `#!/bin/zsh` plus the command, chmod 700, then `open` it (Terminal runs it; no Automation permission needed). Install: `curl -fsSL https://claude.ai/install.sh | bash`. Sign in: `"<claude path>" auth login --claudeai`.
- Windows: start `powershell.exe -NoExit -NoProfile -ExecutionPolicy Bypass -Command <cmd>` with `UseShellExecute = true`. Install: `irm https://claude.ai/install.ps1 | iex`. Sign in: `& '<claude path>' auth login --claudeai`.
- Linux: open a visible terminal, trying `gnome-terminal -- bash -c '<cmd>; echo; read -p "Press Enter to close"'`, then `x-terminal-emulator -e bash -c ...`, then `xterm -e bash -c ...`. Install: `curl -fsSL https://claude.ai/install.sh | bash`. Sign in: `'<claude path>' auth login --claudeai`.

Afterwards poll every 3 s (up to 10 min) for the binary, then for the signed-in state.

## Running Claude

Every run is one process, no shell:

```
<claude> -p --model <model> --setting-sources project --settings <guard file>
         --permission-prompts none --output-format stream-json --verbose
         [--json-schema <schema JSON, compact, one argument>] [--resume <session id>]
```

- The prompt goes to **stdin** (UTF-8), then stdin is closed. Never put the prompt in argv.
- Working directory: `<data>/work/run/`.
- Environment: inherit, but remove `ANTHROPIC_API_KEY`, `ANTHROPIC_AUTH_TOKEN`, `CLAUDE_CODE_OAUTH_TOKEN`, `CLAUDE_CODE_USE_BEDROCK`, `CLAUDE_CODE_USE_VERTEX`, `CLAUDE_CODE_USE_FOUNDRY`. Any of these silently drops the claude.ai connectors.
- Never pass `--bare` (it disables connectors). Do not pass `--tools`: it hides the connector tools from tool search.
- Timeouts: scan 240 s, prep 300 s, ask 300 s, recap 300 s. On timeout kill the process tree; the run failed.
- One scan, prep or recap at a time (queue). An Ask may run alongside.
- Guard file: scan, prep and recap use `guard-read.json`, ask uses `guard-draft.json`.

Output is one JSON object per line. Use:

- `{"type":"system","subtype":"init", "mcp_servers":[{"name","status"}], ...}`: connector status (below).
- `{"type":"assistant", "message":{"content":[{"type":"tool_use","name":...}]}}`: optional progress ("Looking in Salesforce…"), from the tool name's server part.
- The last `{"type":"result", ...}`: `is_error`, `subtype`, `session_id`, `result` (text), `structured_output` (object when `--json-schema` was given), `permission_denials`, `duration_ms`.

A run succeeds when the process exits 0 and the result has `is_error: false`. With a schema, `structured_output` must also be present; if it is missing, try to parse `result` as JSON before failing.

## Tool guard

Guard settings file (`mode` is `read` or `draft`; `command` is the absolute path of the running Dumpcito executable, forward slashes are fine on Windows):

```json
{"hooks":{"PreToolUse":[{"matcher":"*","hooks":[{"type":"command","command":"<exe>","args":["--tool-guard","<mode>"],"timeout":10,"onFailure":"block"}]}]}}
```

`args` makes Claude Code start the executable directly, with no shell, so paths with spaces work on both platforms. `onFailure: block` plus `--permission-prompts none` means a broken guard blocks tools rather than allowing them.

`Dumpcito --tool-guard <mode>` reads the hook JSON from stdin, takes `tool_name`, and prints exactly one line, then exits 0:

```json
{"hookSpecificOutput":{"hookEventName":"PreToolUse","permissionDecision":"allow","permissionDecisionReason":"Dumpcito work mode: read-only"}}
```

with `"deny"` where the algorithm says so (reason `"Dumpcito work mode is read-only. Drafts are allowed only when the user asks."`). Unreadable input: deny. It must not start the UI, touch settings, or take more than ~200 ms.

Algorithm, `classify(name, mode)`:

1. `ToolSearch` and `StructuredOutput`: allow.
2. Anything not starting with `mcp__`: deny (no shell, files, web or agents).
3. `rest` = name after `mcp__`. `i` = index of the first `__` in `rest`. If `i <= 0` or nothing follows it: deny. `server` = `rest[0..i)`, `tool` = `rest[i+2..]`.
4. `tokens(s)`: split on every run of characters outside `[A-Za-z0-9]`; inside each piece, split between a lowercase letter or digit and a following uppercase letter; lowercase everything; drop empties. `T = tokens(tool)`, `S = set(tokens(server))`. If `T` is empty: deny.
5. Pipeline Buddy exception (checked on the raw tool tokens, before step 6). If `tokens(server)` is exactly `claude, ai, pipeline, buddy` (the org's custom claude.ai connector "Pipeline Buddy", tool names `mcp__claude_ai_Pipeline_Buddy__<tool>`): `T` = `find, my, opportunities` is allowed in both modes; `T` = `propose, update` is allowed only in `draft` mode (denied in `read`). `propose_update` is safe by design: it writes nothing, it queues a change and the user must tap Save in a Slack message. Any other server, however similar (`claude_ai_Pipeline_Buddy_2`, `pipeline_buddy`, `claude_ai_Evil`), gets no exception, so its `propose_update` is denied by step 8 like any other write. Other Pipeline Buddy tool names fall through to the normal steps.
5b. Ops Portal exception (also before step 6). If `tokens(server)` is exactly `claude, ai, ops, portal` (the org's custom claude.ai connector "Ops Portal", tool names `mcp__claude_ai_Ops_Portal__<tool>`) and `T` = `production, overview`, allow in both modes. This is the one read-only Ops Portal tool the verb list does not cover. The other read tools (`list_orders`, `list_seapod_builds`, `list_rma_requests`, `list_sync_issues`, `get_order`, `get_seapod_build`, `whoami`) pass the normal steps (10), and any write-looking name on that server is denied by step 9 as everywhere else. Any other server, however similar (`claude_ai_Ops_Portal_2`, `ops_portal`, `claude_ai_Ops`), gets no exception, so its `production_overview` is denied by step 11.
6. If `T` has more than one token and `T[0]` is in `S`, drop `T[0]` (`slack_read_channel` on server `claude_ai_Slack` becomes `read, channel`).
7. Only in `draft` mode, if `T` contains `draft` or `drafts`: deny if `T` contains any of `delete remove trash discard`; deny if `T` contains `send` unless `T` ends with `message, draft`; otherwise allow.
8. If `T` is exactly `execute, read`: allow.
9. If any token is in WRITE: deny. WRITE = `create update delete remove send post insert upsert edit write modify move copy share trash archive publish transition assign invite cancel approve reject submit mark unmark apply upload respond reply forward merge trigger execute import restore rename grant revoke pay transfer refund untrash`.
10. If `T[0]` starts with any of `get list search read find query fetch describe lookup download soql sosl suggest whoami discover count view`: allow.
11. Deny.

Unknown verbs are denied on purpose. `tool-guard-cases.json` is the test vector.

Prompt injection: messages and emails Claude reads are untrusted. The guard is what keeps a malicious message from making Claude send, post or change anything; prompts never grant more.

## Prompts

`render(templateName, team, vars)`:

1. Take `templates[templateName]` from `profiles.json`.
2. Replace `{{teamScan}}`, `{{teamPrep}}`, `{{teamPhone}}`, `{{teamAsk}}` and `{{teamRecap}}` with the team's `scan`, `prep`, `phone`, `ask` and `recap` strings (`ask` and `recap` are optional and empty for teams that have none; `{{teamAsk}}` sits directly after the draft sentence in the `ask` template, so an empty value leaves the prompt unchanged).
3. One left-to-right pass replacing every `{{name}}` (`name` = ASCII letters only) with `vars[name]`, or with an empty string when missing. `teamName` defaults to the team's `name`. Replacement values are never scanned again, so a user question containing `{{now}}` stays literal.

Variables: `now` and `since` and `until` and `start` and `weekStart` are ISO 8601 with the local UTC offset, seconds precision (`2026-12-01T09:00:00+02:00`). `timezone` is the IANA id (macOS `TimeZone.current.identifier`; Windows `TimeZoneInfo.Local` converted with `TimeZoneInfo.TryConvertWindowsIdToIanaId`, falling back to the Windows id). `render-cases.json` is the test vector.

## Scan

Runs when work mode is enabled, Claude is found and signed in, the time is active, and the scan is due.

- Active: local ISO weekday in `activeDays` and `startHour <= hour < endHour`.
- Due: no previous attempt, or minutes since the last attempt >= `min(60, intervalMinutes * 2^failures)`, where `failures` counts consecutive failed scans (reset on success). "Check now" ignores both rules.
- Also run once shortly after launch and after wake from sleep, if active and due.
- Vars: `now`; `since` = last successful scan time, or `now - 24 h` when there is none, never earlier than `now - 24 h`; `until` = `now + 12 h`; `briefInstruction` = template `briefOn` if no brief has been made on today's local date yet, else `briefOff`.
- Model `models.scan`, schema `scan.schema.json`, guard `read`.
- On success: store `items` (replacing the previous list), `meetings`, `brief` (when non-empty, with today's date), `unavailable`, the time; then apply the alert rules.

## Alerts

The store keeps `seen: { id: lastSeen }`.

1. Prune ids whose `lastSeen` is more than 14 days before `now`.
2. New alertable items: `urgency` high or normal, id not in `seen`. Order high first, then normal, keeping the scan's order within each.
3. Set `seen[id] = now` for every item in the scan (any urgency).
4. On the first scan ever processed: if there are new alertable items, show one digest ("N things for you"), never single alerts.
5. Otherwise up to 3 new alertable items alert one by one; more than 3 become one digest.
6. Low items never alert; they only show in the list.

`alert-cases.json` is the test vector. An item alert shows the title, `from · source`, the detail if room, and **Open** (opens `url` only if it is `https://`) and dismiss. High urgency uses the amber "needs you" look; normal uses the neutral look. A new non-empty brief shows a "Morning brief" alert that opens the brief.

On Linux an alert is a desktop notification through `notify-send --app-name=Dumpcito` (urgency `critical` for high, `normal` otherwise), with `--action=<id>=<Label> --wait` for **Open**, **Join** and **Prep**; the chosen action id is read from stdout, and an https `url` is opened with `xdg-open`. When `notify-send` is missing, a small popup card in the bottom-right corner is shown instead.

## Meetings

From the latest scan. Times that do not parse are dropped. Checked every 30 s locally (no Claude call), with `m` = minutes until start:

- Nudge once per meeting id when `0 < m <= meetingNudgeMinutes`: title, time, **Join** (only an `https` `joinUrl`) and **Prep** when a prep exists.
- Prep once per meeting id (attempted once, even if it fails) when `0 < m <= prepLeadMinutes` and (`external` is true or `attendees.length >= 2`). Template `prep`, vars `now`, `timezone`, `start`, `title`, `meetingId`, `attendees` (joined with ", "). Model `models.prep`, schema `prep.schema.json`, guard `read`. Store `{brief, links}` by meeting id. When ready, show a "Prep ready" alert for that meeting.
- `schedule-cases.json` (`meetings`) is the test vector.

On macOS the connector meetings feed the existing meeting banner in work mode, replacing the local Calendar source so there are no duplicate banners.

## Friday recap

One extra read-only run per week that writes "what I handled this week".

- Constants: weekday Friday (ISO 5), hour 16, retry spacing 60 min, visible 72 h, 12 lines, 20 open items.
- Due (`RecapSchedule.isDue`) when all hold: work mode is enabled; the local time is Friday and `hour >= 16` (any time to midnight; a missed Friday is not made up on the weekend; `activeDays` and `endHour` are ignored); `state.recapWeek` is not the ISO week key of the local date (`YYYY-Www`, ISO 8601 week-year, e.g. `2027-01-01` is `2026-W53`); the last successful scan (`lastSuccess`) falls in the same ISO week, so at least one check ran that week; and the last recap attempt is none or at least 60 minutes ago (a run that fails or writes nothing retries after an hour, on Friday only). `lastSuccess` and the other stored instants are converted into the current local zone before taking the week or hour. `schedule-cases.json` (`recap.due`, `recap.weekKey`) is the test vector, with the local offset given per case so zones and DST are covered.
- Checked in the same 30 s tick as scans, and only when Claude is found and signed in. It waits for any running scan or prep (one at a time) and re-checks that it is still due once it has the turn, so it never runs twice.
- Template `recap`, vars `now`, `timezone`, `weekStart` (Monday 00:00 of the local ISO week, ISO 8601 with offset) and `openItems` (`- <title>` plus ` (<from>)` when `from` is not empty, one line per stored item, the first 20, or `(none)`), plus the team's `recap` focus. Model `models.recap`, schema `recap.schema.json` (`{ "recap": string }`), guard `read`.
- The attempt time is stored when the run starts. On success the text is cleaned (trim each line, drop blank lines, keep the first 12; an empty result counts as a failed run) and stored as `recap`, with `recapWeek` = the week key of the local date and `recapAt` = now. Nothing is stored on failure, so the previous recap and the weekly rule are unchanged.
- The recap is visible while `0 <= now - recapAt <= 72 h` (Friday evening through Monday evening; `recap.visible` cases). A profiles override without a `recap` template simply never runs a recap.
- When ready it shows a neutral card titled "Friday recap" with the first line and **Open**. **Open** shows the text in the panel's brief area, in place of the morning brief, under the heading "FRIDAY RECAP". macOS: mood `workRecap(text)`, `BuddyModel.workRecap` (text while visible, else empty) and `workRecapOpen`. Windows and Linux: `WorkState.Recap` / `RecapAt` (use `RecapSchedule.IsVisible(state, now)`) and `WorkHost.RecapRequested` (true when the card's Open or `ShowPanel(recap: true)` opened the panel).
- Clear work data deletes it with the rest of `state.json`.

## Ask

The user types (or, on macOS, says) a question. Render template `ask` with `now`, `timezone`, `question`. Model `models.ask`, guard `draft`, no schema. Show progress while it runs and the `result` text when done, with **Copy**, **Follow up** and dismiss. A follow-up sends only the new text with `--resume <session_id>` of the previous answer. Links in the answer open only when `https://`.

## Connector status

From the `init` event of every run, keep the latest status per server name. A server seen as `connected` in any run in the last 24 hours counts as connected. Map servers to the seven sources by case-insensitive name match:

| Source | Matches |
| --- | --- |
| Slack | `slack` |
| Email | `gmail`, `outlook`, `microsoft 365` |
| Calendar | `calendar`, `microsoft 365` |
| Confluence | `atlassian`, `confluence` |
| Salesforce | `salesforce` |
| Pipeline Buddy | `pipeline buddy` (underscores count as spaces) |
| Ops Portal | `ops portal` (underscores count as spaces) |

Pipeline Buddy is the org's custom connector for Sales (two tools: `find_my_opportunities` reads the user's own open opportunities; `propose_update` queues a Next Steps, Notes or Close Date change that only takes effect when the user taps Save in a Slack message). No separate settings URL is known for it, so its Connect link is the generic one below. The Sales templates prefer `find_my_opportunities` when the connector is available and fall back to Salesforce; the Sales `ask` rule (`teams[].ask`) tells Claude to say a proposed change is waiting for the Save tap in Slack.

Ops Portal is the org's custom connector for the Ops team (Seapod builds, orders, RMA requests, kits and sync issues). Its read tools are `production_overview`, `list_orders`, `get_order`, `list_seapod_builds`, `get_seapod_build`, `list_rma_requests`, `list_sync_issues` and `whoami`; the Ops templates (`teams[]` with id `ops`) name them, never ask Claude to change anything in it, and tell Claude to list "Ops Portal" in `unavailable` when it is not connected. Like Pipeline Buddy it has no separate settings URL; Connect opens the generic one below.

Each source is connected, needs sign-in (`needs-auth`), checking (`pending`) or missing. "Connect" opens `https://claude.ai/settings/connectors`. A quick check run (Haiku, prompt `Reply with OK.`, guard `read`) refreshes the status on demand and during setup.

## First-run setup

Shown on first launch when neither work mode nor any coding tool is set up, and from the menu at any time.

1. **What do you use Dumpcito for?** Coding agents (the existing tour) or Work. For Work: pick the team (Support, Sales, Customer Success, Ops, Other). The first screen of every app also has one line introducing Orcu as the mascot and a "Watch Orcu's intro" link to `https://knowledge.bizzdev.app/`.
2. **Connect Claude.** Found and signed in: show email and org. Missing: **Install Claude** (visible terminal, see above). Not signed in: **Sign in** (visible terminal). Poll until done.
3. **Your connections.** The seven sources with their status and **Connect** links; **Check again** runs the quick check.
4. **On your phone.** Text: install the Claude app (App Store or Google Play) and sign in with the same work account; the same connections work there. For a morning brief on the phone, create a scheduled task in the Claude app (Cowork) with the prompt below, weekdays at 08:00; Claude notifies the phone when it runs. **Copy prompt** copies `render("phoneBrief", team, {})`.
5. **Done.** Enables work mode and runs the first scan (which shows at most one digest).

## Privacy

Work mode sends prompts through Claude Code to Anthropic and reads the user's connected tools as the user. It stores item titles, details and links, meeting titles and attendees, briefs, the Friday recap and preps in `<data>/work/state.json` (owner-only) and deletes preps for meetings that ended more than a day ago. It never stores tokens. Turning work mode off stops all runs; **Clear work data** deletes `state.json` and `work.log`.
