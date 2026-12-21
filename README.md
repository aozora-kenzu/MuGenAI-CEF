<div align="center">

<img src="Assets/appicon.png" alt="MuGenAI-CEF Logo" width="96" height="96" />

<h1>MuGenAI-CEF v2 (v2.1.2)</h1>

<p><strong>Portable Multi-Account CEF Launcher &amp; Windows Desktop Client for Muse &amp; Gemini</strong><br />
Built with <strong>.NET 10</strong> + <strong>Avalonia UI 12</strong> + <strong>Chromium Embedded Framework (CefGlue.Next)</strong> &middot; Styled with Zed-Inspired GitHub Dark UI &amp; IoskeleyMono</p>

<p>
  <a href="https://github.com/aozora-kenzu/MuGenAI-CEF/actions/workflows/ci.yml"><img src="https://badges.botsec.dev/github/actions/workflow/status/aozora-kenzu/MuGenAI-CEF/ci.yml?logo=githubactions&amp;logoColor=white" alt="CI" /></a>
  <a href="https://github.com/aozora-kenzu/MuGenAI-CEF/actions/workflows/release.yml"><img src="https://badges.botsec.dev/github/actions/workflow/status/aozora-kenzu/MuGenAI-CEF/release.yml?logo=githubactions&amp;label=release&amp;logoColor=white" alt="Release build" /></a>
  <a href="https://github.com/aozora-kenzu/MuGenAI-CEF/releases"><img src="https://badges.botsec.dev/github/v/release/aozora-kenzu/MuGenAI-CEF?logo=github&amp;logoColor=white" alt="Release" /></a>
  <a href="https://github.com/aozora-kenzu/MuGenAI-CEF/commits/main"><img src="https://badges.botsec.dev/github/last-commit/aozora-kenzu/MuGenAI-CEF?logo=github&amp;logoColor=white" alt="Last commit" /></a>
</p>

<p>
  <a href="LICENSE"><img src="https://badges.botsec.dev/github/license/aozora-kenzu/MuGenAI-CEF?logo=github&amp;logoColor=white" alt="License" /></a>
  <a href="https://github.com/aozora-kenzu/MuGenAI-CEF/releases"><img src="https://badges.botsec.dev/github/downloads/aozora-kenzu/MuGenAI-CEF/total?logo=github&amp;logoColor=white" alt="Total downloads" /></a>
  <img src="https://badges.botsec.dev/badge/Windows-10%2F11-0078D4" alt="Windows 10/11" />
  <img src="https://badges.botsec.dev/badge/.NET-10-512BD4?logo=dotnet&amp;logoColor=white" alt=".NET 10" />
  <img src="https://badges.botsec.dev/badge/Avalonia-12.2-3fb950?logo=avaloniaui&amp;logoColor=white" alt="Avalonia 12.2" />
</p>

<p>
  <a href="https://t.me/AozoraKZ"><img src="https://badges.botsec.dev/badge/Telegram-2CA5E0?logo=telegram&amp;logoColor=white" alt="Telegram" /></a>
  <a href="mailto:aozora@botsec.dev"><img src="https://badges.botsec.dev/badge/Email-D14836?logo=gmail&amp;logoColor=white" alt="Email" /></a>
  <a href="https://botsec.dev"><img src="https://badges.botsec.dev/badge/Website-58a6ff?logo=googlechrome&amp;logoColor=white" alt="Website" /></a>
</p>

<br />

<img src="docs/screenshots/launcher.png" alt="MuGenAI-CEF v2 Multi-Account Launcher" width="820" />

</div>

---

> [!IMPORTANT]
> **Unofficial Application Disclaimer:** **MuGenAI-CEF** is an **unofficial**, independent, open-source third-party desktop wrapper and multi-account launcher. It is **not affiliated with, endorsed by, sponsored by, or officially connected to Muse AI (`muse.ai`), Meta Platforms, Inc., Gemini (`gemini.google.com`), or Google LLC.** All product names, logos, and trademarks (`Muse`, `Muse AI`, `Meta`, `Gemini`, `Google`) belong to their respective owners.

## Overview

**MuGenAI-CEF v2** is a single-file, portable Windows multi-account Launcher and desktop client for `muse.ai` and [Gemini](https://gemini.google.com), built with **.NET 10**, **Avalonia UI 12**, and **Chromium Embedded Framework (CEF via `CefGlue.Next`)**.

Create and run multiple isolated **Muse** and **Gemini** accounts simultaneously — each backed by its own dedicated `CefRequestContext` profile folder under `data/profiles/<id>/` while sharing a single lightweight CEF runtime loaded on-demand from `data/cef/` (**zero dependency on system Edge WebView2 Runtime**). Open any account in its own window, or pair any two accounts side by side in **Split Workspace** (such as `Muse + Gemini`, `Gemini Work + Gemini Personal`, or `Muse A + Muse B`).

Upgrading from `v1.0.0` is seamless: existing `data/profiles/muse` and `data/profiles/gemini` folders and zoom preferences are automatically migrated into `data/profiles.json` on first launch with zero login loss.

All application settings, profile registry metadata, CEF runtime files, browser profiles, downloads, updates, and daily logs stay strictly inside a local `data/` directory beside `MuGenAI-CEF.exe` — zero installer required.

## Screenshots

| Multi-Account Launcher | Split Workspace |
|---|---|
| ![Multi-Account Launcher](docs/screenshots/launcher.png) | ![Split Workspace](docs/screenshots/split.png) |

| Muse Workspace | Gemini Workspace |
|---|---|
| ![Muse Workspace](docs/screenshots/muse.png) | ![Gemini Workspace](docs/screenshots/gemini.png) |

<div align="center">
  <img src="docs/screenshots/live-logs.png" alt="Collapsible Live Logs" width="760" />
</div>

## Highlights

- **Built-in Multi-Account Launcher (`MuGenAI-CEF Launcher`)** — Manage unlimited isolated **Muse** and **Gemini** accounts from a single executable: add new accounts (`+ Add Account`, quick-add `+ Muse` / `+ Gemini`), customize account names and accent badge colors, drag and drop account cards to reorder them (persisted to `data/profiles.json`), filter by `All` / `Muse` / `Gemini`, inspect live `Running` / `Idle` status, clear individual sessions, or delete idle profiles cleanly.
- **Multi-Window Isolation, Separate Taskbar Icons & Free-Form Split Workspace** — Launch multiple accounts simultaneously in independent windows sharing one CEF process stack for low RAM usage, with distinct Windows Taskbar buttons (`AppUserModelID`) and dynamically rendered original **Muse / Gemini** logos inside a thin circular badge-colored ring on a transparent background (while the Launcher keeps the main app icon), or pair any two distinct accounts side by side in a single **Split Workspace** window. Closing a workspace window immediately disposes its CEF browser instance to reclaim memory.
- **Single-File App + On-Demand CEF Runtime (`data/cef/`)** — App releases ship only `MuGenAI-CEF.exe` (no bundled CEF DLL clutter). On first launch, `MuGenAI-CEF` verifies `data/cef/` and lets you download the pinned CEF runtime (`v158.0.7` from GitHub Releases tag `cef-runtime-158.0.7`) in-app with progress bar & fail-closed SHA-256 verification, or extract it manually.
- **Automatic v1.0.0 Profile Migration & Per-Account Settings** — Automatically detects and registers legacy `data/profiles/muse` and `data/profiles/gemini` sessions in `data/profiles.json`, persists per-account zoom factors, and includes an optional **Open last workspace on startup** toggle.
- **Isolated CEF Profiles & Fail-Closed Security** — Dedicated `CefRequestContext` cache folders with strict path-traversal guards, in-app `AuthPopupWindow` for Google/Muse OAuth (with regional Google cookie-propagation routes, automatic return to Gemini after sign-in, and fail-closed media denial), explicit session-only confirmation modal for camera/microphone on exact service hosts, fail-closed browser permission prompts (denying native Chromium notifications so only MuGenAI-CEF toasts appear), fail-closed external URI filtering (`mailto:`/`tel:` on user gesture only), and default-browser routing for external links.
- **Profile-Aware System Tray, Per-Window Alerts & Dynamic Windows Toasts** — Dynamic system tray menu listing all accounts and their live running state, per-window background audio alerts (`mixkit-positive-notification-951.wav`, triggering even when you switch to another MuGenAI-CEF account window or Launcher) paired with clickable **Windows Toast Notifications** labeled by account (e.g., `Gemini · Work finished`) featuring each account's dynamic badge-ring logo that focus the exact profile window, plus single-instance CLI/IPC routing (`--launcher`, `--profile <id>`, `--split <id1>,<id2>`).
- **Hardware DirectComposition, CEF Performance Tuning & Verified Self-Updater** — Hardware `AngleEgl` + `DirectComposition` shell compositing, subprocess-wide Windows EcoQoS mitigation, trimmed Chromium background services, built-in **CEF Performance** controls in the **About** modal (`--disable-gpu-vsync`, `--enable-gpu-rasterization` + `--enable-zero-copy`, `--disable-direct-composition` fallback, instant **Force smooth animations (override Windows Off)** via CDP, **Reduced motion**, **Throttle hidden tab**), crash-loop-safe renderer recovery, and fail-closed SHA-256 **Update & Restart** self-updater via `aozora-kenzu/MuGenAI-CEF` GitHub Releases that replaces only `MuGenAI-CEF.exe` while preserving `data/`.

## Supported Capabilities

- **Isolated Multi-Account Profiles** — Manage unlimited Muse and Gemini accounts in separate `CefRequestContext` directories under `data/profiles/<id>/`.
- **Single & Free-Form Split Workspaces** — Open individual accounts in dedicated taskbar-separated windows or pair any two distinct accounts side by side.
- **On-Demand CEF Runtime Management** — Verify, download, checksum-validate (SHA-256), and install `cef.runtime.win-x64` (`158.0.7`) into `data/cef/` with manual offline fallback.
- **Fail-Closed Security Policies** — Allowlisted navigation/OAuth popups, fail-closed external URI schemes and browser permission prompts, exact-host media consent modals, sanitized atomic downloads, and automatic token redaction in logs.
- **Verified Self-Updater & Notifications** — SHA-256-verified GitHub Releases updates that preserve `data/`, plus per-window background sound alerts and dynamic badge-ring Windows Toast notifications.

### CLI Arguments

Because `MuGenAI-CEF` uses a single-instance Named Mutex + Named Pipe IPC per portable folder, you can also create Windows shortcuts targeting specific accounts or pairs:

```powershell
# Open or focus the Launcher dashboard
.\MuGenAI-CEF.exe --launcher

# Launch or focus a specific account profile
.\MuGenAI-CEF.exe --profile gemini-default

# Launch or focus two accounts side by side in Split Workspace
.\MuGenAI-CEF.exe --split=muse-default,gemini-default
```

### Keyboard Shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl+1` / `Ctrl+2` | Focus Primary / Secondary pane in a workspace |
| `Ctrl+R` | Reload active pane |
| `Ctrl+L` | Toggle collapsible Live Logs drawer |
| `Ctrl+Q` | Close all workspaces and exit MuGenAI-CEF |
| `Ctrl+Alt+M` | Global show / hide hotkey |

## Portable Setup & Directory Layout

Prerequisites: Windows 10 (1903+) / Windows 11 (x64). No separate WebView2 Runtime or system installer is required.

1. Download `MuGenAI-CEF.exe` (or `MuGenAI-CEF-v2.1.2-win-x64-portable.zip`) from GitHub Releases (`aozora-kenzu/MuGenAI-CEF`) and place it in any writable folder.
2. Launch `MuGenAI-CEF.exe`. On first run, click **Download CEF Runtime** to download and verify `MuGenAI-CEF-runtime-158.0.7-win-x64.zip` into `data/cef/` automatically (one-time setup per CEF version).
3. For offline/manual setup, download `MuGenAI-CEF-runtime-158.0.7-win-x64.zip` from release tag `cef-runtime-158.0.7`, extract its contents into `data/cef/`, and click **Retry**.

```text
MuGenAI-CEF/
|-- MuGenAI-CEF.exe
`-- data/
    |-- cef/                         # On-demand CEF runtime (v158.0.7)
    |   |-- .cef-version
    |   |-- libcef.dll
    |   |-- chrome_elf.dll
    |   |-- icudtl.dat
    |   |-- resources.pak
    |   |-- chrome_100_percent.pak
    |   |-- chrome_200_percent.pak
    |   |-- v8_context_snapshot.bin
    |   `-- locales/
    |       `-- en-US.pak
    |-- profiles.json                # Multi-account registry (IDs, names, colors, order, zoom, last-used)
    |-- settings.json
    |-- window-state.json
    |-- downloads/
    |-- icons/                       # Dynamic split-workspace taskbar .ico & toast PNG logos
    |-- logs/
    |-- updates/
    `-- profiles/
        |-- _shared/
        |-- muse/                    # Default Muse account (migrated from v1.0.0)
        |-- gemini/                  # Default Gemini account (migrated from v1.0.0)
        `-- gemini-work-a1b2c3/      # Additional isolated accounts (+ taskbar.ico)
```

## Build, Test & Publish from Source

Prerequisites: **.NET 10 SDK** on Windows x64.

```bat
build.bat --no-pause
```

`build.bat` runs `scripts/publish.ps1`, executes all unit tests, publishes the single-file `win-x64` binary (`dist\win-x64\MuGenAI-CEF.exe`, without bundled CEF files), writes `dist\win-x64\MuGenAI-CEF.exe.sha256`, and packages `dist\MuGenAI-CEF-v2.1.2-win-x64-portable.zip` + `.sha256`.

To package the standalone CEF runtime archive for GitHub Releases tag `cef-runtime-158.0.7` (and optionally populate `dist\win-x64\data\cef\` for local testing):

```powershell
.\scripts\package-cef-runtime.ps1 -InstallToDistData
```

Manual commands:

```powershell
dotnet test MuGenAI-CEF.slnx -c Release --nologo
.\scripts\publish.ps1 -Configuration Release -Runtime win-x64 -VersionTag v2.1.2
```

## Solution Architecture

```text
MuGenAI-CEF/
|-- build.bat
|-- MuGenAI-CEF.slnx
|-- Assets/
|   `-- appicon.png
|-- scripts/
|   |-- capture-screenshots.ps1
|   |-- generate-icon.ps1
|   |-- package-cef-runtime.ps1
|   `-- publish.ps1
|-- src/
|   |-- MuGenAI.Core/               # PortablePaths, AccountProfile, ProfileStore, TaskbarIdentityHelper, LaunchArgumentParser, CEF validator/installer, UpdateService
|   `-- MuGenAI.App/                # Avalonia 12 Launcher & WorkspaceWindow, AppShellCoordinator, ProfileIconGenerator, TaskbarIdentityService, CefBrowserHost, Tray/Toast/IPC
|-- tests/
|   `-- MuGenAI.Core.Tests/         # xUnit core test suite (43 tests)
|-- docs/
|   `-- screenshots/
`-- .github/
    `-- workflows/
        |-- ci.yml
        |-- release.yml
        `-- release-cef-runtime.yml
```

## Support & Links

- Developer: Aozora Kenzu
- Organization: AKZ Team
- Email: [aozora@botsec.dev](mailto:aozora@botsec.dev)
- Website: [botsec.dev](https://botsec.dev)
- Telegram: [@AozoraKZ](https://t.me/AozoraKZ)
- Repository: [github.com/aozora-kenzu/MuGenAI-CEF](https://github.com/aozora-kenzu/MuGenAI-CEF)

## Disclaimer

**MuGenAI-CEF** is an **unofficial** third-party desktop client created by the community. It is **not an official product of, nor affiliated with, endorsed by, or sponsored by Muse AI (`muse.ai`), Meta Platforms, Inc., Gemini (`gemini.google.com`), or Google LLC.**

This application simply hosts the official web interfaces (`https://muse.ai` and `https://gemini.google.com`) inside isolated local Chromium Embedded Framework (CEF) profiles on your computer. All trademarks, logos, brand names, and web content belong to their respective owners (`Meta Platforms, Inc.` / `Muse AI` and `Google LLC` / `Gemini`).

## License

MIT License (Copyright © 2026 Aozora Kenzu / AKZ Team). See [LICENSE](LICENSE).
