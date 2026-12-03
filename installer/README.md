# Phase 5 installer prototype

The prototype covers the fresh-install packaging path from decisions 30 and 49–60 and the Inno Setup 7.1.1 x64 baseline in P0-3. The wizard uses the Windows UI language with English fallback and a Turkish/English chooser before Welcome. The four main pages cover Welcome, Options, installation progress and completion. The options page includes the destination, desktop shortcut and Windows startup shortcut. The completion page offers to launch the app. The wizard follows the Windows light or dark theme at startup. [Languages](https://jrsoftware.org/inno-setup/documentation/topic_languagessection.htm), [wizard pages](https://jrsoftware.org/inno-setup/documentation/topic_wizardpages.htm), [wizard style](https://jrsoftware.org/inno-setup/documentation/topic_setup_wizardstyle.htm).

## Stage a package

From the repository root, use PowerShell 7 and the pinned .NET SDK. Publish the app as a self-contained `win-x64` Release build into a new directory. Add the repository license as `LICENSE.txt` and the applicable runtime and third-party notices as `THIRD-PARTY-NOTICES.txt` to the publish output. Update the example app and runtime versions to match the release being tested.

```powershell
dotnet publish src/AITokenBar.App/AITokenBar.App.csproj -c Release -r win-x64 --self-contained true -p:RuntimeFrameworkVersion=10.0.15 -o artifacts/installer-publish

Copy-Item -LiteralPath LICENSE -Destination artifacts/installer-publish/LICENSE.txt

./installer/New-Package.ps1 -PublishDirectory artifacts/installer-publish -OutputDirectory artifacts/installer-staged -AppVersion 0.1.0-alpha.3
pwsh -NoProfile -File installer/Test-Package.ps1
```

The packaging script checks the x64 app host, included .NET 10 WPF runtime, required local files and Turkish resources. It stages the supported publish files in a new output directory and generates an explicit file list and SHA-256 uninstall checks. Staging excludes debug symbols, rejects reparse points and refuses unexpected files such as preference JSON. Files in the staging directory are intended for a local compiler and disposable Windows test environment.

To compile, provide the full path to `ISCC.exe` from an authenticated Inno Setup 7.1.1 x64 installation using `-CompilerPath` and select a fresh output directory. The script checks the x64 PE header and trusted Pyrsys B.V. signature before querying the compiler engine with `--version`. Use the upstream instructions to authenticate the compiler distribution before use and keep its original notices. [Inno Setup downloads](https://jrsoftware.org/inno-setup/downloads), [download verification](https://jrsoftware.org/inno-setup/downloads/verify), [Inno Setup license](https://github.com/jrsoftware/issrc/blob/main/license.txt).

## Installation and removal boundaries

Setup requires a regular Windows account, a new directory on a fixed local drive and no existing AI Token Bar installer registration for that user. Choose a new subfolder when browsing to an existing directory. The prototype blocks protected locations, reparse points and existing shortcuts at the selected destinations. Inno handles installation errors, normal file tracking and per-user removal. Uninstall checks package file hashes and shortcut targets before removal. If the user opts to delete preferences, it checks and removes only `settings.json` and `settings.backup.json` under `%LOCALAPPDATA%\AITokenBar`.

The updater and Statusline bridge are separate work. Before a release, integrate versioned updates and rollback, app-side startup registration controls, coordinated shutdown, owned log cleanup and Statusline compare-and-restore. Verify the bilingual, themed wizard and launch/shortcut choices, target paths, rollback behavior, and uninstall against both supported Windows environments. A clean offline VM without the desktop runtime is required to verify native prerequisites. See [installer specification](../INSTALLER.md) and [installer acceptance tests](../TESTING.md#installer-and-updater-acceptance).
