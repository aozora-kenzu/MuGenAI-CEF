<div align="center">

<img src="Assets/appicon.png" alt="MuGenAI-CEF Logo" width="96" height="96" />

<h1>MuGenAI-CEF v1 (v1.0.0)</h1>

<p><strong>Portable CEF Windows Desktop Client for Muse &amp; Gemini</strong><br />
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

<img src="docs/screenshots/split.png" alt="MuGenAI-CEF v1 Split Workspace" width="900" />

</div>

---

## Overview

**MuGenAI-CEF** hosts `muse.ai` and [Gemini](https://gemini.google.com) side by side in a single-file, portable Windows desktop application built with **.NET 10**, **Avalonia UI 12**, and **Chromium Embedded Framework (CEF via `CefGlue.Next`)**. Unlike the WebView2 edition, **MuGenAI-CEF** uses its own pinned CEF Chromium engine loaded on-demand from `data/cef/` — **zero dependency on system Edge WebView2 Runtime** while keeping application releases small and clean.

On first launch, **MuGenAI-CEF** checks `data/cef/` (including the ABI marker `.cef-version`). If missing or mismatched, it displays an in-app **CEF Runtime Required** card with one-click **Download CEF Runtime** (progress bar, cancel button, fail-closed SHA-256 verification, anti zip-slip extraction, and atomic install) plus **Manual Download** / **Open `data\cef`** / **Retry** fallbacks.

All application settings, CEF runtime files, browser profiles, downloads, updates, and daily logs stay strictly inside a local `data/` directory beside `MuGenAI-CEF.exe` — zero installer required.

## Screenshots

| Muse Workspace | Gemini Workspace |
|---|---|
| ![Muse Workspace](docs/screenshots/muse.png) | ![Gemini Workspace](docs/screenshots/gemini.png) |

| Split Compare View | Collapsible Live Logs |
|---|---|
| ![Split Compare View](docs/screenshots/split.png) | ![Collapsible Live Logs](docs/screenshots/live-logs.png) |

## Highlights

- **Single-file app + On-Demand CEF runtime (`data/cef/`)** — App releases ship only `MuGenAI-CEF.exe` (no bundled CEF DLL clutter). On first launch, `MuGenAI-CEF` automatically verifies `data/cef/` and lets you download the pinned CEF runtime (`v158.0.7` from GitHub Releases tag `cef-runtime-158.0.7`) in-app with progress bar & fail-closed SHA-256 verification, or extract it manually.
- **Two AI workspaces, one unified header** — Switch instantly between **Muse** (`Ctrl+1`), **Gemini** (`Ctrl+2`), or **Split Compare** (`Ctrl+3`) with custom brand SVG icons, lazy-initialized `CefBrowserHost` instances, Win32 subclassed bounds sync, and compact icon-only top-bar controls. Shortcuts (`Ctrl+1/2/3`, `Ctrl+R`, `Ctrl+L`, `Ctrl+Q`) work seamlessly even when focus is inside the chat prompt.
- **Isolated CEF profiles & fail-closed security** — Dedicated `CefRequestContext` cache folders (`data/profiles/muse` and `data/profiles/gemini`), in-app `AuthPopupWindow` for Google/Muse OAuth (with regional Google cookie-propagation routes, automatic return to Gemini after sign-in, and fail-closed media denial), explicit session-only confirmation modal for camera/microphone on exact service hosts, fail-closed browser permission prompts (denying native Chromium notifications so only MuGenAI-CEF toasts appear), fail-closed external URI filtering (`mailto:`/`tel:` on user gesture only), and default-browser routing for external links.
- **CEF Performance tuning & EcoQoS mitigation** — Built-in **CEF Performance** controls in the **About** modal for `--disable-gpu-vsync`, `--enable-gpu-rasterization` + `--enable-zero-copy`, `--disable-direct-composition`, instant **Reduced motion**, and **Throttle hidden tab** (Win32 child HWND visibility control), paired with startup Windows EcoQoS throttling mitigation and crash-loop-safe renderer recovery.
- **Zed-style GitHub Dark UX** — Frameless custom titlebar, embedded `IoskeleyMono` typeface, `Hugeicons` SVG icons with semantic colors (red Clear Session & Clear Logs), centered button typography, in-app header toasts, collapsible **Live Logs** drawer (`Ctrl+L`) with active URL bar and automatic token redaction, and custom confirmation modals.
- **Background & tray audio + Windows toast notifications** — Embedded notification audio (`mixkit-positive-notification-951.wav` with synthesized fallback) paired with clickable **Windows Toast Notifications** that fire only when `MuGenAI-CEF` is in the background, minimized, or hidden in the system tray; clicking a toast focuses the window and switches to the triggering tab.
- **Fast single-file verified self-updater** — Single-instance mutex + Named Pipe IPC (`MuGenAI-CEF`), multi-monitor window & maximize restoration, system tray integration, global hotkey (`Ctrl+Alt+M`), `Ctrl+Q` exit, and fail-closed SHA-256 **Update & Restart** self-updater via `aozora-kenzu/MuGenAI-CEF` GitHub Releases that replaces only `MuGenAI-CEF.exe` while preserving `data/` (including `data/cef/` and `data/profiles/`).

## Supported Capabilities

| Capability | Muse | Gemini |
|---|---|---|
| Official web feature set (On-Demand CEF Chromium) | Yes | Yes |
| Isolated portable `CefRequestContext` login profile | Yes | Yes |
| In-app OAuth sign-in & cookie propagation | Yes | Yes |
| Explicit camera/microphone approval (exact host) | Yes | Yes |
| Fail-closed permission prompts & external URI filtering | Yes | Yes |
| Sanitized downloads to `data/downloads/` | Yes | Yes |
| Background / tray WAV sound & Windows toast alerts | Yes | Yes |
| In-page keyboard shortcuts (`Ctrl+1/2/3/R/L/Q`) | Yes | Yes |
| Automatic CEF renderer crash recovery | Yes | Yes |
| Per-service zoom, cache/session reset & Split Compare | Yes | Yes |

## Portable Setup & Directory Layout

Prerequisites: Windows 10 (1903+) / Windows 11 (x64). No separate WebView2 Runtime or system installer is required.

1. Download `MuGenAI-CEF.exe` (or `MuGenAI-CEF-v1.0.0-win-x64-portable.zip`) from GitHub Releases (`aozora-kenzu/MuGenAI-CEF`) and place it in any writable folder.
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
    |-- settings.json
    |-- window-state.json
    |-- downloads/
    |-- logs/
    |-- updates/
    `-- profiles/
        |-- _shared/
        |-- muse/
        `-- gemini/
```

## Build, Test & Publish from Source

Prerequisites: **.NET 10 SDK** on Windows x64.

```bat
build.bat --no-pause
```

`build.bat` runs `scripts/publish.ps1`, executes all unit tests, publishes the single-file `win-x64` binary (`dist\win-x64\MuGenAI-CEF.exe`, without bundled CEF files), writes `dist\win-x64\MuGenAI-CEF.exe.sha256`, and packages `dist\MuGenAI-CEF-v1.0.0-win-x64-portable.zip` + `.sha256`.

To package the standalone CEF runtime archive for GitHub Releases tag `cef-runtime-158.0.7` (and optionally populate `dist\win-x64\data\cef\` for local testing):

```powershell
.\scripts\package-cef-runtime.ps1 -InstallToDistData
```

Manual commands:

```powershell
dotnet test MuGenAI-CEF.slnx -c Release --nologo
.\scripts\publish.ps1 -Configuration Release -Runtime win-x64 -VersionTag v1.0.0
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
|   |-- MuGenAI.Core/               # Portable paths, settings, CEF switches/validator/installer, policy, sanitizer, LogHub, UpdateService
|   `-- MuGenAI.App/                # Avalonia 12 shell, CefRuntimeBootstrap, CefBrowserHost, AuthPopupWindow, desktop services
|-- tests/
|   `-- MuGenAI.Core.Tests/         # xUnit core test suite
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

## License

MIT License (Copyright © 2026 Aozora Kenzu / AKZ Team). See [LICENSE](LICENSE).
