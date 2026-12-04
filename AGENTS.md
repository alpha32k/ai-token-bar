# Codex instructions

## Authority and workflow

This repository started with a documentation baseline. Do not write application source, create scaffolding, run an installer, publish a release, or alter provider configuration until the maintainer explicitly starts implementation. Read all twelve specification Markdown files before making the initial implementation plan. DECISIONS.md is the decision authority; topic documents elaborate it. Later numbered decisions override earlier ones. Do not add features, replace the GUI concept, loosen security, or silently resolve a material uncertainty.

Once authorized, implement one ROADMAP phase at a time. For each phase: identify decision IDs and files affected, inspect official upstream documentation/version, describe planned changes, implement the smallest compatible solution, run appropriate tests, report exact results and unresolved issues. Do not claim test success without execution. Ask before material scope/security changes, release actions, or edits to real user provider settings. Use simulated payloads until an explicitly authorized Windows integration test. Never generate an actual signing key or solicit credentials in chat.

## Non-negotiables

- English source, identifiers, comments and technical docs; Turkish/English localized UI with no hardcoded user-facing strings.
- C# / .NET 10 LTS / WPF / MVVM; x64; Windows 10/11 target, supported builds verified. Keep dependencies minimal and license-compatible.
- Keep the single top-edge notch and overlay settings architecture. No new dashboard, website, modal settings window, theme redesign or stats page.
- Official quota mechanisms only as approved: Codex App Server; Claude Code and Antigravity Statusline with consent. If upstream changes or access requires forbidden credentials, stop and report; do not bypass or use hidden endpoints.
- No prompt generation for quota reads; no API key, cookie, credential or transcript harvesting. Do not store quota samples on disk. No telemetry. Do not log raw upstream payloads or exception text containing sensitive fields.
- Keep provider failures isolated, async operations cancellable, WPF UI responsive; no duplicate in-flight queries. Keep user-facing values truthful.
- Separate updater; verify signed manifest and SHA-256 before execution, fail closed, keep old version and safe rollback. Never place signing private key in code, CI, logs, or releases. Do not publish or bypass OS trust prompts.
- Preserve unrelated user/provider files. No elevated installation. Only consented, narrowly scoped Statusline configuration changes with conflict-safe restoration.
- No feature completion claim until documented tests pass; no v1.0.0 until all release gates pass.

## Engineering practice (proposed implementation conventions)

Use small focused classes and interfaces, cancellation tokens, deterministic clocks in tests, bounded inputs, structured error categories and atomic settings writes. Do not overengineer with microservices or plugins. Prefer built-in framework features; justify external packages, pin versions and audit licenses/security. Keep generated files and secrets out of version control. Build documentation, code and fixtures in separate concerns; no real customer data in tests. Test both languages, themes and DPI. Report when Windows-only tests cannot be run.

## Provider data and Git publication

- Keep provider sign-in, OAuth and session management within the provider's official infrastructure. AI Token Bar processes only the allowlisted quota fields needed for display, in memory. Discard the remaining upstream input promptly.
- Keep personal account and session links, account identifiers, email addresses, API keys, access and OAuth tokens, session cookies, real quota values, raw API responses, personal machine paths, identifying machine information, credentials, signing private keys and passphrases out of source, tests, logs, documentation, Git and GitHub. Use exclusively synthetic, anonymous test data. Record live test outcomes as pass/fail and retain only non-identifying evidence such as a supported version or a public schema field.
- Before every Git commit and again before every push, inspect outgoing paths and changes and scan their contents and the relevant Git history. Include staged files, outgoing commits, commit messages and metadata, and earlier versions reachable through local refs and the intended remote branch. Check for every prohibited data category, including material that a credential-pattern scanner cannot recognize. Check that local SDKs, generated outputs, raw captures and key files are excluded.
- Stop the commit or push when a match is suspicious or screening is incomplete. Notify the maintainer using only the category and a safe location reference. Keep matched text and identifying paths out of tool output, logs and chat. Resume publication only after investigating the finding and verifying the corrected changes and relevant history. Follow [SECURITY.md](SECURITY.md#repository-publication-and-sensitive-data).

## Definition of done

Feature matches its decision IDs; no unintended behavior changes; tests and manual evidence recorded; privacy/security reviewed; docs and localization synchronized. Release is a separate explicit maintainer action after TESTING.md gates.
