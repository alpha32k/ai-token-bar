# AI Token Bar

**Phase 2 GUI preview.** AI Token Bar is a free, MIT-licensed Windows desktop utility by `alpha32k`. The small, draggable top-edge notch expands on hover. Live quota adapters follow in Phase 3.

## Product scope

- Codex, Claude Code and Google Antigravity (subject to validated official integration compatibility).
- Windows 10 and 11, x64; C# / .NET 10 LTS / WPF / MVVM.
- Remaining or used quota, reset times, low-quota notifications and independent provider states.
- Turkish and English; system-aware appearance; local preferences; no telemetry, historical statistics or database.
- Per-user offline Setup.exe and secure, consent-based updates from the official GitHub repository.

Quota values are provider-reported limits, not a universal token counter. The product is independent and is not endorsed by the providers. It must not send AI prompts, purchase credits, reset quotas, or access passwords, cookies or session tokens.

## Build and test

Use the .NET 10 SDK pinned in `global.json` on x64 Windows. The resolver checks the SDK installation associated with the host first and can also use an extracted SDK under the ignored `.ai-token-bar-sdk` directory next to the solution. That directory must contain `dotnet.exe` and the SDK folders.

### Visual Studio

Open [AITokenBar.slnx](AITokenBar.slnx) in Visual Studio 2026 with the **.NET desktop development** workload. In the startup profile list, choose **AI Token Bar**, which starts `AITokenBar.App`. Select **Debug** and press **F5**. In Solution Explorer, open `Views/NotchWindow.xaml` or `Views/SettingsPanel.xaml` under `AITokenBar.App` to edit XAML or use the WPF designer. Run the app to see the runtime theme and localized values.

### Command line

```powershell
dotnet build AITokenBar.slnx -c Release
dotnet run --project tests/AITokenBar.Foundation.Tests -c Release --no-build
```

Run `src/AITokenBar.App/bin/Release/net10.0-windows/AITokenBar.exe` to open the notch. Hover at the top of the selected display to open the panel. The gear opens settings, and the right-click tray menu provides Settings, Hide notch, and Exit. Provider headers show their disconnected state in the normal preview. See [TESTING.md](TESTING.md) for verification evidence and [LICENSE](LICENSE) for the project license.

## Documentation map

| File | Purpose |
|---|---|
| [AGENTS.md](AGENTS.md) | Mandatory Codex working instructions |
| [REQUIREMENTS.md](REQUIREMENTS.md) | Product behavior and acceptance criteria |
| [UI_DESIGN.md](UI_DESIGN.md) | Visual layout and interaction rules |
| [ARCHITECTURE.md](ARCHITECTURE.md) | Components, contracts and lifecycle |
| [PROVIDERS.md](PROVIDERS.md) | Official integration contracts and research gates |
| [SECURITY.md](SECURITY.md) | Privacy, permissions and threats |
| [INSTALLER.md](INSTALLER.md) | Setup and removal behavior |
| [UPDATER.md](UPDATER.md) | Release, signing, updates and rollback |
| [TESTING.md](TESTING.md) | Verification and release gates |
| [ROADMAP.md](ROADMAP.md) | Ordered implementation and blockers |
| [DECISIONS.md](DECISIONS.md) | Decisions 1–93 and conflict resolution |

Start with AGENTS.md and DECISIONS.md, then read the relevant specifications. ROADMAP.md records implementation progress and verification gates. The approved repository identity is `alpha32k/ai-token-bar`. Download links depend on repository provisioning and a maintainer-approved release. Third-party logos remain subject to their respective usage terms.
