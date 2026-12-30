<p align="center">
  <img src="docs/assets/cover-en.png" alt="Floud — Native iCloud Client for Windows 11" />
</p>

<p align="center">
  <strong>English</strong> · <a href="README.zh-CN.md">简体中文</a>
</p>

<p align="center">
  <a href="https://github.com/JordanQD/Floud/releases"><img src="https://img.shields.io/github/v/release/JordanQD/Floud?include_prereleases&label=Release" alt="Release" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-GPLv3-blue.svg" alt="License: GPL v3" /></a>
  <img src="https://img.shields.io/badge/Platform-Windows%2011%20(x64%20%7C%20ARM64)-0078D6.svg" alt="Platform: Windows 11 x64 / ARM64" />
  <img src="https://img.shields.io/badge/UI-WinUI%203-512BD4.svg" alt="WinUI 3" />
</p>

---

> **Disclaimer**: Floud is an independent, open-source third-party client and is not affiliated with, endorsed by, or sponsored by Apple Inc. Floud operates **no developer servers and collects zero telemetry** — your credentials and data are communicated directly between your Windows device and Apple's iCloud servers. See [Privacy Policy](PRIVACY.md) for details.

## Screenshots

### Floud Notes

![Floud Notes](docs/assets/备忘录-主要页面.png)

### Floud Reminders

![Floud Reminders](docs/assets/提醒事项-主要页面.png)

### Settings & Sync

![Floud Settings](docs/assets/提醒事项-设置.png)

## Features

Floud bundles **Floud Notes** and **Floud Reminders** into a single native WinUI 3 package with two separate Start menu entries, sharing one iCloud session and local background sync host.

### Floud Notes
- **Three-Pane Fluent Layout**: Collapsible folder & `#tag` sidebar, pinned & date-grouped note list, and a responsive rich text editor.
- **Rich Text & Native Checklists**: Title/heading/body styles, bold/italic/underline/strikethrough, bulleted & numbered lists, **interactive native checkbox checklists**, inline table editing, and attachment viewing.
- **Security & Search**: Password-protected notes (decrypted strictly in memory, never written in plaintext to disk), fast global search, trash recovery, and permanent deletion.

### Floud Reminders
- **Smart Lists & Custom Lists**: Today, Scheduled, All, Flagged, Urgent, Completed, and `#tag` filtering, plus custom lists with icons and theme colors.
- **Sections & Subtasks**: Create, rename, delete, move, and drag-reorder sections; nested subtasks, priorities, recurrence rules, early alerts, and URLs.
- **Adaptive Inspector**: Always-on right inspector pane on wide screens, automatic modal dialog on narrow screens, quick-add natural-language parsing, and background Windows due notifications.

### Shared Experience
- **Native Windows 11 Craft**: Mica backdrop, adaptive light/dark themes, system accent color support, and smooth transitions.
- **Bilingual UI**: Full English and Simplified Chinese localization.
- **Concurrent Multi-Window & Background Sync**: Shared local `Floud.Host` lets Notes and Reminders run side by side on the same iCloud session, with optional startup sync and notifications.

---

## Download & Installation

### Requirements
- **OS**: Windows 11 (x64 or ARM64, Build 22000 or later)
- **Runtime**: Install the [Microsoft Visual C++ v14 Redistributable](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist/) before first launch (required by the native sync engine `VCRUNTIME140.dll`)

### Installation Steps
1. Download `Install-Floud.ps1` and either the matching `.msix` (offline installation) or `.appinstaller` (online installation with Windows automatic updates) from [GitHub Releases](https://github.com/JordanQD/Floud/releases). Put both files in the same folder.
2. Open a terminal in that folder and run:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Install-Floud.ps1
   ```
   The script detects your native CPU architecture, trusts only the embedded public `CN=Jordan_QD` signing certificate in **Local Machine → Trusted People** on first install, and installs Floud for the current user. If both file types are present, it prefers the local MSIX.
3. To install online without downloading a package or manifest first, download only `Install-Floud.ps1` and run:
   ```powershell
   # Recommended: Lite (~22 MiB, automatically installs missing .NET 10 / Windows App Runtime / VC++ runtimes)
   powershell -ExecutionPolicy Bypass -File .\Install-Floud.ps1 -Online

   # Offline self-contained Full package
   powershell -ExecutionPolicy Bypass -File .\Install-Floud.ps1 -Online -Variant Full
   ```
   It fetches the official architecture-specific AppInstaller manifest, installs any missing shared runtimes for Lite, downloads the MSIX, and registers Windows automatic updates. Lite and Full share the exact same package identity and can upgrade over each other without losing data.
4. For manual installation with screenshots, see **[docs/INSTALL.md](docs/INSTALL.md)** (Chinese).
5. **Updating**: Use Windows automatic updates after installing via AppInstaller, check **Settings → About**, or double-click a newer `.msix` to upgrade in place.

---

## Building from Source

### Prerequisites
- Windows 11 (x64 or ARM64)
- .NET 10 SDK
- Windows App Runtime 2.7.0
- WinApp CLI 0.8.0 or compatible (with Windows Developer Mode enabled for dev deployment)

### Restore Vendor NuGet Packages
`Floud` depends on two self-maintained packages pinned in [Directory.Packages.props](Directory.Packages.props) (feed configured in [NuGet.Config](NuGet.Config)):
- **`Skykeep.Windows.SDK` (`0.5.0-win.2`)**: Native Windows x64 & ARM64 iCloud engine from [JordanQD/iCloud-Windows-SDK](https://github.com/JordanQD/iCloud-Windows-SDK) Releases.
- **`WinUIRichEditor` (`1.4.2-floud.9`)**: Fork with interactive checklist support from [JordanQD/WinUIRichEditor](https://github.com/JordanQD/WinUIRichEditor) Releases.

Run the restore script before your first build to populate `artifacts/nuget`:

```powershell
pwsh -NoProfile -File ./scripts/restore-packages.ps1
```

### Build

```powershell
# Build the full solution (x64 or ARM64)
dotnet build ./Floud.slnx -c Release -p:Platform=x64
dotnet build ./Floud.slnx -c Release -p:Platform=ARM64
```

### Run & Preview Mode

Open `Floud.slnx` in Visual Studio and select `Floud Notes (Package)` / `Floud Reminders (Package)`, or run via WinApp CLI:

```powershell
# Launch live mode
winapp run ./src/Floud/Floud.csproj -c Release --arch x64 --devtools off --detach
winapp run ./src/Floud/Floud.csproj -c Release --arch x64 --devtools off --detach -- --reminders

# Launch isolated sample-data preview mode
winapp run ./src/Floud/Floud.csproj -c Release --arch x64 --devtools off --detach -- --preview
winapp run ./src/Floud/Floud.csproj -c Release --arch x64 --devtools off --detach -- --reminders --preview
```

### Package MSIX

```powershell
pwsh -NoProfile -File ./scripts/package-msix.ps1 -Configuration Release -Architecture x64
pwsh -NoProfile -File ./scripts/package-msix.ps1 -Configuration Release -Architecture ARM64
```

The script supports `-CertPath` / `-CertPassword` for custom signing certificates and `-Unsigned` for inspection builds.

---

## Documentation & Compliance

- [Installation Guide (中文)](docs/INSTALL.md)
- [Privacy Policy](PRIVACY.md)
- [Third-Party Notices](THIRD-PARTY-NOTICES.md)
- [Architecture](docs/ARCHITECTURE.md)
- [Roadmap](docs/ROADMAP.md)
- [Development Guidelines](AGENTS.md)

## License

Licensed under the [GNU General Public License v3.0 (GPL-3.0)](LICENSE). Powered by the [Skykeep](https://github.com/YashwanthKamireddi/Skykeep) iCloud engine (GPL-3.0).
