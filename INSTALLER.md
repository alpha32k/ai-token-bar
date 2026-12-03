# Installer specification

## Distribution and constraints (D49–60)

Ship one x64 `Setup.exe` per stable release. Self-contained .NET 10 LTS runtime and required application components included; clean installation works without network access or preinstalled .NET. Verify runtime/OS prerequisites in a clean offline VM. No admin elevation. Per-user installation, default `%LOCALAPPDATA%\Programs\AITokenBar`; allow another writable directory. Reject unsafe roots, system or protected paths, inaccessible/removable targets where safe updating cannot be guaranteed, and non-owned existing files; explain errors rather than request elevation. Inno Setup 7.1.1 x64 is the approved Phase 5 prototype baseline. Validate its license and notices, custom visuals, offline support, per-user registration and updater compatibility. [Inno Setup downloads](https://jrsoftware.org/inno-setup/downloads)

## Four-stage wizard

| Stage | Required UI and behavior |
|---|---|
| 1 — Welcome | AI Token Bar branding, concise explanation, Windows language detection with manual Turkish/English choice, English fallback. |
| 2 — Installation options | Default path and browse/change; checkboxes for desktop shortcut and start with Windows, both checked by default; clear user control. |
| 3 — Installation | Install local packaged files, create per-user shortcuts/startup registration/uninstall entry as selected, show progress/animation and errors. No provider credentials or forced setup. |
| 4 — Complete | Confirm success only after install succeeds; launch AI Token Bar checkbox checked by default, Finish button. |

Modern minimal style consistent with main app; Windows theme detected automatically; accessible localized text and keyboard navigation. No forced license acceptance page; include MIT license and third-party notices in distribution. User may cancel prior to commit; on failure or cancellation clean only staged/owned files and retain existing working installation. No network access required. No bundled third-party software installation or unrelated modification.

## Lifecycle

First app run (not installer) opens visible collapsed top-center notch with no onboarding. Respect selected startup option. If an instance is already running, coordinate closure/relaunch safely rather than starting a duplicate. Preserve settings when upgrading; upgrades use approved secure updater and do not silently change shortcut/startup preferences. Track owned install files and registration so removal cannot delete unrelated contents from a user-chosen folder.

Uninstall available through Windows per-user installed apps. Ask whether to remove user preferences and error logs; unchecked-by-default is a reference UI proposal, not a confirmed checkbox default. Stop app and updater safely, remove owned binaries, shortcuts, startup and uninstall registration. Restore/remove only AI Token Bar's Statusline modifications using compare-and-restore logic even if preferences are retained; handle conflicts without overwriting external changes. If cleanup cannot complete, report exact safe next steps. If user chooses delete, remove app-owned settings/backup/logs only; never touch other providers' data. Retained settings must not imply a live provider connection after uninstall. Reinstall honors retained compatible preferences and requires consent for reconnection if needed.

## Acceptance

The [first-install prototype](installer/README.md) stages explicit files and hashes from a self-contained publish, with fixture checks for invalid inputs. The authenticated Inno Setup 7.1.1 x64 compiler built the prototype and a temporary-path install/uninstall passed on the experimental host. The supported offline Windows matrix and interactive checklist remain open. [Inno download verification](https://jrsoftware.org/inno-setup/downloads/verify)

Offline clean install with no .NET runtime; no UAC elevation; selectable writable path including spaces; Turkish/English and system theme; all checkbox combinations; cancel/fail recovery; first run and single-instance behavior; upgrade retains settings; uninstall with both choices, including existing provider config changes. Verify supported x64 Windows 10 and 11 builds; no unsupported-build claims until tested.
