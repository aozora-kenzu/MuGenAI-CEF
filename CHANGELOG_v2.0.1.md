# MuGenAI-CEF v2.0.1 — 2026-12-18

Smoother CEF rendering, anti-EcoQoS & reliable profile deletion.

### Changed
- **DirectComposition Hardware Shell Compositing (`Program.cs`)** — Switched the Avalonia Win32 shell from software `RedirectionSurface` to `AngleEgl` + `DirectComposition` by default (matching Electron/Chromium DWM composition) to eliminate GDI redirection-bitmap stalls during Gemini streaming and scrolling; checking **Disable DirectComposition** in **About → CEF Performance** cleanly falls back to `Software` + `RedirectionSurface`.
- **Leaner Chromium/CEF Runtime & Frame Pacing (`CefCommandLineOptions`, `CefRuntimeBootstrap`)** — Added `--enable-main-frame-before-activation`, `--num-raster-threads=2`, `--process-per-site`, `--wm-window-animations-disabled`, `--enable-smooth-scrolling`, `--ignore-gpu-blocklist`, `--use-angle=d3d11`, and merged `DropInputEventsWhilePaintHolding` into `--disable-features` alongside trimmed Chrome background services (`--disable-component-update`, `--disable-background-networking`, `--disable-sync`, `--disable-extensions`, `--disable-client-side-phishing-detection`, `--disable-domain-reliability`, `--no-pings`, plus unused feature flags).
- **Subprocess EcoQoS Mitigation (`Program.cs`)** — Moved `ProcessPerformanceHelper.DisablePowerThrottling()` to the start of `Main()` before CEF subprocess branching so the browser, GPU, and renderer processes all avoid Windows 11 Efficiency Mode throttling.

### Fixed
- **Reliable Profile Directory Removal (`ProfileStore`, `PortablePaths`, `AppShellCoordinator`, `WorkspaceWindow`)** — Deleting an account in the Launcher now runs asynchronously, clears `ReadOnly` attributes, sweeps unlocked files immediately, detaches browser controls on window close, and persists a restart-safe `PendingDeletedFolders` queue in `data/profiles.json` to automatically purge CEF-locked profile directories on exit (after `CefRuntime.Shutdown()`) and next startup. Prevented `PortablePaths.EnsureDirectories()` from recreating deleted default `muse`/`gemini` folders after migration, and cleaned stale `LastWorkspace` references on profile deletion.
- **About Modal Checkbox Layout (`AboutWindow.axaml`)** — Widened the About modal to `600px` and wrapped settings checkboxes in a 2-column grid so labels such as *Check updates on startup* and *Reduced motion (instant)* are never truncated.
