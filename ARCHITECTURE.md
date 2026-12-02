# Technical architecture

## Platform and boundaries

C#, .NET 10 LTS, WPF, MVVM, and self-contained win-x64 distribution. The initial official acceptance matrix targets Windows 10 Enterprise LTSC 2021 or IoT Enterprise LTSC 2021 (19044) and Windows 11 25H2 (26200). Claims require passing the concrete edition/build tests and checking Microsoft servicing status. Windows 10 Pro 22H2 (19045) results are experimental compatibility evidence. Runtime patch level is pinned to a supported release and updated when needed. [Microsoft's runtime support matrix](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md)

Suggested solution layout (design proposal; names not mandatory except approved executables):

```text
src/
  AITokenBar.App/            WPF views, localization, tray, lifecycle
  AITokenBar.Core/           contracts, quota normalization, policies
  AITokenBar.Providers/      independent Codex, Claude, Antigravity adapters
  AITokenBar.StatuslineBridge/  small on-demand local IPC sender
  AITokenBar.Updater/        AITokenBar.Updater.exe, independent process
  AITokenBar.Setup/          per-user offline installer
 tests/                     unit and integration fixtures
```

Use MVVM: views display data and route gestures; view models expose commands and state; services own provider access, settings, scheduling, notifications, monitor positioning, connectivity, update checks and IPC. No raw provider payload in view models. Prefer dependency injection via simple composition root; no runtime plugin DLL loading. Provider modules independently implement common contracts. Phase 1 establishes App and Core plus the foundation tests.

Phase 3 currently adds the `AITokenBar.Providers` library with independent quota parsers and an offline Windows Statusline transport. The tests reference this library directly. Production composition remains disconnected pending the provider and consent gates in [PROVIDERS.md](PROVIDERS.md#phase-3-verification-status).

## Proposed internal contract

`IQuotaProvider` exposes immutable provider ID, capabilities (pull vs passive, connection management), availability check, cancellable refresh/check, and validated snapshot notification. `QuotaWindow` carries a normalized bucket/window ID, localized display key, remaining percentage (finite [0,100] or unavailable), optional reset UTC instant and source-defined window duration when available. Provider adapters must allowlist upstream mappings. `ProviderSnapshot` assigns an observation time in UTC to its immutable windows. `ProviderState` separates availability and freshness from refresh-in-flight. It tracks an account generation for pushed samples and a separate sequence for each refresh operation. Reject old generations, expired refresh responses, foreign provider samples and out-of-order observations. Parse missing windows as unavailable.

## Scheduling and concurrency

- Active provider queries run concurrently across providers, serialized within each provider. Passive adapters receive push samples; periodic and manual refresh check connection rather than create AI requests. A source update immediately dispatches validated results to UI thread independently of other sources.
- One per-provider cancellation/timeout (15 s for pull or check); use monotonic clock for intervals, UTC for timestamps. Initial launch, hover open, global/per-provider command, timer, resume and reconnect share one coordinator. Default refresh 5 min; hover triggers only if at least 10 s since last successful fetch; no duplicate work. Respect upstream limits and longer Retry-After. Manual refresh does not bypass rate limits. Offline no network retry storm.
- Transient errors: reference graduated retry delays 10/30/60 s, then normal interval; this is a bounded increasing schedule, not a mathematically exact exponential formula. Add bounded jitter as implementation convention; honor provider limits. Stop retries on permanent/auth errors, resume safe detection on changed availability or consent. Cancel retries on exit or account change. Late results from cancelled query must not override newer state.
- Stale policy: no new sample means last success unchanged; no fabricated data. Passive provider samples may not update while closed; indicate waiting/stale. Exact freshness criterion by source to verify, not a user-approved timeout. Do not infer usage from elapsed time or reset countdown. Notify on threshold crossing only from valid fresh data.

## Preferences and local files

Default binaries `%LOCALAPPDATA%\Programs\AITokenBar` or chosen writable folder. Data independent of binaries: `%LOCALAPPDATA%\AITokenBar\settings.json`, `settings.backup.json`, `logs\`. No database. Settings schema version; proposed fields: theme, language, refresh interval, quota display, reset display, lowQuotaEnabled/Threshold, rememberSections, section states, animationEnabled, selected monitor identifier, relative horizontal position, notchHidden, startupEnabled, update notification version metadata, non-sensitive connection ownership metadata. Pin and quota values never persisted. No secrets or identities in settings. Store only minimum configuration restoration metadata separately if necessary, never a full provider settings dump.

Serialize to a temporary file in the same directory and atomically replace. Retain one last-known-valid backup. Recover main from a valid backup or use defaults when both files are invalid. Phase 1 validates bounded schema-1 JSON and preserves files with unsupported newer schema versions. Preserve old settings until a new build passes startup health and add compatible migrations as schemas evolve. Synchronize writes within the process. Log sanitized error categories, local rolling retention seven days, prune at startup and periodically; no raw provider output or quota history.

## Windows integration

Single-instance coordination scoped to interactive user/session with protected mutex and IPC signal. No global cross-user data or privilege elevation. Second launch requests reveal; otherwise exits. WPF topmost non-activating hover where supported; maintain ability to interact with controls; no exclusive-fullscreen bypass. Handle monitor disconnect, DPI/display changes, resume, network change, session shutdown; dispose subscriptions, timers, owned processes and IPC. No background service, scheduled task requiring admin, or permanent updater process. Auto-start through standard per-user Windows mechanism; reflect actual registration state; installer opt-out honored.

Statusline bridge is on-demand, minimal, forwards only allowlisted quota values via local Named Pipe to same-user listener. If app isn't running, fail quickly without writing cache or altering provider output. Maintain existing Statusline behavior; see PROVIDERS.md and SECURITY.md. Separate updater is launched only after explicit confirmation and independently verifies package and transaction state. Build/measure startup, idle CPU, RAM and handle leaks; reference idle CPU <1% and RAM 50–100 MB are targets, not measured guarantees.
