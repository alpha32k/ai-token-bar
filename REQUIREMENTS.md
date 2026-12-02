# Functional and non-functional requirements

Normative baseline: DECISIONS.md. UI details in UI_DESIGN.md; provider restrictions in PROVIDERS.md and SECURITY.md. The numbers below are decision references.

## Product and lifecycle (D1–7, D19–31, D43–45)

- Public, free, MIT-licensed Windows desktop app. Target x64 Windows 10/11. No account registration for AI Token Bar. First launch is a visible, collapsed notch at top center; detect supported installed/connected providers safely and attempt permitted refresh. No mandatory welcome or setup wizard inside the app.
- Only one app instance per interactive Windows user/session. Second launch signals existing instance; if hidden, reveal and persist visible state. No duplicate tray icon or scheduler. Windows startup default enabled with informed installer checkbox; user can disable later. Later startup honors saved visibility and monitor; pin resets.
- One notch across displays. Drag horizontally, save final position; offer monitor selector including vertically arranged displays. Clamp to visible monitor; if disconnected, select primary. Respect DPI changes and screen work area while staying attached to top edge. Topmost where Windows permits; exclusive fullscreen can obscure it; do not bypass secure desktops.
- Right-click tray menu: checkable Hide notch, Settings, Exit. Left click no action. Hidden state persisted; tray Settings gives access while hidden (temporary reveal is an implementation proposal; define without changing saved hidden preference). Exit stops app and owned processes cleanly.
- Resume/network recovery triggers permitted provider refresh or passive status check; wait until usable connection and deduplicate against regular refresh. Offline retain latest valid in-memory snapshot, fade and show stale warning.

## Provider presentation and freshness (D8–18, D32–34, D64–66, D79–88)

Provider order Codex, Claude Code, Google Antigravity. Show all headers even disconnected; default disconnected section collapsed with Not connected text. Distinguish disconnected/consent needed from connected but waiting, offline/stale, loading, unsupported, and successful. Use no fictitious zero or percentage. If no valid sample display dash in expanded supported rows; no invented reset time. If failed after valid sample, preserve values in RAM, fade, display warning and last successful timestamp; replace with real fresh values on recovery. Account change or explicit disconnect clears prior account data immediately.

Remaining percentage default; used switch affects text and bar together. Calculate complementary percentage only if a validated fraction exists. Reset time modes: hover tooltip default, always under row, or hidden. Show source reset time in local time. Low quota notifications default to off. When enabled they use actual remaining percentage even when used mode is selected. The default threshold is 10%, with choices of 5/10/15/20/25%. Trigger on entry into low-quota state from valid data, deduplicate per account/provider/window until recovery or next verified window, and suppress repeats on stale data.

Section expansion independent; remember across restarts if enabled. Global and per-provider refresh. While a provider is querying its refresh icon is replaced with spinner; preserve bars. Parallel independent results; per-provider in-flight guard; 15 s query timeout. Scheduled refresh choices are 1/2/5/10/15 min, defaulting to 5 min. Refresh on opening is subject to a 10 s cooldown after success and provider limits. Graduated backoff on transient failures; planned waits 10/30/60 seconds before normal interval, honor Retry-After if longer, no retry storm or retry of permanent auth failure. Connection checks on passive providers do not force a new sample; update timestamp only on accepted real sample. Never auto-start passive CLIs or send prompts to obtain quota. Detect new providers automatically only where supported. Additional quota types require release-specific mapping.

## Settings (D5, D8–11, D18–21, D25–28, D36–42, D46–48, D67–68, D83–84)

Immediate apply and auto-save; no Save button. Settings popover stays open while pointer outside panel, closes on outside click or gear; dropdown closes first on interaction within settings. Include startup toggle, low quota notifications, threshold, remember sections, animation toggle, auto refresh, theme (Windows/dark/light), language (system/Turkish/English), remaining/used, reset display, monitor, reset notch position, provider connection management, About/update check, Exit. No fullscreen-hide toggle. No tray visibility toggle, stats/history, telemetry or local data processing switch. Provider management offers consented Statusline link and conflict-safe disconnect. About: name, actual version, developer alpha32k, MIT, official repo and issue links and update check; use verified repo slug only.

## Installation, updates and storage (D35–39, D49–60, D67–78)

Per-user offline Setup.exe, user-writable path, four-step bilingual system-theme wizard. User confirms update explicitly, loading animation only, retry and automatic rollback on failure. Stable releases only; check startup and every six hours; update indicator plus Windows notification, avoid repeated alerts. Settings stored separately from binaries in local JSON with one last-known-good backup. Local error logs only with seven-day retention; no raw data, identity or quota history. No database or telemetry. All details and acceptance gates in respective documents.

## Quality (D73–75, D89–91)

Low CPU/RAM/network/power; provisional idle CPU below 1%, RAM 50–100 MB measured rather than promised. Stop unnecessary visual work while hidden/collapsed, keep required scheduling. Minimal dependencies, graceful degradation, automated and manual tests. v1.0.0 only when all approved features work on verified supported Windows targets; no fake data outside explicit test fixtures.
