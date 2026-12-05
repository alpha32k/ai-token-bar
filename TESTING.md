# Testing and release gates

Record results against real builds. Use synthetic redacted fixtures, deterministic time, isolated temporary paths and fake update repos/keys. Never expose real signing keys, provider credentials, or customer data. Test automation and manual checks are both mandatory.

## Phase 1 foundation evidence

Verified 2026-12-02 with the isolated Microsoft .NET SDK 10.0.404, Windows Desktop Runtime 10.0.15 and local Windows 10 Pro 22H2 x64 build 19045.6466. This host provides experimental compatibility evidence for the foundation. The official Windows 10 LTSC and Windows 11 matrix remains pending. Visual and DPI checks begin with the interactive notch in Phase 2.

| Check | Recorded result |
|---|---|
| `dotnet build AITokenBar.slnx -c Release --no-incremental` | Exit 0, 0 warnings, 0 errors. |
| `dotnet run --project tests/AITokenBar.Foundation.Tests -c Release --no-build` | 22/22 passed. Covers defaults, settings validation and recovery, concurrent and reentrant saves, cancellation, locale selection, quota validation, stale data, account generation, refresh sequencing and passive samples. |
| `dotnet publish src/AITokenBar.App/AITokenBar.App.csproj -c Release -r win-x64 --self-contained true -p:RuntimeFrameworkVersion=10.0.15 -o artifacts/foundation/win-x64` | Exit 0. Restored Microsoft runtime packs before publication to the local output folder. Verified bundled CLR, Windows Desktop 10.0.15 and the Turkish resource assembly. |
| Launch and wait for `AITokenBar.exe` in the framework-dependent and self-contained outputs | Both exited with code 0 within a ten-second timeout. The real settings directory was absent before and after each run. |
| `dotnet list AITokenBar.slnx package --include-transitive --no-restore` and production source inspection | Framework dependencies only. Production startup uses local preferences and resources. The synthetic provider is compiled only by the test project. |

Independent code review identified and regression tests reproduced two ordering defects. The final run verifies that a reentrant settings edit saves the latest value and an expired refresh cannot complete a newer refresh.

## Phase 2 GUI evidence

Verified 2026-12-02 with .NET SDK 10.0.404 and Desktop Runtime 10.0.15 on Windows 10 Pro 22H2 x64 build 19045.6466. The local WPF corpus ran at 100% DPI and provides experimental compatibility evidence.

| Check | Recorded result |
|---|---|
| `dotnet build AITokenBar.slnx -c Release --no-incremental` | Exit 0, 0 warnings, 0 errors. |
| `dotnet run --project tests/AITokenBar.Foundation.Tests -c Release --no-build` | 43/43 test cases passed. The suite covers the Phase 1 baseline, hover timings, pin and hidden states, display geometry, current-user/session activation, preference autosave, quota presentation, the five WPF reference states and popup reanchoring. |
| WPF visual comparison | Captured the closed notch, expanded panel, settings overlay, refresh picker, and theme picker in English and Turkish with both light and dark themes. Two additional Turkish dark captures show the eight synthetic quota rows and update confirmation. Inspected the closed/expanded layout, both picker layers and the synthetic quota display. |
| Independent reviews | Separate presentation and lifecycle reviews found hidden-start flash, popup anchoring and dismissal issues, keyboard-hover interaction, close reentrancy, and quota presentation issues. Corrections were checked against the automated suite. |
| Self-contained win-x64 preview and duplicate launch | Published locally to `artifacts/phase2/win-x64` with bundled Windows Desktop Runtime 10.0.15 and version 0.1.0-alpha.2. The first process remained responsive in the interactive session, the second exited with code 0, and one process remained for maintainer review. |

The visual cases use temporary settings and test-only samples. Setting `AITOKENBAR_PHASE2_CAPTURE` to a local output directory saves the 22 WPF captures. The desktop capture tool could not target the compact tool window, so the reference comparison used WPF-rendered captures. Physical drag/hover, tray input and full keyboard navigation remain maintainer review items on the local host. Physical mixed-DPI, display removal and fullscreen behavior and the official Windows matrix remain pending.

Provider marks remain gated by verified usage permissions. Live provider, Windows startup registration and update operations are exercised in their implementation phases.

## Phase 2 re-audit evidence

Compared the preview again with UI_DESIGN.md, DECISIONS.md and the Windows lifecycle and privacy requirements on 2026-12-02. Independent reviews covered window input, lifecycle, and presentation. A focused follow-up review found and the implementation removed a race that could reopen settings during layout after an outside dismissal. The tests caught a WPF language conversion error and a crash when the update spinner was removed.

| Check | Recorded result |
|---|---|
| `dotnet build AITokenBar.slnx -c Release --no-incremental --no-restore` | Exit 0 with 0 warnings and 0 errors under SDK 10.0.404. |
| `dotnet run --project tests/AITokenBar.Foundation.Tests -c Release --no-build` | 48/48 passed on the local Windows 10 Pro 22H2 x64 host. Test cases include monitor and position persistence, settings save completion at app exit, unavailable and unknown quotas, supported refresh actions, and remembered expansion through temporary unavailability. |
| WPF and visual checks | 22 local captures. Rechecked the five reference states in both languages and themes. The WPF test also checks two-step Escape, overlay anchor and dismissal, screen reader entry for the collapsed notch, reset-time accessibility and stable layout, About link targets, individual refresh and stale bars, and synthetic consent, updating and retry states. |
| Self-contained preview launch | win-x64 version 0.1.0-alpha.3 with bundled Windows Desktop 10.0.15 started in the interactive Windows session. The duplicate launch exited with code 0 and one responsive preview process remained open for manual review. |

The re-audit uses temporary settings and synthetic quota data in tests. The local result is experimental compatibility on Windows 10 Pro 22H2. The maintainer approved the Phase 2 GUI before Phase 3 development. Physical mouse and keyboard input, tray behavior, mixed DPI, display removal, fullscreen and the official Windows matrix remain separate manual checks.

## Phase 3 offline evidence

Verified 2026-12-02 with the isolated .NET SDK 10.0.404 on Windows 10 Pro 22H2 x64 build 19045.6466. This is experimental local Windows compatibility evidence. The official Windows matrix and live quotas remain unverified.

| Check | Recorded result |
|---|---|
| `dotnet build AITokenBar.slnx -c Release --no-restore` | Exit 0, 0 warnings, 0 errors. |
| `dotnet run --project tests/AITokenBar.Foundation.Tests -c Release --no-build` | 66/66 passed. Includes 11 offline contract cases and seven Windows IPC cases with synthetic payloads. |
| Codex | Authenticode valid (OpenAI OpCo, LLC). Installed CLI reports `0.173.0-alpha.4.1`. App Server help lists stdio, and the schema generation command emitted the account rate-limit response and account-updated notification schemas. Four provider-specific fixture cases passed. No account RPC was sent. |
| Claude Code | No CLI found on PATH or in the documented native installation location checked. Three provider-specific fixture cases passed. No live callback or quota tested. |
| Antigravity | CLI discovery found a Google LLC signed executable. Its file metadata did not establish a usable version. Three provider-specific fixture cases passed. No live callback or quota tested. |
| Shared guards and IPC | Strict payload/UTF-8 validation, known mapped fields, version and size rejection, provider mismatch, two separate local channels, cancellation, receive-time clock and listener reuse after a silent client. |
| Independent review | Separate Codex, Statusline validation and Windows transport reviews identified schema/type, malformed Unicode, clock, frame and connection-lifecycle issues. These were corrected and exercised by the suite. |

No account data, real provider configuration, or model calls were used. See [provider gates](PROVIDERS.md#phase-3-verification-status) for the outstanding live tests.

### Phase 3 provider recheck

On 2026-12-04, the signed Codex executable reported `0.173.0-alpha.4.1` through its version command. Windows signature verification also found a signed Google executable for Antigravity. Product file metadata did not establish its installed version. Claude Code was absent from PATH. No live account or quota requests were made.

The existing `continuation-final` Release test build ran with the installed .NET 10 runtime and passed 124/124 cases, including synthetic Codex stdio and account invalidation, Claude Code quota parsing, and Antigravity bucket mapping. This was a rerun of an existing build. Live GUI acceptance remains pending for each provider.

An independent review checked the Codex documentation and upstream App Server README. It found no documented guarantee that a running stdio client receives invalidation after an external account switch within the same authentication mode and plan. The Codex live gate remains open.

### Passive provider runtime verification

The settings panel shows a localized reason for each disabled provider connection. The Windows WPF reference test checks all three disabled buttons in English and Turkish, including the hover setting and UI Automation help text. Enabled synthetic Statusline actions do not show the disabled reason. The Release suite passed 129/129 on 2026-12-04.

On 2026-12-04, a Release build and 129/129 automated cases passed. Three added Windows cases cover the callback parser through real local pipes to the Claude Code and Antigravity cards, rejection across provider channels, failure isolation when a listener cannot acquire its channel, and closing one scope while the other still updates. The independent review identified that clearing the account must also stop its listener. The new disconnection case checks cancellation, removal of the old quota and rejection of late data. Only synthetic input was supplied, and production composition continues to omit unverified adapters. An open pipe and a new receipt timestamp do not establish upstream freshness or account ownership. See the [live pilot acceptance procedure](PROVIDERS.md#live-pilot-acceptance-procedure).

### Codex offline reconnection

On 2026-12-04 the Release solution built with the pinned .NET SDK 10.0.404 and the synthetic suite passed 126/126. Reconnection coverage includes startup with polling disabled, immediate removal of the previous snapshot, cancellation and rejection of a late result, and suppression of polling while disconnected across network changes. The protocol fixtures distinguish the initial managed routing notification from account changes, malformed or duplicate notifications, and other authentication modes. No live provider process or account was needed for these checks.

### Provider connection handler verification

On 2026-12-05, the Windows Release build and 140/140 automated cases passed. The new cases cover consent, account invalidation after a refresh deadline, closing a native stdio fixture on cancellation, provider-specific settings plans, ownership conflicts and channel rotation. The Windows shell fixture uses the generated plans with the real bridge through Git Bash, PowerShell and Command Prompt. No provider account was used and no provider settings or real quota values were read or written. Live qualification remains open.

### Phase 3 installation and Windows IPC follow-up

On the same experimental Windows host, a metadata-only recheck found valid OpenAI and Google signatures for the Codex and Antigravity executables. Claude Code was absent from PATH and the native, WinGet, and npm installation locations checked. No provider process was started.

The isolated Release build using `--artifacts-path artifacts/phase3-runtime-verify` had 0 warnings and 0 errors. The suite run against that output passed 69/69 cases. Three new cases use only empty or invalid local pipe traffic to cover overlapping receive attempts, cancelling a connected read, and recovery from a client that closes before accept. The review reproduced the connection failures and checked first-instance ownership and the same-user DACL. Live quota and GUI evidence remains pending for all three providers.

### Independent Phase 3–6 checks

On 2026-12-03 the experimental Windows host built Release with `--artifacts-path artifacts/phase-independent` using .NET SDK 10.0.404. The build had 0 warnings and 0 errors. The full executable suite passed 105/105 cases.

| Phase | Evidence |
|---|---|
| 3 | Synthetic Codex JSONL handshake and read, malformed response and request-scope checks. Synthetic Statusline stdin, channel rotation, bounded input, receive pacing and consent/ownership transform checks. The built callback also exited with code 0 and empty stdout/stderr when stdin stayed open. Live provider settings, account data and model calls were outside this run. |
| 4 | Thirteen runtime tests cover independent refresh, single-flight, 15-second timeout, hover and interval scheduling, cancellation and shutdown, retry and reconnect, account generation, passive behavior, and low-quota notification deduplication. Local error log tests cover the seven-day retention boundary, file scope and daily size limit. |
| 5 | `pwsh -NoProfile -File installer/Test-Package.ps1` passed 9/9 cases. A self-contained .NET Desktop 10.0.15 app publish was staged with 476 explicit file entries and the corresponding SHA-256 checks. Inno Setup compilation and interactive installation are pending. |
| 6 | Thirteen offline cases cover stable release selection, exact manifest and asset validation, replay and altered-asset rejection, cancellation, health-before-commit and rollback/recovery decisions. Signature tests use in-memory test keys. |

### Windows validation follow-up

The experimental Windows 10 Pro 22H2 host built the Release solution using .NET SDK 10.0.404 with 0 warnings and 0 errors. The automated suite passed 122/122 with the installed Git Bash branch enabled. The shell test starts the actual bridge on synthetic stdin and checks quiet exit and normalized receipt. Four runtime tests exercise queued UI delivery, localized alert content, resume/reconnect deduplication and shutdown. Eleven update recovery tests exercise signed test archives in temporary roots, including simulated startup failure, concurrent recovery, a changed rollback copy and interrupted activation. Actual provider data, OS sleep/wake, notification display, and activation of an installed update are pending.

| Measurement | Experimental Windows result |
|---|---|
| Process start to first visible collapsed notch | 941 ms, one launch with the top-edge 120 × 24 notch reported by Windows UI Automation |
| Collapsed idle | 15.22 s, 0.0% of one logical processor, 106.31 MiB mean working set, 53.72 MiB mean private bytes, handles 629 → 626 |
| Expanded panel | 10.16 s after opening via Windows UI Automation, 4.0% of one logical processor, 123.99 MiB mean working set, 63.47 MiB mean private bytes, handles 662 → 657 |
| Network and exit | One idle endpoint sample returned zero TCP endpoints. The measured process exited with code 0. |

Memory was sampled every 500 ms. Collapsed idle met the CPU target in this run, while its working set exceeded the 100 MiB reference ceiling and private bytes were within the reference range. The app ran without live provider activity. Extended measurements and supported Windows builds remain pending.

The verified Pyrsys B.V. portable Inno Setup compiler reported 7.1.1. The x64 prototype compiled locally. The temporary-path silent Turkish install and uninstall both exited with code 0. A second run in English used a freshly compiled setup from the current self-contained application and matched the installed application DLL against its published SHA-256. Both runs confirmed the bundled runtime, application files, per-user uninstall registration and both default shortcuts, then verified removal of those entries. The current local Setup SHA-256 is `9575200c7c3fcb84fa73726677f7c2571b7af373f85c6a02014abedbe38cb2dd`. These tests ran on the existing Windows host. Clean offline installation without a preinstalled runtime, the interactive wizard, the removal-choice matrix and installed update activation remain pending.

### December 4 validation

- Release built with 0 warnings and 0 errors. Foundation passed 123/123 with Git Bash enabled and installer packaging passed 9/9. The visual regression checks cover the settings panel loading on first open, then its existing keyboard, overlay, language and theme behavior.
- The independent updater process test passed four checks using temporary signed Windows executables. It verified startup and health-based commit, crash recovery with verified previous process startup, durable retry suppression, and timeout cleanup before rollback. The dedicated executable used for these scenarios is a test harness. Production updater activation and installed WPF application recovery remain open.
- The signing tool passed an encrypted in-memory key round trip, signature and asset verification, and tamper rejection. It declined key output inside the checkout. An unsigned manifest assembly check confirmed stable version enforcement, refusal to overwrite an existing manifest, and cleanup of the temporary file. The workflow was exercised locally with an isolated stable packaging run. Hosted results require a GitHub workflow run.
- Windows reported `NotifyIcon.BalloonTipShown` for a synthetic notification through the application tray class in the interactive desktop. The host reports S0 Modern Standby and hibernation. Physical sleep/resume and subsequent refresh on a live authorized connection remain open.
- The first hosted Windows CI run rejected the Statusline pipe through .NET's token default-owner comparison. The client now verifies the same account SID used by the server's protected DACL. A regression test checks the owner and access rule on a Windows pipe handle. [Microsoft .NET pipe client source](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.IO.Pipes/src/System/IO/Pipes/NamedPipeClientStream.Windows.cs#L185)
- An instrumented Turkish installer used workspace-owned paths for files, shortcuts and preferences. The installed payload matched 476 expected files. Uninstall refused an altered owned file and a running instance, then removed the restored fixture files and shortcuts while preserving the unrelated sentinel and synthetic preferences. The current Setup built with the authenticated Inno compiler and its English Welcome, Options, Installing and Complete screens were all observed via UI Automation. UI Automation exposed the launch checkbox but did not support toggling it. The probe exited before Finish and separately confirmed removal of its per-user registration and links. Setup preparation used cached .NET Desktop 10.0.15 packs. The clean offline image without an installed .NET runtime, both interactive removal choices, and the official Windows support matrix remain open.

#### Remaining manual Windows verification

On 2026-12-04 the maintainer manually confirmed that AI Token Bar worked after the sleep/wake attempt without relaunching and that the notch retained its position and the panel opened. Windows UI Automation confirmed the same responsive process and the same 120 × 24 notch bounds on the experimental Windows 10 Pro 22H2 host. The Windows System log recorded Kernel-Power events 506 and 507 with approximately 1.35 seconds of screen-off time, `SleepEntered=false` and zero sleep duration. No new matching sleep/wake event was found after the second baseline. The manual application observation passed. The actual Windows sleep transition and the provider refresh after resume remain unverified. [Windows Modern Standby states](https://learn.microsoft.com/en-us/windows-hardware/design/device-experiences/modern-standby-states)

The maintainer deferred Windows 11 compatibility and the clean offline installation to final verification. Both remain open. On a supported Windows test machine, run the four-page installer in a clean offline Windows profile without the .NET Desktop Runtime. At completion, verify both launch choices, then verify both preference removal choices.

#### Local installer and updater follow-up

On 2026-12-04, a non-elevated Windows 10 Pro 22H2 test exercised four shortcut combinations and both preference-removal choices with a test copy of the Inno Setup script. The test copy supplied the selections through parameters, used synthetic files and workspace-owned shortcut and preference directories, and disabled installer registration. All 4/4 cases passed. Owned files and selected shortcuts were removed, both preference files were kept or deleted according to the selection, and the unrelated file was preserved. The interactive choices and registration on the shipping installer were outside this run.

The Windows process update suite passed 4/4 with freshly built executables and signed synthetic packages. It covered a healthy update, restart of the previous version after a candidate crash, retry suppression and stopping an unresponsive candidate before rollback. The installed WPF application's end-to-end update remains open.

#### Visual Studio development

On 2026-12-04, Visual Studio Community 2026 Insiders loaded all eight solution projects on the experimental Windows 10 Pro 22H2 host. Visual Studio MSBuild built Debug and Release using the pinned .NET SDK 10.0.404 without warnings or errors. Both `NotchWindow.xaml` and `SettingsPanel.xaml` opened on the WPF design surface. In Debug, F5 started the x64 app, Break All paused it, and Stop Debugging ended the session. The shared startup profile was selected and also launched the Debug app with F5.

#### Extended idle measurement

The settings panel now initializes on first opening, and the collapsed window skips measuring the expanded panel. One 301.27 s desktop run sampled the process 150 times at roughly two-second intervals on the experimental Windows 10 Pro 22H2 host. The collapsed notch first appeared after 1,158 ms. Mean working set was 101.86 MiB, with a 110.23 MiB peak, and mean private memory was 52.20 MiB. Average process CPU was 0.078% of one logical processor. Handle counts were 622 at the first sample and 660 at the last. The test process exited with code 0. The earlier 106.31 MiB working-set result was from a shorter run, so the results are not a controlled before-and-after benchmark. This run still exceeds the 100 MiB working-set reference and does not establish an overnight resource trend.

## Automated coverage

| Area | Required cases |
|---|---|
| Quota normalization | 0/100 boundaries, fractional precision, remaining/used conversion, missing reset, NaN/infinity, negative/over-100, absent/unknown bucket, duplicate windows, malformed JSON, out-of-order sample |
| Provider isolation | Concurrent refresh, one failed/slow provider, 15 s timeout, per-provider single-flight, cancellation, no UI thread blocking |
| Scheduling | Startup, 5 min timer, 10 s hover cooldown, retry sequence 10/30/60 then normal interval, Retry-After, offline/reconnect/resume deduplication, permanent errors |
| Passive callbacks | No sample means no timestamp advance; new validated sample; disconnected; bridge absent receiver; malformed/oversized input; no model prompts |
| Account and notification | Clear previous account, reject late old sample, threshold entry/dedup/recovery, no stale alerts, safe fallback where no identity signal |
| Settings | Defaults, immediate apply, JSON round trip, invalid main recovery from backup, both invalid defaults, interrupted write, schema migration, rollback compatibility, no persistent quota values |
| IPC/configuration | Local same-user only, reject malformed message, wrong user/remote, preserve Statusline output, consent/decline, disconnect conflict, uninstall cleanup, no unrelated config changes |
| Update metadata | Stable/newer only, draft/prerelease skip, repo mismatch, malformed version, offline/rate limit, six-hour timer, repeated notification deduplication |
| Signing and updater | Valid signed manifest, tampered signature/hash/metadata, wrong key, wrong platform/version, unsafe path, substitution attempt, cancel, failed download, interrupted install, new-build crash, rollback recovery, no unsigned fallback |
| Privacy | No credentials/raw JSON/history in disk/logs, logs expire at seven days, no telemetry, no unexpected network traffic |

## Manual Windows matrix

Start the official x64 matrix with Windows 10 Enterprise LTSC 2021 or IoT Enterprise LTSC 2021 (19044) and Windows 11 25H2 (26200). Record edition, build, runtime patch and DPI and verify current servicing status. Record Windows 10 Pro 22H2 (19045) separately as experimental compatibility. Test fresh install and upgrade, normal user without elevation, clean offline VM with no .NET runtime. Include primary and secondary screens, horizontal and vertical arrangements, mixed DPI, 1080p/1440p/4K, monitor disconnect/reconnect. Test system/light/dark and both languages; system locale unsupported fallback English. Check top-edge positioning and fullscreen limitations, including exclusive fullscreen with no bypass. Test keyboard focus, readable contrast, icon accessibility and no clipping.

Verify visual states: collapsed notch (no text/logo); expanded panel; settings overlay; refresh and theme dropdown layers; drag/collapse and saved position; 50/100 ms hover delays; 100 ms animation toggle; pin session-only; outside click behavior; no panel reflow by popover; dynamic panel height and fixed width; unconnected header; stale faded bars; refresh/spinner positions; settings scroll and no resize; update icon blue, Cancel/Update, loading only, Retry. Test tray right-click toggle/settings/exit, left-click no action, hidden state persistence, second launch reveals notch. Check all settings, locale/theme changes, per-provider reset display and notification modes.

## Real provider verification (release-blocking)

With authorized test accounts and installed provider versions, validate official Codex App Server rate read without handling credentials; validate Claude Code and Antigravity CLI Statusline configuration, callback field availability and plan-dependent windows; prove no AI prompts or quota spending for monitoring. Verify actual reset time, percentage semantics and grouping against provider's own displayed values. Test missing/expired fields, closed sessions, offline/resume, unsupported version, account changes and multiple sessions. Test existing Statusline command preservation, safe decline and removal. Verify provider terms and authentication model for this third-party integration. Where official documentation does not establish a capability, do not mark it passed based on a mock.

## Installer and updater acceptance

All four installer stages, user-writable custom path, no admin rights, both languages and system theme, shortcut/startup and launch checkbox choices. Offline install, cancel/error cleanup, repeat installation, uninstall with both preference choices and provider ownership restoration. End-to-end update from a test stable version via signed release: notification, consent, loading animation, successful restart and settings retention. Simulate download error, wrong signature, corrupt package, disk full, locked files, interrupted update, new-version startup failure and rollback failure. Confirm old version restoration and honest error text. Verify updater exits after completion and no orphaned processes. Check no duplicate instances after relaunch.

## Performance and final gate

Measure idle and active CPU, working set/private memory, startup time, handles, network activity and long-running behavior; reference targets idle CPU <1% and RAM 50–100 MB, record methodology and actual values. Check no busy loops, hidden-panel animation work or persistent updater. Repeat sleep/wake and connectivity changes. If targets missed, optimize or document and obtain approval before stable release.

Release sign-off template: build/tag; tested OS/provider versions; automated results; manual checklist; security and privacy evidence; signature and rollback evidence; dependency/license review; known limitations; maintainer approval. No v1.0.0 until all planned features and required tests pass. Any unresolved critical integration or safety blocker prevents stable publication.
