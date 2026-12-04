# Updates, release pipeline and rollback

## Release identity (D34–39, D69–72, D76–78)

Use GitHub REST Releases API for the approved official repository `alpha32k/ai-token-bar` after provisioning is verified. Public release metadata and assets require no user GitHub token. Use stable semantic versions; skip drafts and prereleases, require newer than installed, validate malformed version tags. Check startup and every six hours while app runs, manual check in About; deduplicate checks, honor server throttling, use cached validators where appropriate. Do not treat offline or API error as up to date. No arbitrary repository/asset URLs supplied by untrusted data. [GitHub Releases REST API](https://docs.github.com/en/rest/releases/releases) and [release assets](https://docs.github.com/en/rest/releases/assets)

## UI flow

Update discovered -> blue application update icon immediately left of quota global refresh; Windows notification and settings indicator. Notify once per release rather than every check; dismiss does not disable future manual update. Display current and new version, optional sanitized plain-text release notes, Cancel and Update. Cancel does not download or install. On Update, display loading animation only and short state text; no progress percentage, byte count or bar. No unattended update. On failure, show warning and Retry, keep prior version; on success restart app and preserve settings. Update check must not block provider UI. Do not show successful update until transaction confirmed.

## Approved signed package design

Prototype `Setup.exe`, `manifest.json`, and `manifest.sig`. List any separate updater payload in the signed manifest with its exact filename, size and SHA-256 digest. The manifest also binds schema, product, version, target platform/architecture and repository identity. Sign exact deterministic UTF-8 JSON with fixed schema and property order, without BOM, using RSA-PSS/SHA-256 and a pinned RSA 3072-bit public key in both verifiers. Verify the exact received bytes before parsing. Use a detached binary signature. Perform normal key rotation through an update authenticated by the old trusted key that installs the next pin. Define the verified path for clients that miss the rotation release. For a compromised key, suspend updates and use a separately reviewed recovery distribution. Preserve offline key custody, distinguish Windows Authenticode, and reject unsigned updates. [RSA-PSS](https://www.rfc-editor.org/rfc/rfc8017#section-8.1) and [.NET verification](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.rsa.verifydata?view=net-10.0)

## Update transaction

1. App checks eligible version; obtains explicit consent; downloads to private local staging using bounded I/O and secure transport. Do not execute release notes or metadata. Verify signed manifest using trusted bundled public key and exact asset integrity with SHA-256; reject wrong product, version, architecture, unexpected asset/path or malformed signature.
2. Launch trusted independent `AITokenBar.Updater.exe` only when needed. It validates install identity, paths, signature and hash independently before executing or replacing files; no arbitrary executable or command from remote metadata. Coordinate with app to stop owned processes and release locks. No elevation. Secure staging and avoid file substitution between verification and use.
3. Preserve a verified rollback copy of current application and compatible settings. Prototype private version directories on one volume, a stable local entry point, and a bounded journal for active-version switching. Apply only to owned files. Verify recovery when the candidate cannot launch and safe handling of the running updater before settling the on-disk protocol.
4. Launch new version and require bounded health acknowledgment (local secure IPC; criteria include WPF startup, settings load and essential local services, not upstream availability). No provider Internet response required for startup success. If startup fails, timeout, crash or installation error occurs, restore verified previous binaries and compatible settings, then restart prior version. On interruption recover transaction on next launch/installer; avoid loops and retain recoverable previous version. If rollback itself fails, stop further changes and report manual recovery rather than claim success.
5. Commit only after health success. Clean staged files/backup when safe; preserve user preferences. Prevent automatic repeated attempts of a known failing version; allow explicit Retry and later versions. Rollback is local transaction recovery, not a feature allowing arbitrary untrusted downgrades.

## Release workflow

The Windows workflow builds and tests source with read-only repository access. For a matching stable version tag in the official repository, it prepares the unsigned Setup, canonical manifest and checksum file as an Actions artifact. The maintainer owns signing and publication. The normal update feed remains subject to every release gate in ROADMAP.md.

### Local release signing

Use `tools/AITokenBar.ReleaseSigning` with the pinned SDK in a local interactive terminal. Set up a private directory outside any source checkout, synchronization folder or shared directory. Key generation creates an encrypted RSA-3072 PKCS#8 file and a separate public SubjectPublicKeyInfo file. The terminal prompts for the passphrase without echo. Keep the encrypted private file and its encrypted offline backup under maintainer control. Use a strong unique passphrase and keep recovery access separately.

```text
self-test
generate <private-key-directory>
prepare <version> <asset-directory>
sign <version> <installed-version> <asset-directory> <encrypted-key.p8> <public-key.spki>
verify <version> <installed-version> <asset-directory> <public-key.spki>
```

Pass one command at a time after `dotnet run --project tools/AITokenBar.ReleaseSigning -c Release --`. Replace each placeholder with the corresponding value and quote paths that contain spaces. For the verification fingerprint, use `Get-FileHash -Algorithm SHA256 -LiteralPath $publicKeyPath` on the public SPKI file and compare the result on the maintainer's machine before provisioning it.

Run `prepare` only if the selected asset directory still needs its canonical manifest. Download and review the unsigned CI artifact, compare the checksum file, and keep exact asset bytes through signing and upload. Use `verify` to check the detached signature and Setup against the expected public pin and version. The release asset set is `Setup.exe`, `manifest.json` and `manifest.sig`. Provision only the public SPKI pin in both application verifiers after checking the key fingerprint and verifying offline backup recovery. The private key remains local under D77. The self-test creates only an in-memory disposable test key. [Microsoft encrypted PKCS#8 API](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.asymmetricalgorithm.exportencryptedpkcs8privatekey)

The offline library implements stable selection for bounded GitHub release metadata, signature and asset verification, and recovery decisions. The isolated transaction stores a bounded durable journal and atomically switches a local pointer between signed test packages. The Windows process proof signs four disposable fixture executables in memory and starts the verified file while holding it open against write and delete access. It checks the connecting process ID and version, rolls back after a crash or missing health reply, and launches the verified previous fixture. The standalone executable exits with code 78 while the installed layout and production trust pin are unavailable. The installed WPF update transaction, production download and trust provisioning, startup acknowledgment from the real application, settings rollback, and disk and power interruption acceptance remain open.

- Developer pushes authorized source and release tag; GitHub Actions builds, runs tests and prepares offline Setup.exe, checksums and unsigned manifest / release draft. No production private key in CI. Restrict workflow permissions and review dependency changes.
- Developer downloads/reviews exact build artifacts, runs manual Windows acceptance tests, signs final manifest locally with protected private key and verifies generated signature/digests against final assets. Upload signed assets to draft; verify hashes match; then manually publish only after all required checks pass.
- Private key remains developer-controlled; encrypted offline backup kept separately. Plan recovery/rotation before release, never trust unsigned remote key change. No actual key creation or publishing in documentation phase.
- Alpha/beta releases may be explicitly published for testing but are not offered by normal updater. v1.0.0 publication only after every approved feature and release gate passes. New provider quota types are mapped in future application releases, not arbitrary dynamic UI data.
