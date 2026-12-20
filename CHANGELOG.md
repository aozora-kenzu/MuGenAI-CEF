# Changelog

All notable changes to **MuGenAI-CEF** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [2.1.2] - 2026-12-21
Safer CEF shutdown, atomic concurrent downloads & desktop compliance fixes.

### Fixed
- **Safe CEF Shutdown on Browser Close Timeout (`CefRuntimeBootstrap`, `CefBrowserHost`, `WorkspaceWindow`, `AppShellCoordinator`)** — Tracked active CEF browser instances atomically, closed all auth popups in parallel before closing the main browser without early-returning on popup timeout, propagated `Task<bool>` close results through `WorkspaceWindow.CloseBrowsersForShutdownAsync()`, and skipped `CefRuntime.Shutdown()` with a warning log when any CEF browser fails to close before timeout.
- **Atomic Concurrent Download Path Reservation (`DownloadFileHelper`, `CefBrowserHost`)** — Added thread-safe in-flight target path reservation (`ReserveUniqueTargetPath` / `ReleaseReservedTargetPath`) and `.crdownload` collision checks so overlapping downloads with the same filename never receive duplicate target paths or overwrite each other, with automatic release on completion, cancellation, error, or browser disposal and new concurrency unit tests.

### Changed
- **Desktop Standards Compliance & UI Polish (`app.manifest`, `LauncherWindow`, `WorkspaceWindow`, `AboutWindow`, `README.md`, `scripts/`)** — Declared explicit `level="asInvoker"` UAC execution level in `app.manifest`, normalized all `.bat`/`.ps1` scripts to ASCII-only CRLF, added a Maximize/Restore chrome button and header double-click toggle to `LauncherWindow`, removed redundant tooltips on text-labeled buttons, aligned `README.md` with the `Supported Capabilities` section, logged the dynamic assembly version on startup, and added release changelog snapshots (`v2.0.2`, `v2.1.0`, `v2.1.1`, `v2.1.2`).

## [2.1.1] - 2026-12-19
Per-window background notifications and dynamic badge-ring toast icons.

### Added
- **Dynamic Profile-Matched Windows Toast Logos (`ProfileIconGenerator`, `WindowsToastService`, `TaskbarIdentityHelper`)** — Each Windows Toast notification now displays the triggering account's original **Muse** or 4-color **Gemini** logo inside its thin circular badge-colored ring (`128×128` transparent PNG exported to `data/icons/toast-<service>-<hex>.png`), with automatic cache-busting filenames whenever an account's badge color is edited.

### Fixed
- **Per-Window Multi-Account Notification Detection (`SoundNotificationService`, `TaskbarIdentityHelper`, `WorkspaceWindow`, `AppShellCoordinator`)** — Replaced process-wide `Environment.ProcessId` foreground checks with per-window top-level `HWND` checks (`GetForegroundWindow` + `GA_ROOT` / `GA_ROOTOWNER`) and cross-window focus synchronization across all `WorkspaceWindow` and `LauncherWindow` instances. Switching from a busy **Gemini** window to another **MuGenAI-CEF** window (such as **Muse** or the **Launcher**) now reliably activates background monitoring and triggers sound + Windows Toast alerts when the background account finishes.
- **Per-Profile Sound Alert Cooldown (`SoundNotificationService`)** — Scoped notification sound cooldown (`2.5s`) per `(profileId, kind)` with a short `400ms` playback guard so distinct accounts finishing close together each play their own audio alert.

## [2.1.0] - 2026-12-18
Separate Windows Taskbar buttons and dynamic badge-ring profile icons.

### Added
- **Separate Taskbar Buttons & Dynamic Profile Ring Icons (`TaskbarIdentityService`, `ProfileIconGenerator`, `TaskbarIdentityHelper`)** — Assigns a distinct Windows `AppUserModelID` (`AKZTeam.MuGenAI-CEF.Profile.<id>` / `AKZTeam.MuGenAI-CEF.Split.<left>.<right>`) and relaunch metadata (`--profile` / `--split`) to each open account window so profiles never stack under the Launcher (`AKZTeam.MuGenAI-CEF.Launcher`) on the Windows Taskbar and can be pinned individually. Each workspace dynamically renders the original **Muse** or 4-color **Gemini** logo inside a thin circular badge-colored ring on a transparent background (or a dual-colored split circular ring for Split Workspace), exports crisp multi-DPI `.ico` assets (`taskbar.ico` / `data/icons/split-<hash>.ico`), and updates live when edited, while the Launcher retains the main app icon.

## [2.0.2] - 2026-12-18
CDP smooth animations, drag-to-reorder Launcher cards & cleaner icons.

### Added
- **Force Smooth Animations Override (`CefBrowserHost`, `AppSettings`, `AboutWindow`)** — Added an instant **Force smooth animations (override Windows Off)** toggle in **About → CEF Performance** (enabled by default, mutually exclusive with **Reduced motion**) that applies CDP `Emulation.setEmulatedMedia` (`prefers-reduced-motion: no-preference`) across browser creation and main-frame loads so Gemini/Muse thinking and streaming animations stay smooth even when Windows *Animation effects* is turned Off.
- **Drag-to-Reorder Account Cards (`LauncherWindow`, `ProfileStore`, `AppShellCoordinator`)** — Account cards in the Launcher can now be dragged and dropped vertically with the mouse cursor (with a 6-dot drag grip, live cursor-following lift, blue drop-insertion indicator, edge auto-scroll, and `Esc` cancel); the updated order persists atomically in `data/profiles.json` and syncs across all filters (`All` / `Muse` / `Gemini`), Split selectors, and the System Tray menu.

### Changed
- **Cleaner Borderless Launcher Service Icons (`LauncherWindow.axaml`)** — Removed the rounded square border and background tile around the **Muse** and **Gemini** icons on Launcher account cards and enlarged the icons from `18px` to `28px` for clearer visual recognition.

## [2.0.1] - 2026-12-18
Smoother CEF rendering, anti-EcoQoS & reliable profile deletion.

### Changed
- **DirectComposition Hardware Shell Compositing (`Program.cs`)** — Switched the Avalonia Win32 shell from software `RedirectionSurface` to `AngleEgl` + `DirectComposition` by default (matching Electron/Chromium DWM composition) to eliminate GDI redirection-bitmap stalls during Gemini streaming and scrolling; checking **Disable DirectComposition** in **About → CEF Performance** cleanly falls back to `Software` + `RedirectionSurface`.
- **Leaner Chromium/CEF Runtime & Frame Pacing (`CefCommandLineOptions`, `CefRuntimeBootstrap`)** — Added `--enable-main-frame-before-activation`, `--num-raster-threads=2`, `--process-per-site`, `--wm-window-animations-disabled`, `--enable-smooth-scrolling`, `--ignore-gpu-blocklist`, `--use-angle=d3d11`, and merged `DropInputEventsWhilePaintHolding` into `--disable-features` alongside trimmed Chrome background services (`--disable-component-update`, `--disable-background-networking`, `--disable-sync`, `--disable-extensions`, `--disable-client-side-phishing-detection`, `--disable-domain-reliability`, `--no-pings`, plus unused feature flags).
- **Subprocess EcoQoS Mitigation (`Program.cs`)** — Moved `ProcessPerformanceHelper.DisablePowerThrottling()` to the start of `Main()` before CEF subprocess branching so the browser, GPU, and renderer processes all avoid Windows 11 Efficiency Mode throttling.

### Fixed
- **Reliable Profile Directory Removal (`ProfileStore`, `PortablePaths`, `AppShellCoordinator`, `WorkspaceWindow`)** — Deleting an account in the Launcher now runs asynchronously, clears `ReadOnly` attributes, sweeps unlocked files immediately, detaches browser controls on window close, and persists a restart-safe `PendingDeletedFolders` queue in `data/profiles.json` to automatically purge CEF-locked profile directories on exit (after `CefRuntime.Shutdown()`) and next startup. Prevented `PortablePaths.EnsureDirectories()` from recreating deleted default `muse`/`gemini` folders after migration, and cleaned stale `LastWorkspace` references on profile deletion.
- **About Modal Checkbox Layout (`AboutWindow.axaml`)** — Widened the About modal to `600px` and wrapped settings checkboxes in a 2-column grid so labels such as *Check updates on startup* and *Reduced motion (instant)* are never truncated.

## [2.0.0] - 2026-12-18
Multi-account Launcher with isolated CEF workspaces & free-form Split View.

### Added
- **MuGenAI-CEF Launcher (`LauncherWindow`)** — Dedicated multi-account GitHub Dark dashboard inside the single-file `MuGenAI-CEF.exe` for managing unlimited isolated **Muse** and **Gemini** accounts (`Add Account`, quick-add `+ Muse` / `+ Gemini`, service filter tabs `All` / `Muse` / `Gemini`, live `Running` / `Idle` status badges, last-used timestamps, per-account **Launch/Focus**, **Edit/Rename**, **Clear Session**, and **Delete**).
- **Multi-Account Profile Registry & Auto-Migration (`ProfileStore`, `AccountProfile`, `data/profiles.json`)** — Thread-safe atomic persistence with 8 curated GitHub Dark accent badge colors, per-account zoom persistence, and automatic migration of existing `v1.0.0` `data/profiles/muse` and `data/profiles/gemini` folders (plus legacy zoom settings) without losing active logins.
- **Multi-Window Isolated Workspaces & Free-Form Split View (`WorkspaceWindow`, `AppShellCoordinator`)** — Open multiple independent Muse and Gemini accounts simultaneously in separate windows sharing a single low-RAM CEF runtime (`CefRequestContext` per profile), or pair any two distinct accounts side by side in **Split Workspace** (e.g., `Muse + Gemini`, `Gemini Work + Gemini Personal`, or `Muse A + Muse B`). Closing a workspace immediately releases its CEF browser resources.
- **Profile Editor Modal (`ProfileEditorWindow`)** — Custom frameless GitHub Dark modal for creating new Muse/Gemini profiles or editing an account's display name and badge color while keeping its underlying profile directory stable.
- **Startup & CLI/IPC Multi-Account Routing (`LaunchArgumentParser`, `SingleInstanceService`)** — Added `Open last workspace on startup` setting (available in both the Launcher footer and About modal) plus CLI and single-instance Named Pipe IPC flags: `--launcher`, `--profile <id>`, and `--split <id1>,<id2>`.

### Changed
- **Profile-Aware System Tray & Windows Toast Notifications (`TrayIconService`, `WindowsToastService`)** — System tray menu now updates dynamically with every configured account and its live running state; Windows toast alerts include the exact account label (e.g., `Gemini · Work finished`), enforce WinRT-safe tag lengths, and route clicks directly to the triggering profile window.
- **Refreshed Documentation & Screenshots** — Updated `scripts/capture-screenshots.ps1` for v2.0.0 CLI flags and added `docs/screenshots/launcher.png` alongside refreshed workspace screenshots.

### Security
- Enforced strict single-level profile folder validation (`PortablePaths.TryResolveProfileDirectory` & `ProfileStore`) rejecting path traversal (`..`, slashes, rooted paths), reserved Windows device names, and internal `_shared` directory overrides, with automatic backup and recovery if `data/profiles.json` is corrupted.
- Blocked deletion of currently running profiles or the last remaining profile to prevent locking or corrupting active CEF cache folders.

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
