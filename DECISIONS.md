# Decision register

Status: planning baseline, 2026-11-27. Decisions 1–93 are preserved below in normalized English, not verbatim quotations. The early numbering is reconstructed from the available conversation summary; 13–14 reflect the later explicit cancellation of statistics. Later decisions supersede earlier examples or proposals. Implementation notes and unresolved verification items are not additional user approvals.

| ID | Approved decision |
|---|---|
| 1 | Product name: AI Token Bar. |
| 2 | Target Windows 10 and Windows 11; verify supported builds. |
| 3 | C# and WPF. |
| 4 | Free, open-source software for everyone, not only the developer's PC. |
| 5 | Turkish and English UI; detect Windows language and allow manual selection. |
| 6 | MIT license. |
| 7 | Codex, Claude Code and Google Antigravity; extensible modular design. |
| 8 | Show remaining quota by default; allow switching to used quota. |
| 9 | Reset-time display is configurable. |
| 10 | Default reset time on bar hover; alternative always-visible or hidden modes. |
| 11 | Configurable low-quota notification, default 10%; avoid repeated alerts. |
| 12 | On failed fetch keep last successful values, fade bars, mark stale; no data means dash; recover independently. |
| 13 | Earlier statistics/history idea superseded by decision 14. |
| 14 | No statistics, history or database. Last successful quota only in RAM; default refresh every 5 min, refresh on opening; per-provider last successful update. |
| 15 | Opening refresh cooldown 10 s since successful refresh; skip in-flight requests and respect provider limits. |
| 16 | Independent provider loading indication. |
| 17 | Global refresh and per-provider refresh; per-provider icon immediately left of expansion arrow; spinner replaces active refresh icon. |
| 18 | Independent expand/collapse; remember section state across sessions, configurable. |
| 19 | One notch across monitors; horizontal dragging and settings display selector; remember monitor and position; fallback primary. |
| 20 | Hover opening delay 50 ms, closing delay 100 ms. |
| 21 | Open/close animation 100 ms, configurable off. |
| 22 | Keep visible in fullscreen where Windows permits; no fullscreen-hide setting. |
| 23 | Pin button keeps main panel open until unpinned. |
| 24 | Pin only during current session; start collapsed. |
| 25 | Settings apply immediately and save automatically. |
| 26 | Settings open keeps panel open; outside click or gear closes settings. |
| 27 | Tray right-click menu: Hide notch toggle, Settings, Exit. |
| 28 | Persist hidden-notch state. |
| 29 | Tray left click has no action. |
| 30 | Windows startup enabled by default, disclosed with checked installer option; configurable. |
| 31 | First application launch opens directly as notch, no onboarding. |
| 32 | Unconnected provider header remains; section collapsed, Not connected label. |
| 33 | Automatically detect newly available provider connections where supported. |
| 34 | New quota types require a new application release, not automatic unknown quota bars. |
| 35 | Secure one-click in-app updates via official GitHub Releases. |
| 36 | Update checks on startup and every 6 hours. |
| 37 | Windows notification, settings indicator and update icon immediately left of global refresh; icon blue when update exists; Cancel/Update confirmation. |
| 38 | Update UI uses loading animation only, not byte count/progress bar. |
| 39 | Keep existing version on update failure; warning and Retry. |
| 40 | Settings popover not user-resizable; comfortable automatic layout; no compression or change to main panel. |
| 41 | Main panel fixed width, height based on contents; not user-resizable. |
| 42 | Automatic Windows DPI scaling. |
| 43 | Single instance; second launch reveals existing notch if hidden. |
| 44 | Refresh all providers after resume when connection available. |
| 45 | Keep last good data offline; refresh automatically after reconnect. |
| 46 | Local error logs only; retention 7 days. |
| 47 | No telemetry, tracking or automatic reporting. |
| 48 | Minimal About section. |
| 49 | Distribute Setup.exe. |
| 50 | No administrator rights for installation or updates. |
| 51 | Default installation directory, user can choose another writable location. |
| 52 | Desktop shortcut optional, checked by default. |
| 53 | Launch after install optional, checked by default. |
| 54 | Uninstall asks whether to delete settings and error logs. |
| 55 | Installer detects Windows language; manual change allowed. |
| 56 | Custom modern installer matching product design. |
| 57 | Installer follows Windows theme. |
| 58 | Four installer stages: Welcome, Options, Install, Complete. |
| 59 | Fully offline installation including runtime dependencies. |
| 60 | x64 only for initial release. |
| 61 | Official access first; evaluate safe local sources without accessing credentials. |
| 62 | Independent provider modules implementing common interface. |
| 63 | MVVM. |
| 64 | Parallel independent quota operations. |
| 65 | Graduated retry/backoff on transient failures. |
| 66 | 15-second per-provider query timeout. |
| 67 | Local JSON preferences. |
| 68 | Automatic settings backup and recovery. |
| 69 | Digital signature and SHA-256 verification mandatory for updates. |
| 70 | Stable releases only for updater. |
| 71 | Automatic rollback if new version cannot start. |
| 72 | Separate on-demand updater executable. |
| 73 | Minimize resource consumption. |
| 74 | Minimum dependencies. |
| 75 | Automated and manual testing. |
| 76 | Automated release preparation and manual publication (modified by 77: signing is local). |
| 77 | Private signing key stays on developer's PC; not in GitHub or CI. |
| 78 | Encrypted offline key backup. |
| 79 | Codex App Server. |
| 80 | Official Claude Code Statusline. |
| 81 | Official Antigravity Statusline. |
| 82 | Passive provider unavailable: keep last good value, wait for next sample, indicate staleness. |
| 83 | Statusline configuration assisted automatically only with user consent. |
| 84 | One-click disconnect, preserving pre-existing configuration. |
| 85 | Named Pipe local IPC, RAM-only quota data. |
| 86 | Passive provider refresh checks connection and shows available values without inventing freshness. |
| 87 | Validate data, reject invalid values, preserve last valid value. |
| 88 | On safely detected account change, discard old quota and wait for new account data. |
| 89 | .NET 10 LTS and WPF. |
| 90 | English code, names, comments and technical documentation. |
| 91 | No v1.0.0 release until all approved features and required tests complete. |
| 92 | Twelve topic-specific English Markdown documents. |
| 93 | Deliver documentation as a single ZIP. |

## Phase 0 technical approvals

The maintainer approved the Phase 0 design and its verification conditions on 2026-12-02. These implementation approvals supplement decisions 1–93.

| Ref. | Approved implementation baseline |
|---|---|
| P0-1 | Official repository identity `alpha32k/ai-token-bar`; internal naming `AITokenBar`; display name AI Token Bar. Repository creation and release publication are separate actions. |
| P0-2 | Start official x64 Windows acceptance with Windows 10 Enterprise LTSC 2021 or IoT Enterprise LTSC 2021 (19044) and Windows 11 25H2 (26200). Verify lifecycle and actual test results for every advertised edition/build. Test Windows 10 Pro 22H2 (19045) on the maintainer's PC as experimental compatibility. |
| P0-3 | Inno Setup 7.1.1 x64 is the installer prototype baseline. Evaluate an offline per-user package and a versioned, journaled update transaction with rollback under the Phase 5–6 gates. |
| P0-4 | Use RSA-PSS with SHA-256, pinned RSA 3072-bit public keys, and a detached binary signature over exact deterministic UTF-8 manifest bytes. Proposed stable asset set approved for prototyping: `Setup.exe`, `manifest.json`, and `manifest.sig`. Sign locally and keep independent SHA-256 asset verification and the planned rotation and recovery policy. |
| P0-5 | Default low-quota notifications to off. When enabled, the default threshold is 10% and choices are 5/10/15/20/25%. Scheduled refresh choices are 1/2/5/10/15 minutes, with 5 minutes as the default. Keep the specified notch and popover references and verify final visuals on Windows. |
| P0-6 | Keep the provider contract, safe account isolation, passive freshness and permitted asset verification gates recorded under the Phase 0 review. Treat live provider proof as Phase 3 work and release acceptance as a separate gate. |

## Resolved overlaps and open gates

- D34 overrides earlier ideas for automatic discovery of new quota types. Parse defensively but display only mappings supported by the current release.
- D61's read-only policy permits only the explicit, consented Statusline configuration change in D83–84; no other provider configuration edits.
- D14, D44–45 and D86: refresh is a real query for pull providers and a connection/data availability check for passive providers. No artificial model requests, fake success timestamps, or persistent quota cache.
- D30/31/28/43: first-ever launch is visible and collapsed; later launches respect saved hidden state, except explicit second-launch reveal. Pin is not persisted.
- D39 and D71 require recovery of application binaries and compatible settings after failure. Verification and rollback implementation is still to be tested.
- D76 originally included automated signing; D77 explicitly moves signing to the developer's computer. CI must never have the private key.
- Repository provisioning, installer and updater acceptance, concrete Windows support claims, Statusline compatibility, marks and account-change signals still require verification. See ROADMAP.md.
- GUI dimensions, colors and resource budgets are reference implementation targets from the planning discussion. Final measurements depend on DPI and real Windows tests. All mock quota numbers are illustrative.
