# Security and privacy

## Security baseline

No telemetry, tracking, remote diagnostics, account registration or statistics. No passwords, cookies, session tokens, API keys, transcripts or identity harvesting. No sending user data to the maintainer or third parties. Network use is limited to approved provider-managed quota access and official GitHub update checking/downloading; upstream authentication remains in the provider's own supported boundary. External links open only on user action. No model calls, spending, account modification or credit reset. No administrative privilege, service, driver, bypass of Windows protections, or globally accessible IPC. Do not add unofficial endpoints to work around missing access.

## Data inventory

| Data | Handling |
|---|---|
| Valid normalized quota windows, observation and reset times | RAM only; clear on exit, disconnect, detected account change |
| Provider raw input | Bounded in memory while extracting allowlisted quota fields; do not persist or log; discard promptly |
| User preferences and non-sensitive connection ownership metadata | Local JSON, validated, one recovery backup; no quota values or credentials |
| Error logs | Local only; sanitized codes/categories and timestamps, seven-day retention |
| Signed update files and rollback staging | Local user-writable private directories; remove when safely complete |
| Signing public key | Bundled trust anchor, not secret |
| Signing private key | Developer-controlled encrypted storage; offline encrypted backup; never distributed or committed |

No raw exception payloads, upstream JSON, command lines with sensitive arguments, transcript paths, email, session identifiers or personal information in logs. Log only necessary diagnostics. Sanitize control characters and bound sizes. GitHub Issues are voluntary; advise review/redaction before sharing logs. Provider input can contain private fields even when only quota is required: allowlist fields immediately, never inspect or retain unrelated values. No entire-config backup; store only necessary non-sensitive previous Statusline setting/ownership metadata and decline automation if preserving it safely would require keeping secrets.

## Threat model and controls

| Threat | Required mitigation |
|---|---|
| Forged release / compromised download | Fixed confirmed official repository, HTTPS, signed manifest pinned public key, SHA-256, signed version/platform/asset metadata; reject on failure |
| Malicious old release | Stable-only semantic version check, reject downgrade/replay; rollback only to verified local prior install |
| Key theft | Local protected encrypted key, encrypted offline backup, no CI secret; plan trust rotation before release |
| IPC spoofing or data leak | Same-user ACL, local-only Named Pipe, reject remote clients, bounded messages, validated schema; never treat same-user processes as cryptographically trusted |
| Provider malformed JSON | Bounded parsing, range checks, known IDs, strict types, discard unknown fields; independent failure domains |
| Command/config injection | Trusted resolved executable and safe structured arguments; no arbitrary commands from payload; consented scoped config changes; conflict detection and safe restore |
| Path traversal / unsafe update target | Canonicalize paths, restrict writes to owned installation/staging; reject reparse or traversal attacks; validate package metadata and file ownership |
| Unwanted background activity | Single instance, capped retries, upstream rate limits, no always-on updater, no forced CLI/model prompts |
| Corrupt settings or interrupted upgrade | Atomic writes, validated backup, transaction journal and crash recovery; never discard last known good prematurely |
| Dependency compromise | Minimal packages, pin versions, review licenses/security and CI permissions, verify downloaded tools |

## Trust and consent

Explain configuration changes before connection and keep existing Statusline behavior. Only the documented Statusline setting may be modified with consent, as explicitly approved later in D83–84; no other provider data is changed. Disconnect and uninstall clean up only app-owned configuration if it still matches expected state; otherwise preserve changes and explain conflict. Do not edit real user settings in automated test suites. For account changes, use safe documented signals only; do not use identifiers that violate privacy to infer a change. If safe isolation is impossible, block release or obtain a new decision.

IPC is not a privilege boundary against malicious software already running as the same user. Require same-user security, local connection, restrictive permissions and no listener on an HTTP port. Any received data is untrusted; it must never control command execution, arbitrary file paths, updater behavior or release URLs. Validate all inbound types and ranges, limit payload size/time, and rate-limit processing.

The offline Statusline transport uses a same-user Windows DACL, first-instance and remote-client rejection flags, and an outbound client with anonymous impersonation. It transfers only a fixed 36-byte normalized quota message and bounds connected transfer time. It does not transmit provider input, account or session fields, or timestamps claimed by the sender for sample observation. Local channel isolation and receive pacing have fixture coverage. Cross-user and remote-negative runtime tests, sustained callback measurement, and provider account/session isolation remain required before wiring this transport into the app. [Windows named pipe flags](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-createnamedpipew), [Windows pipe impersonation](https://learn.microsoft.com/en-us/windows/win32/ipc/impersonating-a-named-pipe-client)

The pipe allows one active receive per listener and spaces receive processing by 100 ms per channel, including invalid messages. When a client closes before Windows completes the accept, the listener disconnects that client and retains its channel. The owner cancels and awaits the active receive before disposing the listener. The standalone callback bounds raw stdin at 128 KiB, clears its working input buffer and transfers only normalized quota values. [Windows pipe connection lifecycle](https://learn.microsoft.com/en-us/windows/win32/api/namedpipeapi/nf-namedpipeapi-connectnamedpipe)

## Update signing security

Use the approved RSA-PSS/SHA-256 design with a pinned 3072-bit RSA public key and detached binary signature. Verify the exact UTF-8 manifest bytes before parsing or trusting the bound version, platform, package filename and SHA-256 digest. Independently verify the actual file in the app and updater before execution to reduce TOCTOU risk. Fail closed. Authenticode and SmartScreen are separate Windows trust mechanisms. Preserve OS trust prompts and document signing status transparently.

Recovery must cover lost, rotated and compromised keys. Keep the encrypted offline backup separate and test recovery without exposing secrets. For ordinary rotation, the currently trusted key authenticates the update that installs the next pin. Validate a verified transition for clients that miss that release. If a trusted key is compromised, suspend normal updates and use a reviewed recovery distribution. The Phase 6 workflow must reject unsigned updates.
