# Changelog

All notable changes to **MuGenAI-CEF** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.0.0] - 2026-12-17
Single-file portable CEF client with on-demand data/cef runtime downloader.

### Added
- Single-file portable `.NET 10` + `Avalonia UI 12` + **Chromium Embedded Framework (CEF via `CefGlue.Next`)** desktop client hosting Muse and Gemini in isolated local profiles under `data/profiles/` with zero system browser-runtime dependency.
- **On-Demand CEF Runtime (`data/cef/`)** architecture: app releases ship cleanly as a single-file `MuGenAI-CEF.exe` without bundled CEF binaries; on first launch, `CefRuntimeFileValidator` checks `data/cef/` and ABI version marker `.cef-version` (`158.0.7`), prompting an in-app **Download CEF Runtime** card (`CefRuntimeInstallerService`) with live progress bar, cancel support, fail-closed SHA-256 verification, anti zip-slip extraction, atomic swap with rollback, and **Manual Download** / **Open `data\cef`** / **Retry** fallbacks.
- Unified frameless Zed-style GitHub Dark header (`#0d1117` / `#161b22` / `#010409`) with embedded `IoskeleyMono` typography, custom Muse and Gemini SVG brand icons, and compact icon-only controls (navigation, zoom, Downloads, semantic red Clear Session, Live Logs, About).
- Lazy-initialized Alloy-style `CefBrowserHost` (`CefRuntimeStyle.Alloy`) per service tab with Win32 subclassed bounds sync, dark `WM_PAINT` fill, Win32 child HWND visibility control, DLL search directory setup for both browser and CEF subprocesses (`SetDllDirectory` -> `data/cef/`), fast `DoClose` shutdown lifecycle (`CloseAllBrowsersAsync` before `CefRuntime.Shutdown()`), in-place Clear Session & Clear Cache (`CefCookieManager` + CDP), per-service zoom persistence, in-page keyboard shortcuts (`Ctrl+1/2/3/R/L/Q`), automatic renderer crash recovery (capped at 2 recoveries per 30 seconds), and in-app `AuthPopupWindow` for Google/Muse OAuth flows with regional Google cookie-propagation routes and automatic return to Gemini after `sign_in_no_continue` redirects.
- **CEF Performance** settings card in the **About** modal (`CefCommandLineOptions`, `AppSettings`, `ProcessPerformanceHelper`) with persistent toggles for **Disable GPU VSync**, **GPU raster & zero-copy**, **Disable DirectComposition**, **Reduced motion**, and **Throttle hidden tab**, plus EcoQoS throttling mitigation and one-click **Restart App**.
- Portable download pipeline routing files directly into `data/downloads/` with filename sanitization, reserved device-name protection, and collision numbering.
- Collapsible **Live Logs** drawer (`Ctrl+L`) displaying active URL, automatic token/secret redaction, daily log persistence under `data/logs/`, Copy, and semantic red Clear action.
- Background and system-tray-only audio alerts (`Assets/mixkit-positive-notification-951.wav` with synthesized chime fallback) paired with clickable **Windows Toast Notifications** (`WindowsToastService`) that focus `MuGenAI-CEF` and switch to the triggering service tab via `SingleInstanceService` IPC.
- Safe system tray integration (`TrayIconService`), single-instance Named Mutex + Named Pipe IPC (`MuGenAI-CEF`), global show/hide hotkey (`Ctrl+Alt+M`), `Ctrl+Q` exit shortcut, and multi-monitor `WindowStateService`.
- Single-file **Application Update** workflow wired to `aozora-kenzu/MuGenAI-CEF` GitHub Releases (`UpdateService`, `UpdateCoordinator`) with fail-closed SHA-256 verification and PowerShell rollback replacement that waits for all CEF subprocesses to exit and preserves `data/` (including `data/cef/` and `data/profiles/`).
- Automated `build.bat`, `scripts/publish.ps1` (single-file `MuGenAI-CEF.exe` + `.sha256` + `.zip`), `scripts/package-cef-runtime.ps1` (`MuGenAI-CEF-runtime-158.0.7-win-x64.zip` + `.sha256`), `scripts/capture-screenshots.ps1`, `scripts/generate-icon.ps1`, and GitHub Actions workflows (`ci.yml`, `release.yml`, and `release-cef-runtime.yml`).

### Security
- Enforced fail-closed permission prompts in `CefBrowserHost` (denying all browser-level prompts including native Chromium `Notifications` while routing virtualized web notifications solely through `WindowsToastService` to prevent duplicate Chrome-branded toasts) and explicit session-only user confirmation (`ConfirmDialogWindow`) for camera/microphone restricted to exact service hosts (`muse.ai`, `www.muse.ai`, `gemini.google.com`), with automatic denial on OAuth popups.
- Enforced fail-closed external URI scheme filtering (`mailto:` and `tel:` on user gesture only) and routed external HTTP(S) navigations outside official service and Google cookie-propagation auth paths to the Windows default browser.
- Required verified `.sha256` checksum assets for both app self-updates (`MuGenAI-CEF.exe.sha256`) and on-demand CEF runtime installation (`MuGenAI-CEF-runtime-158.0.7-win-x64.zip.sha256`), rejecting zip-slip traversal paths, archives containing `data/`, and ABI version mismatches.
