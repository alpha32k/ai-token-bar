# Implementation roadmap

Current status: Phases 1 and 2 accepted by the maintainer. Phase 3 is in progress and live provider acceptance remains open. The maintainer authorized independent Phase 4, 5 and 6 development while that evidence is pending. Preserve dependencies between components and all phase exit gates.

| Phase | Work after authorization | Exit gate |
|---|---|---|
| 0 — Verification and design review | Resolve repository slug, GUI references, supported OS builds, provider contracts and terms; confirm installer and signing design | Critical feasibility and safety assumptions documented and approved |
| 1 — Foundation | Create minimal .NET 10/WPF MVVM structure, localization, settings and tests; define provider contracts and fake fixtures | Clean build, tests for core state/settings, no secret access |
| 2 — GUI | Notch, hover/drag, pin, tray, monitor/DPI, panel and popover states, all approved settings; mock data only in dev fixtures | Visual comparison and Windows interaction tests; no mock data in production |
| 3 — Providers | Codex App Server proof, then Claude and Antigravity passive bridge and consented connection; common validation | Real official data on Windows with no forbidden access or model spending |
| 4 — Runtime behavior | Parallel scheduler, retry, stale/offline/resume, notifications, account changes, error logs, performance | Automated and manual behavior, privacy and resource checks |
| 5 — Installer | Four-stage modern offline per-user Setup.exe, startup/shortcuts, removal | Clean offline install and removal tests on target Windows |
| 6 — Updates | GitHub stable checks, UI, signed metadata and independent updater with rollback | Tamper/recovery tests and validated end-to-end update on Windows |
| 7 — Release preparation | CI build/test/draft workflow, local signing procedure, documentation, full matrix | Maintainer review, all TESTING.md gates, manually publish v1.0.0 |

## Blocking verification queue

- Confirm repository provisioning before enabling public links or releases. Verify provider-mark permissions and the release asset format using the approved prototype.
- Codex: installed App Server discovery and official account/limit protocol support, managed authentication without exposing any credentials; verify current third-party integration requirements. If forbidden credential handling is required, stop.
- Claude Code / Antigravity: official CLI Statusline payloads, Windows callback command support, existing configuration coexistence and consent; account-level availability, safe account-change signaling, concurrency and passive freshness. Desktop-only Antigravity may not provide CLI callbacks. No direct background quota refresh promise for passive sources.
- Verify exact Antigravity group IDs and time windows and availability of 5-hour/weekly limits for each supported provider/plan; examples not product guarantees. Map only recognized windows; no automatic unknown quota bars. Review provider policies before ship.
- Execute the approved official Windows acceptance matrix and separately record local Windows 10 Pro 22H2 experiments. Verify exact runtime/build and fullscreen behavior.
- Validate the approved installer, transaction, signing and key-rotation designs in their implementation phases. Verify offline prerequisites and no elevation. Private key stays local.
- Verify UI geometry and theme tokens in Phase 2. Establish passive freshness and conflict behavior through Phase 3 evidence.

## Phase 0 review — 2026-12-02

### Repository and release identity

- **D1, D4, D6, D35, D76–78, D90–93.** Git reports that this folder is outside a checkout. A GitHub repository search scoped to `alpha32k` returned no matching AI Token Bar project. Proposed repository name for maintainer confirmation: `alpha32k/ai-token-bar`. Record the confirmed repository identity before adding About, issue, or update URLs. Use `AITokenBar` for code and installation naming, and retain the display name **AI Token Bar**. [GitHub repository search](https://docs.github.com/en/rest/search/search#search-repositories)
- The proposed stable release contains `Setup.exe`, `manifest.json`, and `manifest.sig`, with a separate signed-manifest-listed update payload only if the Phase 5–6 prototype requires one. GitHub documents unauthenticated public release and asset access. The updater must independently enforce the confirmed repository, approved stable version and platform, and its own signature and SHA-256 checks. [GitHub release metadata](https://docs.github.com/en/rest/releases/releases) and [GitHub release assets](https://docs.github.com/en/rest/releases/assets)

### Windows and development toolchain

- **D2, D3, D42, D60, D63, D73–75, D89.** Keep C#, WPF, MVVM and self-contained `win-x64` on .NET 10 LTS. Microsoft lists SDK 10.0.404 and runtime 10.0.15 as the reviewed stable patch pair. Verify the current servicing patch before pinning. The local system reports Windows 10 Pro 22H2 x64, build `19045.6466`, and .NET Desktop Runtime `10.0.15`. The only installed SDK reported by `dotnet --list-sdks` is `11.0.100`. Use an isolated official .NET 10 SDK in Phase 1 if a supported 10.x SDK is still unavailable. [Microsoft .NET 10 downloads](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and [SDK selection](https://learn.microsoft.com/en-us/dotnet/core/tools/global-json)
- Proposed initial acceptance matrix: Windows 10 Enterprise LTSC 2021 or IoT Enterprise LTSC 2021 (build 19044), Windows 10 Enterprise LTSC 2019 (build 17763) if claimed, and Windows 11 25H2 (build 26200). Match each exact edition and build to both the runtime matrix and the Windows servicing lifecycle before claiming support. Windows 10 Pro 22H2 is outside the published .NET 10 supported Windows 10 entries. Its local runtime presence is environment evidence only. Recheck additional Windows 11 releases against the runtime matrix and test every edition/build advertised before release. [Microsoft .NET 10 supported OS](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md), [Windows 10 servicing](https://learn.microsoft.com/en-us/windows/release-health/release-information), and [Windows 11 servicing](https://learn.microsoft.com/en-us/windows/release-health/windows11-release-information)

### Official provider contracts and unresolved evidence

| Decision | Documented surface | Gates for Phase 3 and release |
|---|---|---|
| D79, Codex | The installed App Server is a candidate for a local child process using the documented stdio JSONL handshake and read-only `account/rateLimits/read`. It exposes used percent, window duration, optional reset epoch and optional buckets. The legacy limit view and bucket view can overlap. OpenAI documents Codex-managed ChatGPT OAuth and describes continued App Server authentication for local or open-source applications. Its separate Sign in with ChatGPT token-sharing example has the integrating app handle an OAuth access token and falls outside D61. | Confirm that the provider-managed path is supported for this new free local open-source integration, then prove installed executable provenance, reuse of an existing provider-managed sign-in, recognized plan windows, cancellation and shutdown on Windows. The documented `account/updated` notification carries authentication mode and plan. A same-mode, same-plan account switch or independent process switch is not established by that contract. Test a safe invalidation strategy without reading personal identifiers or authentication storage. |
| D80, Claude Code | The documented CLI Statusline receives session JSON on stdin. `five_hour` and `seven_day` provide percentage used and reset epoch when available. The quota object can be absent until the user's first ordinary API response and the CLI can omit individual expired windows. Windows execution uses Git Bash when installed and PowerShell otherwise. | Verify both Windows shell variants, existing output and exit behavior, consent, policy precedence, single-session freshness and safe account change or concurrent-session isolation. The passive callback reads local data already provided by the CLI. Anthropic's consumer terms restrict automated service access outside explicitly permitted paths. Keep the integration on the documented callback and recheck applicable terms for release. |
| D81, Antigravity | The official CLI Statusline sends JSON to the configured command via Windows `cmd /c`. Its quota map gives fractions or absolute amounts and reset metadata. The current example shows `gemini-weekly` with a fraction. Google permits supported customization mechanisms on its unmodified runtime and restricts direct third-party use of credentials or entitlements outside that runtime. | Verify recognized group/window IDs and entitlement coverage against supported plans. The example does not establish the complete Gemini or Claude & GPT mock layout or a desktop-only equivalent. Prove safe argument handling and preservation of both built-in and existing custom output, and verify account/session isolation without reading the email field. |

Sources: [Codex App Server](https://learn.chatgpt.com/docs/app-server), [OpenAI Sign in with ChatGPT integration](https://developers.openai.com/siwc/token-sharing-open-source/codex-app-server), [Claude Code Statusline](https://code.claude.com/docs/en/statusline), [Anthropic consumer terms](https://www.anthropic.com/legal/consumer-terms), [Antigravity CLI Statusline](https://antigravity.google/docs/cli/statusline/), [Antigravity quota display](https://antigravity.google/docs/cli/commands/usage), and [Antigravity terms](https://antigravity.google/terms).

- **D12, D14–15, D32–34, D61–66, D79–88.** Use synthetic provider fixtures until Windows integration testing is explicitly authorized. Keep accepted quotas in RAM, allowlist recognized windows, preserve missing values as unavailable, and treat passive refresh as a connection/data availability check. Establish passive freshness with measured callback behavior. Repeated callbacks can reflect UI or session state changes without proving fresh upstream quota. No prompt, forced CLI startup, credential access, or logging of raw events.
- Local command discovery found application entries for `codex.exe` and `agy.exe`; `claude` did not resolve as an application on the current PATH. File version metadata for the two discovered executables was empty. Discovery establishes neither installed-version compatibility nor account entitlement. No provider executable was started and no real payload was read.

### UI and assets

- **D5, D8–29, D31–32, D37–42, D48.** Use `UI_DESIGN.md` as the visual reference: blank top-edge notch (120 × 24 logical units), expanded panel near 360 logical units wide, and an anchored settings popover with dropdowns above it. Preserve the specified header order, 50/100 ms hover delays, 100 ms optional animation, and Segoe UI. WPF documents anchored popups and custom placement. Verify focus, pointer movement between surfaces, monitor boundaries, mixed DPI and all documented visual states in Phase 2. [WPF popup placement](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/controls/popup-placement-behavior) and [Windows desktop DPI](https://learn.microsoft.com/en-us/windows/win32/hidpi/high-dpi-desktop-application-development-on-windows)
- The MacroStudio reference is limited to the compact notch interaction. No provider artwork or separate UI reference images were supplied in the workspace. Provider marks require asset provenance and applicable usage permission before distribution. The blueprint governs geometry, and its palette and mock quota values remain visual references. The initial low-quota toggle is unresolved; proposed default is off with a 10% threshold when enabled. Use the documented proposed refresh choices (1/2/5/10/15 minutes, default 5) and threshold choices (5/10/15/20/25%) for review. Keep passive freshness tied to Phase 3 evidence. [OpenAI brand guidance](https://openai.com/brand/), [Anthropic trademark guidelines index](https://www.anthropic.com/legal), and [Google brand guidance](https://about.google/brand-resource-center/guidance/)

### Installer and update design proposal

- **D30, D49–60, D69–78.** Propose Inno Setup 7.1.1 x64 as the Phase 5 prototype baseline. Its documented non-administrative mode, x64 output, customizable multilingual wizard and system-following appearance support the four-stage installer. Validate the exact compiler's license and notices, custom layout, clean offline native prerequisites, checked options, uninstaller ownership and cancellation in Phase 5. The installer packages the self-contained .NET Desktop build. No administrative dependency installation is part of the design. [Inno Setup downloads](https://jrsoftware.org/inno-setup/downloads), [privilege mode](https://jrsoftware.org/inno-setup/documentation/topic_setup_privilegesrequired.htm), [wizard style](https://jrsoftware.org/inno-setup/documentation/topic_setup_wizardstyle.htm), [Inno Setup license](https://github.com/jrsoftware/issrc/blob/main/license.txt), and [.NET self-contained publishing](https://learn.microsoft.com/en-us/dotnet/core/deploying/)
- Propose RSA-PSS with SHA-256, an RSA 3072-bit public key pinned in both verifiers, and a detached binary signature. Generate a deterministic UTF-8 JSON manifest without BOM using a fixed schema and property order. Verify the exact received bytes before parsing and reject duplicate or unknown fields, unexpected assets, and out-of-range metadata. Check the asset size and SHA-256 digest before use. The local offline signer signs the final artifact metadata. Ordinary rotation uses an update authenticated by the old trusted key that carries the next public pin in the installed verifiers. Plan a verified transition for clients that miss the rotation release. A compromised key stops normal updates and requires separately reviewed recovery distribution. Custom signing and Windows Authenticode have separate trust anchors. [RSA-PSS specification](https://www.rfc-editor.org/rfc/rfc8017#section-8.1) and [.NET signature verification](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.rsa.verifydata?view=net-10.0)
- Prototype a same-volume versioned installation with private staged content, a stable local entry point and a small journaled active-version switch. The independent updater verifies staging, preserves the preceding install and compatible settings, and waits for a bounded local health acknowledgment. Recovery must be reachable if interruption leaves the candidate unable to launch. Test safe updater replacement, interrupted activation, locked files, settings rollback and uninstaller ownership before selecting the final on-disk protocol. A Windows failure to meet any of these constraints blocks that prototype. No key generation, package execution, or release publication was performed in this review.

### Phase 0 exit gate

The maintainer approved the review and its verification conditions on 2026-12-02. The approved entries are recorded in DECISIONS.md. The maintainer also authorized local experimental testing on Windows 10 Pro 22H2. The Windows provider and release checks remain in their respective phases.

Phase 0 verification consists of the Markdown inventory and decision sequence, documentation links, local OS/SDK/runtime and command discovery, and official source review. There is no application build or automated product test at this stage.

## Phase 1 implementation plan

- **D2–3, D60, D63, D74–75, D89–90, P0-2.** Pin the supported .NET 10 SDK in `global.json`. Create the `AITokenBar.slnx` solution with the `src/AITokenBar.App`, `src/AITokenBar.Core`, and `tests/AITokenBar.Foundation.Tests` projects. Use only .NET and WPF framework dependencies for the foundation. Run the Release build and the executable automated test suite on the local x64 machine.
- **D5, D8–11, D14, D18–21, D25, D28, D30, D67–68, P0-5.** Test approved defaults, language selection, immediate in-memory apply, autosave, strict versioned JSON, concurrent saves, bounded input and backup recovery. Implement these in Core settings and the WPF view model with English and Turkish resource files. Use isolated settings folders in tests.
- **D7, D12, D14, D16, D32–34, D61–62, D79–88.** Test and implement provider capability, validated immutable snapshots, last-good state, clearing on account changes, and passive refresh semantics using synthetic sources built only by the test project. The foundation defines data contracts and state transitions.
- **D75, D89–91, P0-2.** Smoke-test normal WPF startup and shutdown on the current machine, label it experimental compatibility, and record exact commands and results in TESTING.md. The first interactive notch is the Phase 2 entry point. The official Windows matrix and live provider acceptance have separate evidence requirements.

Phase 1 passed its exit gate. The Release build had 0 warnings and 0 errors, all 22 automated cases passed, and both Windows startup checks exited with code 0. See [the verification record](TESTING.md#phase-1-foundation-evidence) for the experimental Windows result and pending official Windows matrix.

## Phase 2 implementation plan

- **D19–24, D27–29, D31, D40–43.** Add the WPF notch and interaction state, the monitor layout and DPI manifest, tray integration and a current-user/session instance signal. Verify hover timing, drag bounds, pin, visibility and monitor fallback.
- **D5, D8–18, D25–26, D30, D32, D37–41, D48, P0-5.** Add the quota panel and independent settings and dropdown layers, with English and Turkish resources and matte light/dark themes. Bind settings through the existing validated autosave path. Exercise provider and update visuals with fixtures in the test project.
- **D61, D73–75, D83–84, D91, P0-2, P0-6.** Review both the presentation and Windows lifecycle independently. Run the Release build, automated suite and local interaction checks before opening the normal application for maintainer review. Provider integrations, verified provider artwork, installer-controlled Windows registration and signed updates retain their documented gates.

The initial Phase 2 build passed 43 automated cases. The re-audit fixed overlay capture and focus, persisted the monitor and dragged position together, protected accepted edits at application exit, and corrected unsupported quota and refresh states. The updated preview passed 48 automated cases. See [the re-audit evidence](TESTING.md#phase-2-re-audit-evidence) for the experimental Windows result and remaining manual checks.

## Phase 3 implementation status

- The Windows proof verified the installed Codex executable's signature, stdio support and generated quota response schema. The supported authentication path for this new application and safe account invalidation remain open. Live polling requires that proof under D61 and D79.
- Each provider has an offline parser for the documented quota fields and separate fixture tests. The local Statusline transport has automated synthetic IPC tests. Deployment of a callback, consented configuration, session/account isolation, freshness calibration and live acceptance remain open under D80–88.
- Production exposes the disconnected state until the applicable integration gates pass. Review the [provider verification status](PROVIDERS.md#phase-3-verification-status) and [Phase 3 test evidence](TESTING.md#phase-3-offline-evidence).
- Phase 3 is complete only after real official quota data from all three providers has been verified in the AI Token Bar GUI. See the [actions before live GUI acceptance](PROVIDERS.md#actions-before-live-gui-acceptance).

### Live validation blockers

| Provider | Local evidence | Blocking evidence |
|---|---|---|
| Codex | Valid OpenAI signature and generated App Server schema | OpenAI confirmation of supported use by this new local app with provider-managed authentication under D61. A documented privacy-safe way to invalidate quota on an external account change, then a real quota comparison in the GUI. |
| Claude Code | PATH and standard installation checks did not find the CLI | Supported Windows CLI in an eligible independent tester's own profile, explicit consent, preservation of existing Statusline behavior in Git Bash and PowerShell, safe account isolation, and a real quota comparison in the GUI. |
| Google Antigravity | Valid Google signature. File metadata did not establish a usable version. | Supported CLI version in an eligible independent tester's own profile, explicit consent, preservation of existing Statusline behavior under `cmd /c`, documented group mapping, safe account isolation, and a real quota comparison in the GUI. |

Phase 3 offline work includes the bounded callback executable and synthetic stdio/IPC tests. Keep provider activation, live configuration changes and provider-dependent freshness policy gated by the evidence above.

On 2026-12-04, the Windows recheck confirmed the same signed Codex prerelease CLI, found a signed Antigravity executable without a usable product version in file metadata, and found no Claude Code CLI on PATH. The official documentation still leaves the Codex external account-switch gate open. All three live quota comparisons remain pending. The existing Release test build passed 124/124 again. See [the provider recheck](PROVIDERS.md#phase-3-verification-status) and [test evidence](TESTING.md#phase-3-provider-recheck).

The offline Codex reader now distinguishes the documented startup readiness event from account updates. The runtime has explicit connection consent and rejects late responses after disconnection. Codex process ownership, account selection and live GUI quota validation remain open. [Upstream issue #65660](https://github.com/openai/codex/issues/65660), [reconnection test evidence](TESTING.md#codex-offline-reconnection)

The Windows runtime now connects authorized passive listeners to the existing Claude Code and Antigravity cards. Channel failure is isolated and explicit account clearing closes the affected channel. Automatic activation remains gated by the live provider checks and account isolation. [Independent pilot procedure](PROVIDERS.md#live-pilot-acceptance-procedure)

Separate Codex App Server, Claude Code Statusline and Antigravity Statusline handlers are prepared for qualification. Production composition excludes them. Codex managed session reuse, provider-controlled Statusline behavior and account isolation, and comparison with the GUI remain open. [Handler details](PROVIDERS.md#actions-before-live-gui-acceptance)

### Independent Phase 4–6 development

| Phase | Work that can proceed independently | Dependencies retained |
|---|---|---|
| 4 | Runtime scheduling, retry/cancellation, stale-state and notification policy, and local diagnostics against synthetic providers | Live freshness, real account invalidation, and provider behavior require Phase 3 evidence. |
| 5 | Offline x64 packaging prototype, installer stages, path ownership, per-user options, and disposable Windows installation tests | Upgrade/rollback depends on the validated Phase 6 transaction. Provider restoration requires proven Statusline ownership and consent. |
| 6 | Stable-release selection, signed manifest and asset verification, user consent flow, and isolated transaction/recovery tests | Update activation requires the installer transaction, production trust pin and verified end-to-end Windows evidence. |

The 93 decisions and approved GUI design continue to apply. Keep `v1.0.0` publication blocked until Phase 3 live GUI verification and all other release gates pass.

### Independent implementation progress

- **Phase 3, D61 and D79–88.** The offline Codex stdio flow exchanges the documented handshake and quota request with synthetic streams. The standalone Statusline bridge and the receiving provider support bounded stdin, normalized Windows IPC and cancellation. A pure configuration transform requires consent, declines an existing setting, and removes only a matching owned setting. A live configuration writer, shell coexistence proof and safe account-change evidence remain pending.
- **Phase 4, D14, D44–47 and D64–66.** The provider scheduler and low-quota notification policy have synthetic coverage. The app records bounded local settings failure codes. Windows notification delivery, lifecycle wiring with active adapters, passive freshness and resource measurements remain open.
- **Phase 5, D30 and D49–60.** A first-install Inno Setup source and package staging tools are available. Package contents were staged from a self-contained build.
- **Phase 6, D35–39 and D69–72.** Stable release metadata, canonical signed manifests, asset hash/length verification and update recovery decisions have offline tests.

### Windows validation follow-up

- **Phase 3.** The standalone bridge received synthetic quota samples through Windows PowerShell, Git Bash and Command Prompt using scoped, quoted commands. Provider-managed shell behavior, consented writes, safe account isolation and live GUI verification remain open.
- **Phase 4.** Resume, reconnect, hover and manual refresh routes are connected to the Windows runtime for authorized adapters. Dispatcher delivery, reconnect deduplication and bilingual low-quota notification formatting have controlled tests. The maintainer verified notch and panel behavior after a sleep/wake attempt. The host log has no confirmed sleep transition for that test. Windows notification display was confirmed with synthetic content. See [the Windows test evidence](TESTING.md#windows-validation-follow-up).
- **Phase 5.** The first-install prototype compiled with the authenticated Inno Setup 7.1.1 x64 compiler. A non-elevated temporary-path install and uninstall verified the default shortcuts and per-user entry. The clean offline supported OS matrix, interactive wizard and update/cleanup acceptance remain open.
- **Phase 6.** Signed fixture packages exercised the durable journal, active-package switch, health-based rollback and recovery after reopening the store. The standalone updater builds and exits with an explicit unavailable result pending the deployment contract and production trust pin. Full update activation still requires independently verified installed binaries, trusted launch, local health acknowledgment and compatible settings rollback.

The maintainer deferred the Windows 11 matrix and the clean offline test without a preinstalled runtime to final verification. Both remain open. Windows 10 Pro 22H2 runs continue as experimental evidence. [Local installer and updater evidence](TESTING.md#local-installer-and-updater-follow-up)

### Phase 7 independent preparation

Phase 7 source preparation may proceed alongside open acceptance work. The Windows workflow validates source and stages unsigned assets for a matching stable tag. The local signer uses an interactive passphrase and encrypted offline key custody. Maintainer key generation and public pin provisioning, hosted CI evidence, live quota GUI acceptance, installed-update acceptance and release sign-off remain independent gates.

## Scope guard

No statistics/history/database, telemetry, external service, user account management, automatic AI messages, forced provider start, dynamic new quota types, plugin loader, elevated process, extra dashboard or unapproved functionality. All source and docs in English; Turkish and English UI. No automatic stable release publication. No silent weakening of decisions to meet a deadline. Alpha/beta may be used for verification but are excluded from stable updates.
